using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace GameShelf;

public partial class MainWindow
{
    CancellationTokenSource? syncing;
    bool quitAfterSync;
    void Accounts(object sender,RoutedEventArgs e)
    {
        var menu=new System.Windows.Controls.ContextMenu{
            PlacementTarget=SyncFolder,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        // Keep the app-wide light text style out of native high-contrast menu templates.
        menu.Resources[typeof(System.Windows.Controls.TextBlock)]=new Style(typeof(System.Windows.Controls.TextBlock));
        if(!SystemParameters.HighContrast) menu.Style=(Style)FindResource("AccountMenu");
        SyncFolder.ContextMenu=menu;
        void Add(string label,RoutedEventHandler click)
        {
            var entry=new System.Windows.Controls.MenuItem{Header=label};
            if(!SystemParameters.HighContrast) entry.Style=(Style)FindResource("AccountItem");
            entry.Click+=click;
            menu.Items.Add(entry);
        }
        if(Directory.Exists(ExportTools.Package))
        {
            Add("Connect all three stores…",(_,_)=>ConnectStore(null));
            foreach(var store in Snapshot.Known) Add("Connect "+store+"…",(_,_)=>ConnectStore(store));
            menu.Items.Add(new System.Windows.Controls.Separator{Margin=new Thickness(8,3,8,3)});
        }
        Add("Use external exporter…",ChooseExporter);
        menu.IsOpen=true;
    }
    async void ConnectStore(string? store)
    {
        if(syncing!=null) return;
        if(MessageBox.Show(this,"A terminal will open for "+(store??"Steam, GOG and Epic")+
            ". Follow the prompts there. Successful setup switches sync to the built-in tools. Connect all three stores before syncing.",
            "Connect accounts",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK) return;
        using var setup=new CancellationTokenSource();
        syncing=setup;
        SyncFolder.IsEnabled=SyncButton.IsEnabled=false;
        Status("Finish account setup in the PowerShell window…");
        try
        {
            await LibrarySync.Connect(db.Folder,store,setup.Token);
            Status("Setup finished. Select Sync library when all three stores are connected.");
        }
        catch(SyncError ex){Status(ex.Message);}
        catch(Exception){Status("Account setup stopped. Retry from Accounts or repair the installation.");}
        finally
        {
            syncing=null;
            SyncFolder.IsEnabled=SyncButton.IsEnabled=true;
            if(quitAfterSync) Close();
        }
    }
    void Status(string message)
    {
        SyncStatus.Text=message;
        SyncStatus.Visibility=Visibility.Visible;
    }
    void ChooseExporter(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFolderDialog{Title="Select the trusted game-library folder"};
        if(picker.ShowDialog(this)!=true) return;
        try
        {
            var tools=ExportTools.Inspect(picker.FolderName);
            if(MessageBox.Show(this,$"Sync will run Export-GameLibrary.ps1 and legendary.exe from:\n\n{tools.Folder}\n\nOnly use tools you trust. Switching accounts may replace your saved listings.",
                "Use these sync tools?",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            tools.Remember(db.Folder);
            Status("Exporter folder saved. Select Sync library to refresh all stores.");
        }
        catch(SyncError ex){Status(ex.Message);}
        catch(Exception){Status("Could not save the exporter folder. Check file access.");}
    }
    async void SyncClick(object sender,RoutedEventArgs e)
    {
        if(syncing!=null)
        {
            syncing.Cancel();
            SyncButton.IsEnabled=false;
            Status("Cancelling sync…");
            return;
        }
        using var run=new CancellationTokenSource();
        syncing=run;
        SyncLabel.Text="Cancel sync";
        SyncFolder.IsEnabled=ImportButton.IsEnabled=Again.IsEnabled=Action.IsEnabled=false;
        Status("Checking sync tools…");
        try
        {
            var source=db.Source;
            var folder=db.Folder;
            var progress=new Progress<string>(message=>{
                if(syncing==run && !run.IsCancellationRequested) Status(message);
            });
            var fresh=await Task.Run(()=>LibrarySync.Fetch(ExportTools.Resolve(folder,source),folder,progress,run.Token));
            run.Token.ThrowIfCancellationRequested();
            var incoming=fresh.Entries.Select(g=>(g.Store,g.Id)).ToHashSet();
            var removed=games.SelectMany(g=>g.Rows).Where(g=>!incoming.Contains((g.Store,g.Id)))
                .GroupBy(g=>g.Store).Select(g=>$"{g.Key} ({g.Count()})").ToArray();
            if(removed.Length>0)
            {
                RestoreLibrary();
                if(MessageBox.Show(this,"These existing listings are missing from the refresh:\n"+string.Join(", ",removed)+
                    "\n\nCheck for a changed account or incomplete library. Replace the saved listings anyway?",
                    "Confirm library changes",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
                {Status("Sync declined. Saved library unchanged.");return;}
            }
            run.Token.ThrowIfCancellationRequested();
            db.ApplySync(fresh,_=>true);
            RefreshLibrary();
            overlay?.RefreshLibrary(games,dates);
            Status("Synced  ·  "+string.Join("    ",Snapshot.Known.Select(s=>$"{s} {fresh.Entries.Count(g=>g.Store==s)}")));
        }
        catch(OperationCanceledException){Status("Sync cancelled. Saved library unchanged.");}
        catch(SyncError ex){Status("Sync failed. "+ex.Message);}
        catch(InvalidDataException){Status("Sync failed. The snapshot is invalid or older than your saved library.");}
        catch(Exception){Status("Sync failed. Check the exporter folder, network and store sign-ins, then retry.");}
        finally
        {
            syncing=null;
            SyncLabel.Text="Sync library";
            SyncButton.IsEnabled=SyncFolder.IsEnabled=ImportButton.IsEnabled=Again.IsEnabled=Action.IsEnabled=true;
            if(quitAfterSync) Close();
        }
    }
}
