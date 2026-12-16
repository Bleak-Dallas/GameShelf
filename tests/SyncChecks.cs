using System.IO;
using System.Text.Json;
using GameShelf;

static class SyncChecks
{
    public static async Task Packaged(string dir)
    {
        var tools=ExportTools.Resolve(dir,null);
        Require(tools.Bundled && tools.State(dir)==Path.Combine(dir,"Accounts"),"Bundled lookup");
        Require(LibrarySync.PowerShell.StartsWith(tools.Folder,StringComparison.OrdinalIgnoreCase),"Private runtime");
        tools.Verify();
        Environment.SetEnvironmentVariable("STEAM_ID",null);
        Environment.SetEnvironmentVariable("STEAM_API_KEY",null);
        try
        {
            await LibrarySync.Fetch(tools,dir,new Progress<string>(),CancellationToken.None);
            throw new Exception("Expected an unconfigured profile");
        }
        catch(SyncError ex) when(ex.Message.Contains("Steam setup missing")) {}
        Require(!Directory.Exists(Path.Combine(tools.Folder,".private")),"Unexpected account state");
        Console.WriteLine("Bundled runtime, both script hashes, Legendary and first-run checks passed");
    }
    static void Require(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }
    public static async Task Live(string dir,string original)
    {
        using var db=new Library(dir);
        db.Import(original,_=>true);
        var tools=ExportTools.Resolve(dir,db.Source);
        var data=await LibrarySync.Fetch(tools,dir,new Progress<string>(Console.WriteLine),CancellationToken.None);
        db.ApplySync(data,_=>true);
        var saved=db.Games().SelectMany(g=>g.Rows).ToHashSet();
        Require(saved.SetEquals(data.Entries) && db.Source==Path.GetFullPath(original),"Live import mismatch");
        foreach(var store in data.Stores) Console.WriteLine($"{store} {saved.Count(x=>x.Store==store)}");
        Console.WriteLine("Live export matches temporary database");
    }
    public static async Task Offline(string dir)
    {
        var folder=Directory.CreateDirectory(Path.Combine(dir,"test tools")).FullName;
        var state=Directory.CreateDirectory(Path.Combine(folder,".private")).FullName;
        File.WriteAllText(Path.Combine(folder,"legendary.exe"),"test placeholder");
        File.WriteAllText(Path.Combine(state,"steam.xml"),"test placeholder");
        var script=Path.Combine(folder,"Export-GameLibrary.ps1");
        File.WriteAllText(script,"""
            param($OutputDirectory,$LegendaryPath)
            $mode=Get-Content -LiteralPath "$PSScriptRoot/mode"
            Write-Host "Fetching Epic library..."
            if($mode -eq 'exit'){ [Console]::Error.WriteLine('sample-sensitive-value'); exit 8 }
            if($mode -in 'delay','timeout','cancel'){ Start-Sleep -Seconds 15 }
            $out=Join-Path $OutputDirectory 'game-library.json'
            if($mode -eq 'invalid'){ Set-Content $out '{';exit 0 }
            $date=[datetime]::UtcNow
            $stores=@('Steam','GOG','Epic')
            if($mode -eq 'stale'){ $date=$date.AddDays(-1) }
            if($mode -eq 'partial'){ $stores=@('Steam') }
            @{ExportedAtUtc=$date;Stores=$stores;Entries=@(@{Store='Steam';Title='Sample';Id='99'})} |
              ConvertTo-Json -Depth 4 | Set-Content $out
            """);
        var tools=ExportTools.Inspect(folder);
        tools.Remember(dir);
        Require(ExportTools.Resolve(dir,null)==tools,"Saved location");
        using var db=new Library(dir);
        var original=Path.Combine(dir,"manual.json");
        File.WriteAllText(original,JsonSerializer.Serialize(new Snapshot(DateTimeOffset.UtcNow.AddHours(-2),["Steam"],[new("Steam","1","Original",null)])));
        db.Import(original,_=>true);
        var before=db.Dates()["Steam"];
        var progress=new Progress<string>();
        async Task ExpectFailure(string mode,Type type,string? reason=null)
        {
            File.WriteAllText(Path.Combine(folder,"mode"),mode);
            using var cancel=new CancellationTokenSource();
            if(mode=="cancel") cancel.CancelAfter(250);
            try
            {
                var result=await LibrarySync.Fetch(tools,dir,progress,cancel.Token,mode=="timeout"?TimeSpan.FromMilliseconds(250):null);
                db.ApplySync(result,_=>true);
                throw new Exception("Unexpected success "+mode);
            }
            catch(Exception ex) when(type.IsInstanceOfType(ex))
            {
                Require(!ex.Message.Contains("sample-sensitive-value") && (reason==null || ex.Message.Contains(reason)),mode+": "+ex.Message);
            }
            Require(db.Dates()["Steam"]==before && db.Games().Single().Title=="Original","Rollback "+mode);
        }
        await ExpectFailure("missing",typeof(SyncError),"GOG");
        File.WriteAllText(Path.Combine(state,"gog-refresh-token.xml"),"test placeholder");
        foreach(var mode in new[]{"exit","invalid","stale","partial","timeout","cancel"})
            await ExpectFailure(mode,mode=="cancel"?typeof(OperationCanceledException):mode=="invalid"?typeof(JsonException):typeof(SyncError),
                mode switch {"timeout"=>"timed out","exit"=>"Epic","stale" or "partial"=>"stale",_=>null});
        using(var busy=File.Open(Path.Combine(dir,"sync.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            await ExpectFailure("busy",typeof(SyncError),"Another sync");
        var fresh=await LibrarySync.Fetch(tools,dir,progress,CancellationToken.None);
        Require(db.ApplySync(fresh,_=>true) && db.Games().Single().Title=="Sample" && db.Source==original,"Sync preserves manual source");
        File.AppendAllText(script,"\n# changed");
        try {await LibrarySync.Fetch(tools,dir,progress,CancellationToken.None);throw new Exception("Changed script accepted");}
        catch(SyncError ex) when(ex.Message.Contains("changed")) {}
        Console.WriteLine("Offline sync checks passed");
    }
}
