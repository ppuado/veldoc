using Xunit;
using System.Runtime.InteropServices;

public class DictationTests
{
    static readonly string Root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../assets"));

    [Fact]
    public void PickerOnlyListsVerifiedLocalModels()
    {
        Assert.Equal(["WhisperBaseEn","WhisperSmallEn"],Dictation.Available(Root,"-").Select(x=>x.Id));
        Assert.Empty(Dictation.Available(Path.Combine(Root,"absent"),"-"));
    }

    [Fact]
    public async Task FinishTranscribesOnlyRecordedSamplesThenClearsBuffer()
    {
        short[]? buffer=null;
        var messages=new List<string>();
        await Dictation.Process((samples,started)=>{
            started();
            buffer=samples;
            samples[0]=128;
            return Task.FromResult(1);
        },pcm=>{
            Assert.Equal(1,pcm.Length);
            Assert.Equal(128,pcm.Span[0]);
            return "fixture";
        },m=>messages.Add(System.Text.Json.JsonSerializer.Serialize(m)));
        Assert.Equal(["{\"phase\":\"recording\"}","{\"phase\":\"transcribing\"}","{\"text\":\"fixture\"}"],messages);
        Assert.NotNull(buffer);
        Assert.False(buffer.AsSpan().ContainsAnyExcept((short)0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelOrFailureDiscardsAudio(bool cancel)
    {
        short[]? buffer=null;
        var error=await Record.ExceptionAsync(()=>Dictation.Process((samples,started)=>{
            buffer=samples;
            samples[0]=777;
            started();
            if(cancel) throw new OperationCanceledException();
            return Task.FromResult(1);
        },_=>throw new InvalidDataException(),_=>{}));
        Assert.IsType(cancel?typeof(OperationCanceledException):typeof(InvalidDataException),error);
        Assert.NotNull(buffer);
        Assert.False(buffer.AsSpan().ContainsAnyExcept((short)0));
    }

    [Fact]
    public void MissingOrUnsupportedAssetsDisableSpeech()
    {
        Assert.Null(SpeechAssets.Find(@"\\example\share","Auto"));
        Assert.Null(SpeechAssets.Find("relative","Auto"));
        Assert.Null(SpeechAssets.Find(Root,"unknown"));
        Assert.Null(SpeechAssets.Find(Path.Combine(Root,"absent"),"Auto"));
    }

    [Theory]
    [InlineData("WhisperBaseEn")]
    [InlineData("WhisperSmallEn")]
    public void LocalTranscription(string model)
    {
        var assets=SpeechAssets.Find(Root,model);
        Assert.NotNull(assets);
        Assert.Equal(assets.Stamp,SpeechAssets.Find(Root,model,assets.Stamp)?.Stamp);
        Assert.Empty(Whisper.Transcribe(assets,new short[16000]));
        // Windows SAPI generates synthetic PCM entirely in memory, without a microphone.
        dynamic voice=Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic stream=Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        stream.Format.Type=18; // 16 kHz, 16-bit mono
        voice.AudioOutputStream=stream;
        voice.Speak("Please document the inventory report.");
        byte[] pcm=stream.GetData();
        var text=Whisper.Transcribe(assets,MemoryMarshal.Cast<byte,short>(pcm));
        Assert.True(text.Contains("inventory",StringComparison.OrdinalIgnoreCase) &&
                    text.Contains("report",StringComparison.OrdinalIgnoreCase),"Expected both spoken keywords.");
    }

    [Fact]
    public void ModifiedAssetWithCorrectLengthCannotBeLoaded()
    {
        var root=Directory.CreateTempSubdirectory("speech-test-");
        try
        {
            var folder=Directory.CreateDirectory(Path.Combine(root.FullName,"models","speech","whisper-base.en"));
            Directory.CreateDirectory(Path.Combine(folder.FullName,"onnx"));
            foreach(var name in new[]{SpeechAssets.Encoder,SpeechAssets.Decoder,SpeechAssets.Vocabulary,SpeechAssets.Generation})
            {
                var length=new FileInfo(Path.Combine(Root,"models","speech","whisper-base.en",name)).Length;
                using var fake=File.Create(Path.Combine(folder.FullName,name));
                fake.SetLength(length);
            }
            Assert.Null(SpeechAssets.Find(root.FullName,"Auto"));
        }
        finally { root.Delete(true); }
    }
}
