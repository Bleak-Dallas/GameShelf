using Microsoft.Data.Sqlite;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameShelf;

public record Listing(string Store, string Id, string Title, long? PlaytimeMinutes);
public record Snapshot(DateTimeOffset ExportedAtUtc, string[] Stores, Listing[] Entries)
{
    public static readonly string[] Known = ["Steam", "GOG", "Epic"];
    public static Snapshot Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var snapshot = doc.Deserialize<Snapshot>();
        if (snapshot is not { Stores.Length: > 0, Entries: not null }
            || snapshot.ExportedAtUtc == default
            || !Regex.IsMatch(doc.RootElement.GetProperty("ExportedAtUtc").GetString()!, @"(Z|[+-]\d\d:\d\d)$")
            || snapshot.Stores.Except(Known).Any()
            || snapshot.Stores.Distinct().Count() != snapshot.Stores.Length)
            throw new InvalidDataException("Expected a dated Game Library export with Steam, GOG or Epic stores.");
        HashSet<(string,string)> seen = [];
        foreach (var row in snapshot.Entries)
            if (row == null || !snapshot.Stores.Contains(row.Store) || string.IsNullOrWhiteSpace(row.Id)
                || string.IsNullOrWhiteSpace(row.Title) || row.PlaytimeMinutes < 0
                || !seen.Add((row.Store,row.Id)))
                throw new InvalidDataException("Invalid or duplicate store listing. Check the export and try again.");
        return snapshot;
    }
}

public class Library : IDisposable
{
    static Library() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    readonly SqliteConnection db;
    public string Folder => Path.GetDirectoryName(db.DataSource)!;
    public Library(string folder)
    {
        Directory.CreateDirectory(folder);
        db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder,"library.db"), Pooling = false }.ToString());
        try { db.Open(); Initialize(); }
        catch { db.Dispose(); throw; }
    }
    void Initialize()
    {
        using var schema=Command("PRAGMA user_version");
        var version=Convert.ToInt32(schema.ExecuteScalar());
        if(version>1) throw new InvalidDataException("This library needs a newer version of GameShelf.");
        using var existing=Command("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='games'");
        if(version==0 && Convert.ToInt32(existing.ExecuteScalar())>0)
        {
            var backups=Directory.CreateDirectory(Path.Combine(Folder,"backups"));
            var path=Path.Combine(backups.FullName,$"before-v1-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.db");
            using var copy=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString());
            copy.Open();
            db.BackupDatabase(copy);
            using var verify=copy.CreateCommand();
            verify.CommandText="PRAGMA quick_check";
            if(verify.ExecuteScalar() as string!="ok") throw new InvalidDataException("Database backup failed verification.");
        }
        if(version==1) return;
        using var tx=db.BeginTransaction();
        using var init = Command("""
            CREATE TABLE IF NOT EXISTS games(store TEXT, id TEXT, title TEXT, minutes INTEGER, PRIMARY KEY(store,id));
            CREATE TABLE IF NOT EXISTS imports(seq INTEGER PRIMARY KEY, store TEXT, ticks INTEGER, source TEXT, total INTEGER);
            CREATE TABLE IF NOT EXISTS separate(store TEXT, id TEXT, PRIMARY KEY(store,id));
            PRAGMA user_version=1;
            """,tx);
        init.ExecuteNonQuery();
        tx.Commit();
    }
    SqliteCommand Command(string sql, SqliteTransaction? tx = null, params object?[] args)
    {
        var c = db.CreateCommand();
        c.CommandText = sql;
        c.Transaction = tx;
        for (int i=0;i<args.Length;i++) c.Parameters.AddWithValue("@p"+i,args[i] ?? DBNull.Value);
        return c;
    }
    public string? Source
    {
        get { using var c = Command("SELECT source FROM imports WHERE source<>'' ORDER BY seq DESC LIMIT 1"); return c.ExecuteScalar() as string; }
    }
    public Dictionary<string,DateTime> Dates()
    {
        using var c = Command("SELECT store,MAX(ticks) FROM imports GROUP BY store");
        using var r = c.ExecuteReader();
        Dictionary<string,DateTime> dates = [];
        while(r.Read()) dates.Add(r.GetString(0), new DateTime(r.GetInt64(1), DateTimeKind.Utc).ToLocalTime());
        return dates;
    }
    public bool Import(string path, Func<string,bool> confirm) =>
        Commit(Snapshot.Read(path),Path.GetFullPath(path),confirm);

    public bool ApplySync(Snapshot snapshot,Func<string,bool> confirm) => Commit(snapshot,"",confirm);

    bool Commit(Snapshot data,string source,Func<string,bool> confirm)
    {
        var dates = Dates();
        using var tx = db.BeginTransaction();
        foreach (var store in data.Stores)
        {
            if (dates.TryGetValue(store,out var last) && last.ToUniversalTime() > data.ExportedAtUtc.UtcDateTime)
                throw new InvalidDataException($"This export is older than the saved {store} library.");
            int count = data.Entries.Count(x=>x.Store == store);
            using var remove = Command("DELETE FROM games WHERE store=@p0",tx,store);
            if (remove.ExecuteNonQuery()>0 && count==0 && !confirm(store)) return false;
            using var log = Command("INSERT INTO imports(store,ticks,source,total) VALUES(@p0,@p1,@p2,@p3)",
                tx,store,data.ExportedAtUtc.UtcTicks,source,count);
            log.ExecuteNonQuery();
        }
        foreach(var g in data.Entries)
        {
            using var add = Command("INSERT INTO games VALUES(@p0,@p1,@p2,@p3)",tx,g.Store,g.Id,g.Title,g.PlaytimeMinutes);
            add.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }
    public void Split(Listing game,bool split)
    {
        using var c = Command(split ? "INSERT OR IGNORE INTO separate VALUES(@p0,@p1)" :
            "DELETE FROM separate WHERE store=@p0 AND id=@p1",null,game.Store,game.Id);
        c.ExecuteNonQuery();
    }
    public List<Game> Games()
    {
        using var c = Command("SELECT store,id,title,minutes,separate.id FROM games LEFT JOIN separate USING(store,id) ORDER BY title,store");
        using var r = c.ExecuteReader();
        List<(Listing row,bool split)> items = [];
        while(r.Read()) items.Add((new(r.GetString(0),r.GetString(1),r.GetString(2),r.IsDBNull(3)?null:r.GetInt64(3)),!r.IsDBNull(4)));
        return items.GroupBy(x=>(x.row.Title.ToUpperInvariant(), x.split?x.row.Store:null, x.split?x.row.Id:null))
            .Select(g=>new Game(g.Select(x=>x.row).ToArray(),g.First().split)).OrderBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    public void Dispose() => db.Dispose();
}

public class Game(Listing[] rows, bool split)
{
    public Listing[] Rows => rows;
    public bool Split => split;
    public string Title => rows[0].Title;
    public string Stores {get;} = string.Join("   ·   ",rows.Select(x=>x.Store).Distinct());
    public string Initial => System.Globalization.StringInfo.GetNextTextElement(Title).ToUpperInvariant();
    public string Time => rows.FirstOrDefault(x=>x.PlaytimeMinutes!=null)?.PlaytimeMinutes switch
    {
        null => "—", 0 => "Unplayed", <60 and long m => $"{m} min", long m => $"{m/60.0:N1} h"
    };
    public string Tint => new[]{"#37345B","#20464C","#493043","#294060","#48402D"}[Math.Abs((int)Title[0]+Title.Length)%5];
    static string Normalize(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), "['’™®©]", ""),@"[^\p{L}\p{N}]+"," ").Trim();
    readonly string key = Normalize(rows[0].Title);
    static readonly Dictionary<string,string> Aliases = new() {
        ["gta"]="grand theft auto", ["bg3"]="baldurs gate 3", ["civ"]="civilization"
    };
    static readonly Dictionary<string,string> Numbers = new() {
        ["ii"]="2", ["iii"]="3", ["iv"]="4", ["v"]="5", ["vi"]="6", ["vii"]="7",
        ["viii"]="8", ["ix"]="9", ["x"]="10"
    };
    static string Expand(string s) => string.Join(" ",s.Split(' ').Select(w=>Aliases.GetValueOrDefault(w,Numbers.GetValueOrDefault(w,w))));
    readonly string expanded = Expand(Normalize(rows[0].Title));
    string[]? tokens;
    public static IEnumerable<Game> Search(IEnumerable<Game> games,string query)
    {
        var q = Normalize(query);
        if (q=="") return games;
        string alias = Expand(q);
        string[] words = alias.Split(' ');
        return games.Select(g=>(g,rank:g.Rank(q,alias,words))).Where(x=>x.rank<6).OrderBy(x=>x.rank).Select(x=>x.g);
    }
    int Rank(string q,string alias,string[] words)
    {
        if(key==q) return 0;
        if(key.StartsWith(q,StringComparison.Ordinal)) return 1;
        if(expanded==alias || expanded.StartsWith(alias+" ",StringComparison.Ordinal)) return 2;
        bool exactTokens=true;
        foreach(var word in words)
            if(!expanded.Contains(word,StringComparison.Ordinal)) {exactTokens=false;break;}
        if(exactTokens) return 3;
        if(expanded.Length>=3 && alias.StartsWith(expanded+" ",StringComparison.Ordinal)) return 4;
        if(q.Length<5) return 6;
        foreach(var word in words)
        {
            if(expanded.Contains(word,StringComparison.Ordinal)) continue;
            if(word.Length<5) return 6;
            bool matched=false;
            foreach(var token in tokens??=expanded.Split(' '))
                if(OneEdit(token,word)){matched=true;break;}
            if(!matched) return 6;
        }
        return 5;
    }
    static bool OneEdit(string a,string b)
    {
        if(Math.Abs(a.Length-b.Length)>1) return false;
        if(a.Length>b.Length) (a,b)=(b,a);
        int i=0;
        while(i<a.Length && a[i]==b[i]) i++;
        return i==a.Length || a.AsSpan(i+(a.Length==b.Length?1:0)).SequenceEqual(b.AsSpan(i+1));
    }
}
