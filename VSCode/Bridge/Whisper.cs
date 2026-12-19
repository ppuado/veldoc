using Microsoft.ML.OnnxRuntime;
using System.Text;
using System.Text.Json;

sealed class Whisper(SpeechAssets assets) : IDisposable
{
    const int End=50256, Start=50257, NoTimestamps=50362;

    InferenceSession? encoder,decoder;

    public void Dispose()
    {
        decoder?.Dispose();
        encoder?.Dispose();
    }

    public string Transcribe(ReadOnlySpan<short> samples)
    {
        if(samples.Length>480000) throw new ArgumentOutOfRangeException(nameof(samples));
        if(samples.Length<3200 || !samples.ContainsAnyExceptInRange((short)-100,(short)100)) return "";
        using var options=new SessionOptions { IntraOpNumThreads=Math.Clamp(Environment.ProcessorCount/2,1,4) };
        using var run=new RunOptions();
        encoder??=new InferenceSession(assets.Read(SpeechAssets.Encoder),options);
        using var features=OrtValue.CreateTensorValueFromMemory(LogMel.Extract(samples),[1,80,3000]);
        using var hidden=encoder.Run(run,["input_features"],[features],encoder.OutputNames);
        decoder??=new InferenceSession(assets.Read(SpeechAssets.Decoder),options);
        using var config=JsonDocument.Parse(assets.Read(SpeechAssets.Generation));
        var suppressed=config.RootElement.GetProperty("suppress_tokens").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        var tokens=Decode(decoder,run,hidden.First(),suppressed);
        return tokens.Count==0 ? "" : Text(assets.Read(SpeechAssets.Vocabulary),tokens);
    }

    // Merged Whisper decoder. Keep cross-attention from the first pass and replace
    // only the decoder key/value tensors at each subsequent token.
    static List<int> Decode(InferenceSession decoder,RunOptions run,OrtValue hidden,int[] suppressed)
    {
        var inputs=decoder.InputNames.ToArray();
        var outputs=decoder.OutputNames.Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>x.i);
        var heads=decoder.InputMetadata[inputs.First(n=>n.StartsWith("past_key_values."))].Dimensions[1];
        using var empty=OrtValue.CreateTensorValueFromMemory(Array.Empty<float>(),[1,heads,0,64]);
        using var first=OrtValue.CreateTensorValueFromMemory(new[]{false},[1]);
        using var cached=OrtValue.CreateTensorValueFromMemory(new[]{true},[1]);
        var tokens=new List<int>();
        IDisposableReadOnlyCollection<OrtValue>? initial=null,previous=null;
        try
        {
            long[] ids=[Start,NoTimestamps];
            while(tokens.Count<446)
            {
                using var input=OrtValue.CreateTensorValueFromMemory(ids,[1,ids.Length]);
                OrtValue Resolve(string name)
                {
                    if(name=="input_ids") return input;
                    if(name=="encoder_hidden_states") return hidden;
                    if(name=="use_cache_branch") return initial==null ? first : cached;
                    if(initial==null) return empty;
                    var values=name.Contains(".encoder.") ? initial : previous!;
                    return values[outputs[name.Replace("past_key_values.","present.")]];
                }
                var result=decoder.Run(run,inputs,inputs.Select(Resolve).ToArray(),decoder.OutputNames);
                if(previous!=initial) previous?.Dispose();
                initial??=result;
                previous=result;
                var logits=result[outputs["logits"]].GetTensorMutableDataAsSpan<float>();
                logits=logits[(logits.Length-logits.Length/ids.Length)..];
                foreach(int id in suppressed) logits[id]=float.NegativeInfinity;
                if(tokens.Count==0) logits[220]=logits[End]=float.NegativeInfinity;
                int best=0;
                for(int i=1;i<=End;i++) if(logits[i]>logits[best]) best=i;
                if(best==End) break;
                tokens.Add(best);
                ids=[best];
            }
            return tokens;
        }
        finally
        {
            if(previous!=initial) previous?.Dispose();
            initial?.Dispose();
        }
    }

    static string Text(byte[] tokenizer,List<int> tokens)
    {
        using var json=JsonDocument.Parse(tokenizer);
        var vocab=json.RootElement.GetProperty("model").GetProperty("vocab").EnumerateObject()
            .ToDictionary(x=>x.Value.GetInt32(),x=>x.Name);
        // Reverse the GPT-2 byte-to-Unicode mapping before decoding UTF-8.
        var bytes=new Dictionary<char,byte>();
        int extra=256;
        for(int b=0;b<256;b++)
            bytes[(char)(b is >=33 and <=126 or >=161 and <=172 or >=174 ? b : extra++)]=(byte)b;
        return Encoding.UTF8.GetString(tokens.SelectMany(t=>vocab[t]).Select(c=>bytes[c]).ToArray()).Trim();
    }
}
