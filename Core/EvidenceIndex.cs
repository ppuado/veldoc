using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

namespace Assistant;

public record IndexStorage(string Directory, Func<string,byte[],byte[]> Protect, Func<string,byte[],byte[]> Unprotect);
internal record Symbol(int Line,string Name);
internal record Evidence(Entry File,Symbol[] Symbols);
internal record Snapshot(List<Evidence> Entries,int Changed,int Removed,bool Partial);

// Always reopen and hash eligible text. Size and modification time can be forged.
// Only derived, protected symbols survive a request. Paths and bodies stay in memory.
internal sealed class EvidenceIndex(Workspace workspace, IndexStorage? storage)
{
    readonly SemaphoreSlim gate = new(1);
    static EvidenceIndex() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    string Scope(string user,string id,string root) => Workspace.Hash($"v1\0{user}\0{id}\0{root}");

    SqliteConnection Open()
    {
        if (storage != null) Directory.CreateDirectory(storage.Directory);
        var path = storage == null ? ":memory:" : Path.Combine(storage.Directory,"evidence.sqlite");
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=path,Pooling=false,DefaultTimeout=4}.ToString());
        try
        {
            db.Open();
            using var setup=db.CreateCommand();
            setup.CommandText="""
                PRAGMA temp_store=MEMORY;
                PRAGMA secure_delete=ON;
                CREATE TABLE IF NOT EXISTS evidence (
                    scope TEXT, entry TEXT, version TEXT, facts BLOB,
                    PRIMARY KEY(scope,entry));
                """;
            setup.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public void Clear(string user,string id,CancellationToken token)
    {
        var scope=Scope(user,id,workspace.LocalFolder(user,id));
        gate.Wait(token);
        try
        {
            using var db=Open();
            using var delete=db.CreateCommand();
            delete.CommandText="DELETE FROM evidence WHERE scope=$scope";
            delete.Parameters.AddWithValue("$scope",scope);
            delete.ExecuteNonQuery();
        }
        finally {gate.Release();}
    }

    public Snapshot Read(string user,string id,CancellationToken token,Action<int,int>? report=null)
    {
        var root=workspace.LocalFolder(user,id);
        var scope=Scope(user,id,root);
        gate.Wait(token);
        try
        {
            using var checkout=new Checkout(root);
            var entries=checkout.Scan(null,token).Where(e=>!e.Directory).ToArray();
            var files=checkout.Scan(entries.Select(e=>e.Id).ToHashSet(),token)
                .Where(e=>!e.Directory).ToArray();
            using var db=Open();
            using var transaction=db.BeginTransaction();
            using var command=db.CreateCommand();
            command.Transaction=transaction;
            command.Parameters.AddWithValue("$scope",scope);
            command.CommandText="SELECT entry,version,facts FROM evidence WHERE scope=$scope";
            Dictionary<string,(string Version,byte[] Data)> old=[];
            using (var reader=command.ExecuteReader())
                while (reader.Read()) old.Add(reader.GetString(0),(reader.GetString(1),(byte[])reader[2]));
            command.CommandText="INSERT OR REPLACE INTO evidence VALUES ($scope,$entry,$version,$facts)";
            var key=command.Parameters.Add("$entry",SqliteType.Text);
            var version=command.Parameters.Add("$version",SqliteType.Text);
            var facts=command.Parameters.Add("$facts",SqliteType.Blob);
            List<Evidence> result=[];
            int changed=0, size=0;
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if ((size+=file.Text!.Length)>12*1024*1024) break;
                if (result.Count%20==0) report?.Invoke(result.Count,files.Length);
                var name=Workspace.Hash(scope+file.Id);
                var hash=Workspace.Hash("symbols-v2:"+scope+file.Version);
                var purpose=scope+name+hash;
                Symbol[]? symbols=null;
                if (old.Remove(name,out var cached) && hash==cached.Version && storage!=null)
                {
                    try { symbols=JsonSerializer.Deserialize<Symbol[]>(storage.Unprotect(purpose,cached.Data)); }
                    catch (Exception e) when (e is CryptographicException or JsonException) { }
                }
                if (symbols==null)
                {
                    symbols=RepositorySearch.Symbols(file,token).Take(1024).Select(x=>new Symbol(x.Line,x.Name)).ToArray();
                    key.Value=name;
                    version.Value=hash;
                    var data=JsonSerializer.SerializeToUtf8Bytes(symbols);
                    facts.Value=storage?.Protect(purpose,data) ?? data;
                    command.ExecuteNonQuery();
                    changed++;
                }
                result.Add(new(file,symbols));
            }
            command.CommandText="DELETE FROM evidence WHERE scope=$scope AND entry=$entry";
            command.Parameters.Remove(version);
            command.Parameters.Remove(facts);
            foreach (var stale in old.Keys)
            {
                token.ThrowIfCancellationRequested();
                key.Value=stale;
                command.ExecuteNonQuery();
            }
            report?.Invoke(result.Count,files.Length);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return new(result,changed,old.Count,checkout.Truncated || result.Count<entries.Length);
        }
        finally {gate.Release();}
    }
}
