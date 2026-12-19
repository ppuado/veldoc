using System.Text.Json;
using System.Threading.Channels;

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
            using var whisper=new Whisper(assets);
            await Process(WaveInput.Record,samples=>whisper.Transcribe(samples.Span),Send);
            return 0;
        }
        catch(OperationCanceledException) { return 1; }
        catch(IOException) { Send(new {unavailable=true}); return 0; }
        catch(Exception) { return 2; } // Never print device data, paths or audio.
    }

    internal static SpeechAssets[] Available(string root,string stamp)=>
        new[]{"WhisperBaseEn","WhisperSmallEn"}.Select(id=>SpeechAssets.Find(root,id,stamp)).OfType<SpeechAssets>().ToArray();

    internal static async Task Process(Func<Action<ReadOnlyMemory<short>>,Action,CancellationToken,Task> record,
        Func<ReadOnlyMemory<short>,string> transcribe,Action<object> send)
    {
        // Native capture must never wait on CPU inference. Only one worker uses
        // the model, and only the final joined text leaves the bridge.
        using var stop=new CancellationTokenSource();
        var queue=Channel.CreateUnbounded<short[]>(new(){SingleReader=true,SingleWriter=true});
        var parts=new List<string>();
        var worker=Task.Run(async ()=>{
            try
            {
                await foreach(var chunk in queue.Reader.ReadAllAsync())
                {
                    try
                    {
                        if(stop.IsCancellationRequested) return;
                        var text=transcribe(chunk).Trim();
                        if(text.Length>0) parts.Add(text);
                    }
                    finally { Array.Clear(chunk); }
                }
            }
            catch { stop.Cancel(); throw; }
        });
        var window=new short[30*16000];
        int used=0;
        void Append(ReadOnlyMemory<short> block)
        {
            while(!block.IsEmpty)
            {
                int n=Math.Min(block.Length,window.Length-used);
                block.Span[..n].CopyTo(window.AsSpan(used));
                block=block[n..];
                used+=n;
                if(used<window.Length) continue;
                int split=QuietBoundary(window);
                queue.Writer.TryWrite(window[..split]);
                used-=split;
                window.AsSpan(split).CopyTo(window);
                window.AsSpan(used).Clear();
            }
        }
        try
        {
            await record(Append,()=>send(new {phase="recording"}),stop.Token);
            send(new {phase="transcribing"});
            if(used>0) queue.Writer.TryWrite(window[..used]);
        }
        catch { stop.Cancel(); throw; }
        finally
        {
            Array.Clear(window);
            queue.Writer.Complete();
            try { await worker; }
            finally { while(queue.Reader.TryRead(out var chunk)) Array.Clear(chunk); }
        }
        send(new {text=string.Join(' ',parts)});
    }

    // Prefer a pause near the end of the window. Keep the rest for the next
    // window, including at least one second so the final word isn't too short.
    static int QuietBoundary(ReadOnlySpan<short> samples)
    {
        const int frame=1600;
        int split=0;
        long best=long.MaxValue;
        for(int start=25*16000;start<29*16000;start+=frame)
        {
            long power=0;
            foreach(int sample in samples.Slice(start,frame)) power+=sample*sample;
            if(power<=best) { best=power; split=start+frame/2; }
        }
        return split;
    }
}
