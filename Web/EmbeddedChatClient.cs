using Assistant;
using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;

/// <summary>Request-scoped adapter for Veldoc's already configured local generator.
/// Planning accepts only the two read-only decisions understood by Investigation.</summary>
internal sealed class EmbeddedChatClient(Func<string,CancellationToken,Task<GenerationResult>> generate,
    bool planning=false) : IChatClient
{
    internal static string Format(IEnumerable<ChatMessage> messages) =>
        string.Concat(messages.Select(m=>{
            var role=m.Role==ChatRole.System ? "system" : m.Role==ChatRole.User ? "user" :
                m.Role==ChatRole.Assistant ? "assistant" : throw new NotSupportedException();
            return $"<|{role}|>"+m.Text.Replace("<|","< |")+"<|end|>";
        }))+"<|assistant|>";

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,ChatOptions? options=null,
        CancellationToken cancellationToken=default)
    {
        // Never silently accept tools or model settings supplied by a caller.
        if(options!=null) throw new NotSupportedException("Use the server's validated selection.");
        var result=await generate(Format(messages),cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if(!planning) return new ChatResponse(new ChatMessage(ChatRole.Assistant,result.Text));
        if(Investigation.ParseTool(result.Text) is not {} tool)
            return new ChatResponse(new ChatMessage(ChatRole.Assistant,result.Text.Trim()=="{}" ? "" : "Invalid decision"));
        var call=new FunctionCallContent(Guid.NewGuid().ToString("N"),tool.Name,
            new Dictionary<string,object?> {["term"]=tool.Term});
        return new ChatResponse(new ChatMessage(ChatRole.Assistant,[call])) {FinishReason=ChatFinishReason.ToolCalls};
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options=null,[EnumeratorCancellation] CancellationToken cancellationToken=default)
    {
        // Buffer until the decision is complete. A partial JSON fragment is never executable.
        var response=await GetResponseAsync(messages,options,cancellationToken);
        foreach(var update in response.ToChatResponseUpdates()) yield return update;
    }

    public object? GetService(Type serviceType,object? serviceKey=null) =>
        serviceKey==null && serviceType.IsInstanceOfType(this) ? this : null;
    public void Dispose() { } // The account owns the native model.
}
