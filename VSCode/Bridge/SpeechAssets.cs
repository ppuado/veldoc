using System.Security.Cryptography;
using System.Text.Json;

sealed class SpeechAssets
{
    public const string Encoder="onnx/encoder_model_quantized.onnx", Decoder="onnx/decoder_model_merged_quantized.onnx",
        Vocabulary="tokenizer.json", Generation="generation_config.json";
    record Asset(string Name,int Size,string Sha256);
    readonly Dictionary<string,Asset> files;
    readonly string directory;
    public string Name {get;}
    public string Id {get;}
    public string Stamp {get;}

    SpeechAssets(JsonElement entry,string directory)
    {
        this.directory=directory;
        Name=entry.GetProperty("name").GetString()!;
        Id=entry.GetProperty("id").GetString()!;
        files=entry.GetProperty("files").EnumerateArray().Select(x=>new Asset(
            x.GetProperty("name").GetString()!,x.GetProperty("size").GetInt32(),x.GetProperty("sha256").GetString()!))
            .Where(f=>f.Name is Encoder or Decoder or Vocabulary or Generation).ToDictionary(x=>x.Name);
        if(files.Count!=4) throw new InvalidDataException();
        var stamps=new List<long>();
        foreach(var file in files.Values)
        {
            var info=new FileInfo(Path.Combine(directory,file.Name));
            if(!info.Exists || info.Length!=file.Size) throw new InvalidDataException();
            stamps.Add(info.LastWriteTimeUtc.Ticks);
        }
        Stamp=Name+string.Join("-",stamps);
    }

    public static SpeechAssets? Find(string root,string model,string? verifiedStamp=null)
    {
        if(!Path.IsPathFullyQualified(root) || root.StartsWith('\\') || root.StartsWith('/') ||
           new DriveInfo(Path.GetPathRoot(root)!).DriveType!=DriveType.Fixed) return null;
        using var stream=typeof(SpeechAssets).Assembly.GetManifestResourceStream("models.json")!;
        using var manifest=JsonDocument.Parse(stream);
        foreach(var entry in manifest.RootElement.EnumerateArray())
        {
            var id=entry.GetProperty("id").GetString();
            if(id is not ("WhisperBaseEn" or "WhisperSmallEn") || (model!="Auto" && model!=id)) continue;
            foreach(var key in new[]{"directory","legacy"})
            {
                if(!entry.TryGetProperty(key,out var sub) || sub.GetString() is not string relative) continue;
                try
                {
                    var assets=new SpeechAssets(entry,Path.Combine(root,relative));
                    if(verifiedStamp==null || !verifiedStamp.Split('|').Contains(assets.Stamp))
                        foreach(var asset in assets.files.Values)
                        {
                            using var file=File.OpenRead(Path.Combine(assets.directory,asset.Name));
                            Verify(asset,SHA256.HashData(file));
                        }
                    return assets;
                }
                catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException) {}
            }
        }
        return null;
    }

    static void Verify(Asset file,byte[] hash)
    {
        if(!Convert.ToHexString(hash).Equals(file.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    // Always verify the exact in-memory bytes passed to the native runtime, even after a cached device probe.
    public byte[] Read(string name)
    {
        var file=files[name];
        using var input=File.OpenRead(Path.Combine(directory,name));
        if(input.Length!=file.Size) throw new InvalidDataException();
        var bytes=new byte[file.Size];
        input.ReadExactly(bytes);
        Verify(file,SHA256.HashData(bytes));
        return bytes;
    }
}
