using System.Threading.Channels;
using System.Text.Json;
using Assistant;
using Microsoft.AspNetCore.Http.Features;

public static class LiveResponse
{
    // Intermediates are replaceable snapshots. Slow clients never hold up inference
    // or accumulate an unbounded queue. Only the final frame is authoritative.
    public static async Task Send<T>(HttpContext http, Workspace workspace,string id,
        Func<string,Action<object>,CancellationToken,Task<T>> operation)
    {
        var user=Site.Owner(http);
        workspace.LocalFolder(user,id);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        var token=cancel.Token;
        var queue=Channel.CreateBounded<object>(new BoundedChannelOptions(2) {
            SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.DropOldest });
        var producer=Task.Run(async ()=>{
            try { return await operation(user,frame=>queue.Writer.TryWrite(frame),token); }
            finally {queue.Writer.TryComplete();}
        });
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        http.Response.ContentType="application/x-ndjson";
        async Task Write(object frame)
        {
            workspace.LocalFolder(Site.Owner(http),id);
            await http.Response.WriteAsync(JsonSerializer.Serialize(frame,JsonSerializerOptions.Web)+"\n",token);
            await http.Response.Body.FlushAsync(token);
        }
        try
        {
            await foreach (var frame in queue.Reader.ReadAllAsync(token)) await Write(frame);
            await Write(new { result=await producer });
        }
        catch (Failure e) when (http.Response.HasStarted) { await Write(new {error=e.Status}); }
        catch (Exception e) when (http.Response.HasStarted && !token.IsCancellationRequested &&
            e is IOException or UnauthorizedAccessException) {await Write(new {error=409});}
        finally
        {
            cancel.Cancel();
            await ((Task)producer).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
