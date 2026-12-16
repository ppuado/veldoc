namespace Assistant;

// A caller can address only generated chat IDs. Titles never become filenames.
public sealed class ChatFiles : IDisposable
{
    readonly Checkout checkout;
    readonly string? directory, legacy;

    internal ChatFiles(string root, bool create)
    {
        checkout = new Checkout(root);
        try
        {
            legacy = checkout.OpenChats(false, legacy:true);
            directory = checkout.OpenChats(create);
        }
        catch { checkout.Dispose(); throw; }
    }

    string FileName(Guid id, int revision)
    {
        var name = $"{id:N}.{revision}.chat";
        if (legacy != null && File.Exists(Path.Combine(legacy,name))) return Path.Combine(legacy,name);
        return Path.Combine(directory ?? throw new Failure(404), name);
    }

    public bool IsLegacy(Guid id,int revision) =>
        legacy != null && File.Exists(Path.Combine(legacy,$"{id:N}.{revision}.chat"));

    public Dictionary<Guid, int> Versions(CancellationToken token)
    {
        var versions = new Dictionary<Guid, int>();
        foreach (var folder in new[] { directory, legacy }.OfType<string>())
        foreach (var file in Directory.EnumerateFiles(folder, "*.chat"))
        {
            token.ThrowIfCancellationRequested();
            var parts = Path.GetFileName(file).Split('.');
            if (parts.Length == 3 && Guid.TryParseExact(parts[0], "N", out var id)
                && int.TryParse(parts[1], out var revision) && revision > versions.GetValueOrDefault(id)
                && file == FileName(id, revision))
                versions[id] = revision;
        }
        return versions;
    }

    public byte[] Read(Guid id, int revision) => Checkout.ChatBytes(FileName(id, revision));

    public void Commit(Guid id, int revision, byte[] data, byte[]? previous, CancellationToken token)
    {
        var folder = previous == null ? directory : Path.GetDirectoryName(FileName(id,revision-1));
        if (folder == null) throw new Failure(404);
        var name = $"{id:N}.{revision}.chat";
        // Publish the new revision without replacement before retiring its predecessor.
        // Concurrent writers targeting the same revision cannot overwrite each other.
        checkout.PublishTo(folder, name, data, token);
        if (previous == null) return;
        try { Remove(id, revision - 1, previous); }
        catch
        {
            Remove(id, revision, data);
            throw;
        }
    }

    public void Remove(Guid id, int revision, byte[] expected) =>
        Checkout.ChatBytes(FileName(id, revision), expected);
    public void Dispose() => checkout.Dispose();
}
