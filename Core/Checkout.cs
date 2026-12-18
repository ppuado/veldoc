using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Assistant;

// Keep each parent open without delete sharing while walking the checkout.
internal sealed class Checkout : IDisposable
{
    readonly Stack<SafeFileHandle> parents = new();
    readonly string root;
    const uint OpenReparse = 0x200000, DirectoryFlag = 0x2000000;

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
        public readonly string Key => $"{Volume}-{IndexHigh}-{IndexLow}-{Created.dwHighDateTime}-{Created.dwLowDateTime}";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info info);

    [DllImport("kernel32.dll")]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

    static Info Check(SafeFileHandle handle, bool directory)
    {
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) ||
            (info.Attributes & 0x410) != (directory ? 16u : 0u) || (!directory && info.Links != 1))
            throw new IOException();
        return info;
    }

    static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool Safe(string part) =>
        Regex.IsMatch(part, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,119}\z") &&
        !part.EndsWith('.') && !Reserved.IsMatch(part) &&
        !Regex.IsMatch(part, "secret|credential|password|appsettings|private|token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Identity { get; }
    public Checkout(string path)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess ||
            !Regex.IsMatch(path, @"\A[A-Za-z]:\\") ||
            path.Split('\\').Skip(1).Any(part => part.Equals("chats", StringComparison.OrdinalIgnoreCase)
                || part.Equals(".git", StringComparison.OrdinalIgnoreCase)) ||
            new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable) ||
            Path.GetFullPath(path) != path)
            throw new IOException();
        root = path;
        var current = path[..3];
        try
        {
            if (path.Length == 3)
            {
                Identity = Pin(current).Key;
                return;
            }
            foreach (var part in path[3..].Split('\\'))
            {
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Reserved.IsMatch(part))
                    throw new IOException();
                current = Path.Combine(current, part);
                Identity = Pin(current).Key;
            }
        }
        catch { Dispose(); throw; }
        if (Identity == null) throw new IOException();
    }

    Info Pin(string path)
    {
        var h = CreateFileW(path, 0x80, FileShare.Read, 0, 3, DirectoryFlag | OpenReparse, 0);
        parents.Push(h);
        return Check(h, true);
    }

    static bool SafeDocumentPart(string part) =>
        !part.StartsWith(' ') && !part.EndsWith(' ') && !part.Contains(" .") &&
        Safe(part.Replace(' ','_')) && !Excluded(part);

    internal static bool DocumentPath(string path, bool folder=false)
    {
        var parts=path.Split('/');
        return parts.Length >= (folder?1:2) && parts.Length <= (folder?10:11) &&
            parts[0].Equals("docs",StringComparison.OrdinalIgnoreCase) &&
            parts.All(SafeDocumentPart) &&
            (folder || parts[^1].EndsWith(".md",StringComparison.OrdinalIgnoreCase));
    }

    // Pin every existing ancestor. Include the first absent component in the review
    // so a concurrently created directory cannot silently become the destination.
    internal (string Identity,string[] Missing) Destination(string path,bool folder)
    {
        var parts=path.Split('/');
        var directory=root;
        var identity=Identity;
        var missing=new List<string>();
        for(int i=0;i<parts.Length;i++)
        {
            var leaf=i==parts.Length-1;
            if(missing.Count==0 && Directory.EnumerateFileSystemEntries(directory,parts[i]).Any())
            {
                if(leaf) throw new Failure(409);
                directory=Path.Combine(directory,parts[i]);
                var parent=Pin(directory);
                if((parent.Attributes & (uint)(FileAttributes.Hidden|FileAttributes.System))!=0) throw new Failure(409);
                identity+="/"+parent.Key;
            }
            else if(!leaf || folder) missing.Add(string.Join("/",parts.Take(i+1)));
        }
        return (identity,missing.ToArray());
    }

    internal void Materialize(string[] folders,Action complete,CancellationToken token)
    {
        var created=new Stack<(string Path,string Key)>();
        try
        {
            foreach(var folder in folders)
            {
                token.ThrowIfCancellationRequested();
                var path=Path.Combine(root,folder);
                if(!CreateDirectoryW(path,0)) throw new Failure(409);
                created.Push((path,Pin(path).Key));
            }
            token.ThrowIfCancellationRequested();
            complete();
        }
        catch
        {
            // Remove only empty directories created here, after checking their identities.
            foreach(var item in created)
            {
                parents.Pop().Dispose();
                using var h=CreateFileW(item.Path,0x10080,FileShare.Read,0,3,DirectoryFlag|OpenReparse,0);
                if(!h.IsInvalid && Check(h,true).Key==item.Key) SetFileInformationByHandle(h,4,[1],1);
            }
            throw;
        }
    }

    public void Publish(string path, byte[] bytes, CancellationToken token)
        => PublishTo(Path.GetDirectoryName(Path.Combine(root,path))!,Path.GetFileName(path),bytes,token);

    // Hold the same exclusive handle from the conflict check through verification.
    // Reopening the name for replacement would let another writer race the check.
    public (string Identity, string Before) Existing(string name, string version,
        string? expected = null, byte[]? replacement = null, string? moveTo = null,
        string[]? folders = null, CancellationToken token = default)
    {
        var directory = root;
        var parent = Check(parents.Peek(),true);
        var parts = name.Split('/');
        if (parts.Length > 11 || !(DocumentPath(name) || parts.All(Safe))) throw new Failure(400);
        foreach (var part in parts[..^1])
        {
            if (Excluded(part)) throw new Failure(400);
            directory = Path.Combine(directory,part);
            parent = Pin(directory);
            if ((parent.Attributes & (uint)(FileAttributes.Hidden | FileAttributes.System)) != 0) throw new Failure(409);
        }
        name = parts[^1];
        using var file = CreateFileW(Path.Combine(directory,name),
            (replacement == null ? 0x80000000u : 0xC0000000u) | (moveTo==null ? 0u : 0x10000u), 0, 0, 3, OpenReparse, 0);
        var info = Check(file,false);
        var identity = Identity + "/" + parent.Key + "/" + info.Key;
        if (expected != null && identity != expected || info.High != 0 || info.Low > 65536 ||
            (info.Attributes & (uint)(FileAttributes.Hidden | FileAttributes.System)) != 0) throw new Failure(409);
        var original = ReadBytes(file,(int)info.Low);
        string before;
        try { before = new UTF8Encoding(false,true).GetString(original); }
        catch (DecoderFallbackException) { throw new Failure(409); }
        if (before.Contains('\0') || Workspace.Hash(before) != version || Redact(before) != before)
            throw new Failure(409);
        void Commit()
        {
            void Write(byte[] bytes)
            {
                RandomAccess.Write(file,bytes,0);
                RandomAccess.SetLength(file,bytes.Length);
                RandomAccess.FlushToDisk(file);
                Verify(file,bytes);
            }
            try
            {
                if (replacement != null) Write(replacement);
                if (moveTo!=null && !Rename(file,Path.Combine(root,moveTo))) throw new Failure(409);
            }
            catch
            {
                if (replacement != null) Write(original);
                throw;
            }
        }
        if(moveTo!=null) Materialize(folders!,Commit,token);
        else if(replacement!=null) Commit();
        return (identity,before);
    }

    static bool Rename(SafeFileHandle handle,string destination)
    {
        // FILE_RENAME_INFO on x64, ReplaceIfExists = FALSE.
        var path=Encoding.Unicode.GetBytes(Path.GetFullPath(destination));
        var data=new byte[24+path.Length];
        BitConverter.GetBytes(path.Length).CopyTo(data,16);
        path.CopyTo(data,20);
        return SetFileInformationByHandle(handle,3,data,(uint)data.Length);
    }

    internal void PublishTo(string directory, string name, byte[] bytes, CancellationToken token)
    {
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        using var h = CreateFileW(temp, 0xC0010000, 0, 0, 1, OpenReparse, 0);
        if (h.IsInvalid) throw new IOException();
        bool published = false;
        try
        {
            RandomAccess.Write(h, bytes, 0);
            RandomAccess.FlushToDisk(h);
            Verify(h, bytes);
            token.ThrowIfCancellationRequested();
            published = Rename(h,Path.Combine(directory,name));
            if (!published) throw new Failure(409);
            Verify(h, bytes);
        }
        finally
        {
            if (!published && !SetFileInformationByHandle(h, 4, [1], 1))
                throw new IOException();
        }
    }

    string? OpenFolder(string parent, string name, bool create)
    {
        var path = Path.Combine(parent, name);
        if (!Directory.Exists(path))
        {
            if (!create) return null;
            if (!CreateDirectoryW(path, 0) && !Directory.Exists(path)) throw new IOException();
        }
        Pin(path);
        return path;
    }

    string? ContextDirectory(bool create)
    {
        var folder = OpenFolder(root, ".codeassistant", create);
        return folder == null ? null : OpenFolder(folder, "context", create);
    }

    public (string? Text, string Path) RootContext()
    {
        const string primary = ".codeassistant/context/root.md";
        var folder = OpenFolder(root,".codeassistant",false);
        if (folder == null) return (null,primary);
        var context = OpenFolder(folder,"context",false);
        if (context != null && File.Exists(Path.Combine(context,"root.md")))
        {
            using var files = new Checkout(context);
            return (files.ReadTemplate("root.md",true),primary);
        }
        if (!File.Exists(Path.Combine(folder,"context.md"))) return (null,primary);
        using var alternate = new Checkout(folder);
        return (alternate.ReadTemplate("context.md",true),".codeassistant/context.md");
    }

    internal string? OpenChats(bool create, bool legacy = false)
    {
        var folder = legacy ? root : ContextDirectory(create);
        return folder == null ? null : OpenFolder(folder,"chats",create);
    }

    internal static byte[] ChatBytes(string path, byte[]? deleteExpected = null)
    {
        using var file = CreateFileW(path, deleteExpected == null ? 0x80000000u : 0x80010000u,
            FileShare.Read, 0, 3, OpenReparse, 0);
        var info = Check(file, false);
        if (info.High != 0 || info.Low > 4 * 1024 * 1024) throw new IOException();
        var data = ReadBytes(file, (int)info.Low);
        if (deleteExpected != null && (!data.SequenceEqual(deleteExpected) ||
                !SetFileInformationByHandle(file, 4, [1], 1))) throw new Failure(409);
        return data;
    }

    static void Verify(SafeFileHandle h, byte[] bytes)
    {
        Check(h, false);
        if (RandomAccess.GetLength(h) != bytes.Length || !ReadBytes(h, bytes.Length).SequenceEqual(bytes))
            throw new IOException();
    }

    static byte[] ReadBytes(SafeFileHandle h, int length)
    {
        var bytes = new byte[length];
        for (int offset = 0; offset < length;)
        {
            int n = RandomAccess.Read(h, bytes.AsSpan(offset), offset);
            if (n == 0) throw new IOException();
            offset += n;
        }
        return bytes;
    }

    public string ReadTemplate(string name, bool redact)
    {
        using var file = CreateFileW(Path.Combine(root,name), 0x80000000, FileShare.Read, 0, 3, OpenReparse, 0);
        var info = Check(file, false);
        if (info.High != 0 || info.Low > 65536 ||
            (info.Attributes & (uint)(FileAttributes.Hidden | FileAttributes.System)) != 0) throw new Failure(409);
        var value = new UTF8Encoding(false,true).GetString(ReadBytes(file, (int)info.Low)).TrimStart('\uFEFF');
        if (value.Contains('\0')) throw new Failure(409);
        return redact ? Redact(value) : value;
    }

    static bool Excluded(string part) => part.ToLowerInvariant() is "chats" or "assets" or "bin" or "obj" or "node_modules" or "packages" or "dist";
    public bool Truncated { get; private set; }
    public List<Entry> Scan(HashSet<string>? wanted, CancellationToken token, bool includeDocs = false)
    {
        List<Entry> entries = [];
        int remaining = 1000;
        Walk(root, 0);
        return entries.OrderBy(e => e.Path, StringComparer.Ordinal).ToList();

        void Walk(string directory, int depth)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
                if (--remaining < 0) { Truncated = true; return; }
                var part = Path.GetFileName(path);
                var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (relative.StartsWith("docs/",StringComparison.OrdinalIgnoreCase)
                    ? !SafeDocumentPart(part) : !Safe(part) || Excluded(part))
                    continue;
                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (attributes.HasFlag(FileAttributes.Directory))
                    {
                        if (depth >= 10) continue;
                        int count = parents.Count;
                        try
                        {
                            Pin(path);
                            entries.Add(new Entry(relative, true));
                            Walk(path, depth + 1);
                        }
                        finally { while (parents.Count > count) parents.Pop().Dispose(); }
                        continue;
                    }
                    if (Path.GetExtension(part).ToLowerInvariant() is not
                        (".cs" or ".csproj" or ".sln" or ".slnx" or ".sql" or ".ps1" or ".md" or
                         ".js" or ".css" or ".cshtml" or ".html" or ".ts" or ".py" or ".xml" or ".json" or
                           ".config" or ".aspx" or ".psm1" or ".psd1" or ".txt" or ".yml" or ".yaml")) continue;
                    var entry = new Entry(relative, false);
                    if (wanted != null && !wanted.Contains(entry.Id)) continue;
                    using var file = CreateFileW(path, 0x80000000, FileShare.Read, 0, 3, OpenReparse, 0);
                    var info = Check(file, false);
                    if (info.High != 0 || info.Low > 65536) continue;
                    if (wanted == null && !(includeDocs && relative.StartsWith("docs/", StringComparison.OrdinalIgnoreCase)
                        && relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
                        entries.Add(entry);
                    else
                    {
                        var value = new UTF8Encoding(false, true).GetString(ReadBytes(file, (int)info.Low));
                        if (value.Contains('\0')) continue;
                        value = Redact(value);
                        entries.Add(entry with { Text = value });
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException) { }
            }
        }
    }

    static string Redact(string value) => Regex.Replace(value,
        @"(?im)^.*(?:password|connectionstring|api[_-]?key|secret|token|private key).*$", "[redacted]");

    public void Dispose()
    {
        while (parents.TryPop(out var h)) h.Dispose();
    }
}
