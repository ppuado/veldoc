using System.Text.Json;

static class Dictation
{
    public static async Task<int> Run(bool probe,string root,string model,string stamp)
    {
        void Send(object message)=>Console.WriteLine(JsonSerializer.Serialize(message));
        try
        {
            if(!Microphone.Available()) { Send(new {unavailable=true}); return 0; }
            if(probe)
            {
                var choices=Available(root,stamp);
                var preferred=choices.FirstOrDefault(a=>model=="Auto" || model==a.Id);
                Send(new {model=preferred?.Name,id=preferred?.Id,unavailable=preferred==null,
                    choices=choices.Select(a=>new {id=a.Id,name=a.Name}),stamp=string.Join('|',choices.Select(a=>a.Stamp))});
                return 0;
            }
            var assets=SpeechAssets.Find(root,model,stamp);
            if(assets==null) { Send(new {unavailable=true}); return 0; }
            await Process(WaveInput.Record,samples=>Whisper.Transcribe(assets,samples.Span),Send);
            return 0;
        }
        catch(OperationCanceledException) { return 1; }
        catch(IOException) { Send(new {unavailable=true}); return 0; }
        catch(Exception) { return 2; } // Never print device data, paths or audio.
    }

    internal static SpeechAssets[] Available(string root,string stamp)=>
        new[]{"WhisperBaseEn","WhisperSmallEn"}.Select(id=>SpeechAssets.Find(root,id,stamp)).OfType<SpeechAssets>().ToArray();

    internal static async Task Process(Func<short[],Action,Task<int>> record,
        Func<ReadOnlyMemory<short>,string> transcribe,Action<object> send)
    {
        var samples=new short[30*16000];
        try
        {
            int count=await record(samples,()=>send(new {phase="recording"}));
            send(new {phase="transcribing"});
            send(new {text=transcribe(samples.AsMemory(0,count))});
        }
        finally { Array.Clear(samples); }
    }
}
