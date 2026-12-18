using Assistant;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

public record RequestStats(DateTimeOffset Started, long ElapsedMs, TokenUsage? Usage);
public record ChatItem(string Repository, string Kind, string Text, string? Answer = null, string[]? Sources = null, RequestStats? Stats = null,Citation[]? Citations = null,string? DraftPath = null);
public record ChatContent(string Title, string Instructions, ChatItem[] Items, int Revision = 0);
public record SavedChat(Guid Id, DateTimeOffset Saved, ChatContent Content);
public record ChatSummary(Guid Id, DateTimeOffset Saved, string Title, int Revision, string Home, bool Legacy = false);
public record RenameChat(string Title, int Revision);

public sealed class ChatStore(Workspace workspace, IDataProtectionProvider protection)
{
    readonly Lock gate = new();

    IDataProtector Protector(string user, string home, Guid id) =>
        protection.CreateProtector("CodeAssistant.Chats.v2", user, home, id.ToString("N"));

    static string GuessTitle(string prompt)
    {
        var text = Regex.Replace(prompt.Trim(), @"\s+", " ");
        var topic = Regex.Replace(text, @"^(?:(?:can|could|would) you |please )+", "", RegexOptions.IgnoreCase);
        if (string.IsNullOrWhiteSpace(topic)) topic = text;
        if (topic.Length > 65)
        {
            int end = topic.LastIndexOf(' ', 62);
            if (end < 25) end = char.IsHighSurrogate(topic[61]) ? 61 : 62;
            topic = topic[..end] + "…";
        }
        return char.ToUpperInvariant(topic[0]) + topic[1..];
    }

    string Validate(string user, ChatContent content)
    {
        if (!workspace.Allowed(user)) throw new Failure(403);
        if (content.Title?.Length > 100 || content.Instructions is not { Length: <= 1200 }
            || content.Items is not { Length: > 0 and <= 500 }) throw new Failure(400);
        foreach (var item in content.Items)
        {
            if (item == null || item.Kind is not ("folder" or "turn" or "result") ||
                item.Text is not { Length: <= 16000 } || item.Answer?.Length > 16000 ||
                (item.DraftPath!=null && (item.Kind=="folder" || !Workspace.IsDocumentPath(item.DraftPath))) ||
                item.Sources?.Length > 6 || item.Citations?.Length > 6 ||
                item.Citations?.Any(c=>c==null || c.Path==null || c.Version?.Length!=64 ||
                    c.Line<1 || c.EndLine<c.Line || c.EndLine>65537 || item.Sources?.Contains(c.Path)!=true)==true || (item.Kind == "turn" && string.IsNullOrWhiteSpace(item.Text)))
                throw new Failure(400);
            workspace.Label(user, item.Repository);
        }
        return content.Items.FirstOrDefault(i => i.Kind == "turn")?.Repository ?? throw new Failure(400);
    }

    SavedChat Decode(string user, string home, Guid id, int revision, byte[] bytes)
    {
        try
        {
            var chat = JsonSerializer.Deserialize<SavedChat>(Protector(user,home,id).Unprotect(bytes));
            if (chat == null || chat.Id != id || chat.Content.Revision != revision ||
                Validate(user,chat.Content) != home) throw new Failure(404);
            return chat;
        }
        catch (Exception e) when (e is CryptographicException or JsonException) { throw new Failure(404); }
    }

    IEnumerable<(string Home, SavedChat Chat, bool Legacy)> Find(string user, Guid? key, CancellationToken token)
    {
        foreach (var home in workspace.RootIds(user))
        {
            token.ThrowIfCancellationRequested();
            Dictionary<Guid,int> versions;
            try
            {
                using var folder = workspace.Chats(user,home);
                versions = folder.Versions(token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var (id,revision) in versions)
            {
                if (key.HasValue && key != id) continue;
                token.ThrowIfCancellationRequested();
                SavedChat chat;
                bool legacy;
                try
                {
                    using var folder = workspace.Chats(user,home);
                    legacy = folder.IsLegacy(id,revision);
                    chat = Decode(user,home,id,revision,folder.Read(id,revision));
                }
                catch (Exception e) when (e is Failure or IOException or UnauthorizedAccessException) { continue; }
                yield return (home,chat,legacy);
            }
        }
    }

    public SavedChat Get(string user, Guid id)
    {
        lock (gate) return Find(user,id,default).FirstOrDefault().Chat ?? throw new Failure(404);
    }

    public ChatSummary[] List(string user, CancellationToken token)
    {
        lock (gate) return Find(user,null,token)
            .Select(x => new ChatSummary(x.Chat.Id,x.Chat.Saved,x.Chat.Content.Title,x.Chat.Content.Revision,x.Home,x.Legacy))
            .OrderByDescending(s => s.Saved).ToArray();
    }

    public ChatSummary Save(string user, Guid? existing, ChatContent content, CancellationToken token)
    {
        lock (gate)
        {
            var home = Validate(user,content);
            token.ThrowIfCancellationRequested();
            using var folder = workspace.Chats(user,home,create:existing == null);
            var id = existing ?? Guid.NewGuid();
            byte[]? previous = null;
            if (existing != null)
            {
                if (!folder.Versions(token).TryGetValue(id,out var revision)) throw new Failure(404);
                if (content.Revision != revision) throw new Failure(409);
                previous = folder.Read(id,revision);
                var prior = Decode(user,home,id,revision,previous);
                if (string.IsNullOrWhiteSpace(content.Title)) content = content with { Title = prior.Content.Title };
            }
            else
            {
                if (content.Revision != 0) throw new Failure(409);
                content = content with { Title = GuessTitle(content.Items.First(i => i.Kind == "turn").Text) };
            }
            var saved = new SavedChat(id, DateTimeOffset.UtcNow, content with { Revision = content.Revision + 1 });
            var data = Protector(user,home,id).Protect(JsonSerializer.SerializeToUtf8Bytes(saved));
            folder.Commit(id,saved.Content.Revision,data,previous,token);
            return new(id, saved.Saved, content.Title, saved.Content.Revision,home,folder.IsLegacy(id,saved.Content.Revision));
        }
    }

    public ChatSummary Rename(string user, Guid id, RenameChat change, CancellationToken token)
    {
        lock (gate)
        {
            var chat = Get(user,id);
            if (string.IsNullOrWhiteSpace(change.Title)) throw new Failure(400);
            return Save(user,id,chat.Content with {Title=change.Title.Trim(),Revision=change.Revision},token);
        }
    }

    public void Remove(string user, Guid id, int revision)
    {
        lock (gate)
        {
            var (home,chat,_) = Find(user,id,default).FirstOrDefault();
            if (chat == null) throw new Failure(404);
            if (chat.Content.Revision != revision) throw new Failure(409);
            using var folder = workspace.Chats(user,home);
            var bytes = folder.Read(id,revision);
            Decode(user,home,id,revision,bytes);
            folder.Remove(id,revision,bytes);
        }
    }
}
