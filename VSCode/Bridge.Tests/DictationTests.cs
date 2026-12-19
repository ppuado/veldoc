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
    public async Task LongTakePreservesAllSamplesInOrderAndClearsEachWindow()
    {
        var messages=new List<string>();
        var audio=new short[184*16000+317];
        for(int i=0;i<audio.Length;i++) audio[i]=(short)(500+i%1000);
        audio.AsSpan(27*16000,1600).Clear(); // Deliberate pause for the first cut.
        var windows=new List<ReadOnlyMemory<short>>();
        int offset=0;
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dictation.Process(async (append,started,token)=>{
            started();
            for(int i=0;i<audio.Length;i+=4000)
                append(audio.AsMemory(i,Math.Min(4000,audio.Length-i)));
            await first.Task.WaitAsync(TimeSpan.FromSeconds(5),token);
            Assert.Single(messages); // Still recording while Whisper works.
        },pcm=>{
            Assert.InRange(pcm.Length,1,480000);
            if(offset==0) Assert.Equal(27*16000+800,pcm.Length);
            Assert.True(pcm.Span.SequenceEqual(audio.AsSpan(offset,pcm.Length)));
            offset+=pcm.Length;
            windows.Add(pcm);
            first.TrySetResult();
            return " part"+windows.Count+" ";
        },m=>messages.Add(System.Text.Json.JsonSerializer.Serialize(m)));
        Assert.Equal(audio.Length,offset);
        Assert.Equal(["{\"phase\":\"recording\"}","{\"phase\":\"transcribing\"}",
            "{\"text\":\"part1 part2 part3 part4 part5 part6 part7\"}"],messages);
        Assert.All(windows,w=>Assert.False(w.Span.ContainsAnyExcept((short)0)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelOrFailureDiscardsAudio(bool cancel)
    {
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<short> window=default;
        var messages=new List<string>();
        var error=await Record.ExceptionAsync(()=>Dictation.Process(async (append,started,token)=>{
            started();
            append(Enumerable.Repeat((short)777,480000).ToArray());
            await first.Task.WaitAsync(TimeSpan.FromSeconds(5),token);
            if(cancel) throw new OperationCanceledException();
            await Task.Delay(TimeSpan.FromSeconds(5),token);
        },pcm=>{
            window=pcm;
            first.TrySetResult();
            if(!cancel) throw new InvalidDataException();
            return "discard me";
        },m=>messages.Add(System.Text.Json.JsonSerializer.Serialize(m))));
        Assert.IsType(cancel?typeof(OperationCanceledException):typeof(InvalidDataException),error);
        Assert.False(window.IsEmpty);
        Assert.False(window.Span.ContainsAnyExcept((short)0));
        Assert.Equal(["{\"phase\":\"recording\"}"],messages);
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
    public async Task LocalTranscriptionAcrossThirtySeconds(string model)
    {
        var assets=SpeechAssets.Find(Root,model);
        Assert.NotNull(assets);
        Assert.Equal(assets.Stamp,SpeechAssets.Find(Root,model,assets.Stamp)?.Stamp);
        using var whisper=new Whisper(assets);
        Assert.Empty(whisper.Transcribe(new short[16000]));
        // Windows SAPI generates synthetic PCM entirely in memory, without a microphone.
        dynamic voice=Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        short[] Speak(string sentence)
        {
            dynamic memory=Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
            memory.Format.Type=18; // 16 kHz, 16-bit mono
            voice.AudioOutputStream=memory;
            voice.Speak(sentence);
            byte[] pcm=memory.GetData();
            return MemoryMarshal.Cast<byte,short>(pcm).ToArray();
        }
        var messages=new List<string>();
        await Dictation.Process((append,started,_)=>{
            started();
            append(Speak("Please document the inventory report."));
            append(new short[30*16000]);
            append(Speak("Explain how to process a shipping order."));
            return Task.CompletedTask;
        },pcm=>whisper.Transcribe(pcm.Span),m=>messages.Add(System.Text.Json.JsonSerializer.Serialize(m)));
        Assert.Equal(3,messages.Count);
        using var result=System.Text.Json.JsonDocument.Parse(messages[^1]);
        var text=result.RootElement.GetProperty("text").GetString()!;
        int first=text.IndexOf("inventory",StringComparison.OrdinalIgnoreCase);
        Assert.True(first>=0 && text.IndexOf("shipping",StringComparison.OrdinalIgnoreCase)>first,
            "Expected both spoken keywords in order across the 30-second boundary.");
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
