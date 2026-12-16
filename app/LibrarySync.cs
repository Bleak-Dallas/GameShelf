using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameShelf;

public sealed record ExportTools(string Folder,string ScriptHash,string LegendaryHash)
{
    public static string Package=>Path.Combine(AppContext.BaseDirectory,"Sync");
    public bool Bundled=>string.Equals(Folder,Package,StringComparison.OrdinalIgnoreCase);
    public string State(string data)=>Bundled?Path.Combine(data,"Accounts"):Path.Combine(Folder,".private");
    public string Setup=>Path.Combine(Folder,"Setup-GameLibrary.ps1");
    static string Expected(string name)
    {
        using var script=typeof(ExportTools).Assembly.GetManifestResourceStream(name)??throw new SyncError("Missing sync resource. Repair GameShelf.");
        return Convert.ToHexString(SHA256.HashData(script));
    }
    public static ExportTools BuiltIn()=>new(Package,Expected("Export-GameLibrary.ps1"),"6BE77857DC0A6DD33EA7442CE8B5291944EC6DA53757F81CA95B57CE794BAF5B");
    public void Verify()
    {
        if(Inspect(Folder)!=this || (Bundled && (this!=BuiltIn() || !File.Exists(Setup) ||
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Setup)))!=Expected("Setup-GameLibrary.ps1"))))
            throw new SyncError(Bundled?"Sync files changed. Repair the MSI installation.":"External tools changed. Verify the folder and select it again.");
    }
    public string Script=>Path.Combine(Folder,"Export-GameLibrary.ps1");
    public string Legendary=>Path.Combine(Folder,"legendary.exe");
    public static ExportTools Inspect(string directory)
    {
        string Hash(string name)
        {
            var file=Path.Combine(directory,name);
            if(!File.Exists(file)) throw new SyncError($"Missing {name}. Choose the exporter folder in Accounts.");
            using var stream=File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        return new(Path.GetFullPath(directory),Hash("Export-GameLibrary.ps1"),Hash("legendary.exe"));
    }
    public static ExportTools Resolve(string data,string? source)
    {
        var config=Path.Combine(data,"exporter.json");
        if(File.Exists(config))
            return JsonSerializer.Deserialize<ExportTools>(File.ReadAllText(config))??throw new SyncError("Select the exporter folder again.");
        // Only automatically use the original, reviewed pair beside output/game-library.json.
        var folder=source==null?null:Directory.GetParent(source)?.Parent?.FullName;
        if(Directory.Exists(Package) && (Directory.Exists(Path.Combine(data,"Accounts")) || folder==null ||
            !File.Exists(Path.Combine(folder,".private","steam.xml")) || !File.Exists(Path.Combine(folder,"Export-GameLibrary.ps1"))))
            return BuiltIn();
        if(folder==null) throw new SyncError("Choose your game-library folder with the … button before syncing.");
        return new(folder,"DF2F4DE935731AD3315D24B2B247E317B5271D69B51FC500969A231A61B43EA2",
            "6BE77857DC0A6DD33EA7442CE8B5291944EC6DA53757F81CA95B57CE794BAF5B");
    }
    public void Remember(string data)
    {
        var path=Path.Combine(data,"exporter.json");
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this));
        File.Move(path+".tmp",path,true);
    }
}

public sealed class SyncError(string message):Exception(message);

public static class LibrarySync
{
    public static string PowerShell
    {
        get
        {
            var path=Path.Combine(ExportTools.Package,"PowerShell","pwsh.exe");
            if(!Directory.Exists(ExportTools.Package))
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PowerShell","7","pwsh.exe");
            if(!File.Exists(path) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))!="1D95A10B09D3D2DE2AFBD95B2094A7DE1C4C7196381B73C4A47CB3338109861D")
                throw new SyncError("The packaged PowerShell runtime is missing or changed. Repair GameShelf.");
            return path;
        }
    }
    static string Setup(string store)=>$"Open Accounts to connect {store} or reconnect your external exporter.";
    public static async Task Connect(string data,string? store,CancellationToken token)
    {
        using var guard=Lock(data);
        var tools=ExportTools.BuiltIn();
        tools.Verify();
        if(store!=null && !Snapshot.Known.Contains(store)) throw new SyncError("Unknown store.");
        var info=new ProcessStartInfo(PowerShell){WorkingDirectory=tools.Folder,UseShellExecute=false};
        foreach(var arg in new[]{"-NoLogo","-NoProfile","-File",tools.Setup,"-StateDirectory",tools.State(data),"-LegendaryPath",tools.Legendary})
            info.ArgumentList.Add(arg);
        if(store!=null){info.ArgumentList.Add("-Stores");info.ArgumentList.Add(store);}
        using var setup=Process.Start(info)??throw new SyncError("Account setup could not start.");
        try {await setup.WaitForExitAsync(token);}
        catch(OperationCanceledException)
        {
            if(!setup.HasExited) setup.Kill(entireProcessTree:true);
            await setup.WaitForExitAsync();
            throw;
        }
        if(setup.ExitCode!=0) throw new SyncError("Setup did not finish. Reopen Accounts to try again.");
        Directory.CreateDirectory(tools.State(data));
        var config=Path.Combine(data,"exporter.json");
        if(File.Exists(config)) File.Delete(config);
    }
    public static async Task<Snapshot> Fetch(ExportTools tools,string data,IProgress<string> progress,
        CancellationToken cancellation,TimeSpan? timeout=null)
    {
        using var guard=Lock(data);
        if(!File.Exists(PowerShell)) throw new SyncError("Install PowerShell 7 in Program Files to sync.");
        tools.Verify();
        var state=tools.State(data);
        if(!File.Exists(Path.Combine(state,"steam.xml")) &&
            (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STEAM_ID")) ||
             string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STEAM_API_KEY"))))
            throw new SyncError("Steam setup missing. "+Setup("Steam"));
        if(!File.Exists(Path.Combine(state,"gog-refresh-token.xml")))
            throw new SyncError("GOG setup missing. "+Setup("GOG"));
        cancellation.ThrowIfCancellationRequested();
        var scratch=Directory.CreateTempSubdirectory("GameShelf-sync-");
        try
        {
            var info=new ProcessStartInfo(PowerShell) {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=tools.Folder,
                RedirectStandardError=true,RedirectStandardOutput=true,RedirectStandardInput=true
            };
            foreach(var arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-File",tools.Script,
                "-OutputDirectory",scratch.FullName,"-LegendaryPath",tools.Legendary})
                info.ArgumentList.Add(arg);
            if(tools.Bundled){info.ArgumentList.Add("-StateDirectory");info.ArgumentList.Add(state);}
            using var child=new Process{StartInfo=info};
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(timeout??TimeSpan.FromMinutes(5));
            var started=DateTimeOffset.UtcNow;
            if(!child.Start()) throw new SyncError("PowerShell could not start.");
            child.StandardInput.Close();
            string? current=null;
            // Only forward known progress labels. Never display command output or credential-bearing URLs.
            async Task Observe()
            {
                while(await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
                    foreach(var store in Snapshot.Known)
                        if(line==$"Fetching {store} library...")
                        {
                            current=store;
                            progress.Report($"Syncing {store}…");
                        }
            }
            var output=Observe();
            var errors=child.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try
            {
                await child.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await Task.WhenAll(output,errors).WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch(OperationCanceledException)
            {
                try {if(!child.HasExited) child.Kill(entireProcessTree:true);}
                catch(InvalidOperationException) {}
                await child.WaitForExitAsync().ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                throw new SyncError("Sync timed out. Check your connection and retry.");
            }
            cancellation.ThrowIfCancellationRequested();
            if(child.ExitCode!=0) throw new SyncError(current==null?"Exporter failed. Check PowerShell and the exporter folder.":
                $"{current} sync failed. Check your connection. "+Setup(current));
            var path=Path.Combine(scratch.FullName,"game-library.json");
            if(!File.Exists(path)) throw new SyncError("Exporter did not produce a library.");
            var snapshot=Snapshot.Read(path);
            if(!Snapshot.Known.ToHashSet().SetEquals(snapshot.Stores) ||
                snapshot.ExportedAtUtc<started || snapshot.ExportedAtUtc>DateTimeOffset.UtcNow.AddSeconds(1))
                throw new SyncError("Incomplete or stale export. All three stores must return a fresh library.");
            return snapshot;
        }
        finally
        {
            try {scratch.Delete(true);}
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
    }
    static FileStream Lock(string folder)
    {
        try {return File.Open(Path.Combine(folder,"sync.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new SyncError("Another sync is running. Wait for it to finish.");}
    }
}
