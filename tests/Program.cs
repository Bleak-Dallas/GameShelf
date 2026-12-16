using GameShelf;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Net.Http;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

class Checks
{
    static void MenuCheck(string folder)
    {
        var app=new App(resourcesOnly:true){ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        File.WriteAllText(Path.Combine(folder,"shortcut.json"),JsonSerializer.Serialize(Shortcut.Default with{Enabled=false}));
        var main=new MainWindow(new Library(folder));
        main.Show();
        var button=(Button)main.FindName("SyncFolder");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu=button.ContextMenu;
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        menu.UpdateLayout();
        var entries=menu.Items.OfType<MenuItem>().ToList();
        Check(entries.Count==5,"Expected all bundled account options");
        foreach(var item in entries)
        {
            var label=Descendants<TextBlock>(item).Single(t=>t.Text==(string)item.Header);
            Check(label.ActualWidth>0 && label.IsVisible,"Missing menu label");
            if(!SystemParameters.HighContrast)
            {
                var fg=((SolidColorBrush)label.Foreground).Color;
                var bg=((SolidColorBrush)menu.Background).Color;
                Check(fg.R>220 && bg.R<80,"Menu contrast");
            }
        }
        entries[1].Focus();
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(entries[1].IsHighlighted,"Keyboard highlight");
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(menu);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(".local");
        using(var output=File.Create(".local/accounts.png")) png.Save(output);
        menu.IsOpen=false;
        main.Close();
        Console.WriteLine("Accounts popup rendered with five labels and keyboard highlight.");
    }
    [DllImport("user32.dll")]
    static extern nint SendMessage(nint window,int message,nint id,nint data);
    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();
    static void DesktopChecks(string folder)
    {
        var application=new App(resourcesOnly:true){ShutdownMode=ShutdownMode.OnExplicitShutdown};
        application.InitializeComponent();
        var owner=new Window{Title="GameShelf shortcut test",Width=330,Height=130,Content=new TextBlock{Text="Testing quick search…"}};
        owner.Show();
        owner.Activate();
        var hwnd=new WindowInteropHelper(owner).Handle;
        var source=HwndSource.FromHwnd(hwnd);
        var first=new Shortcut(ModifierKeys.Control|ModifierKeys.Alt|ModifierKeys.Shift,Key.F8);
        var second=first with{Key=Key.F9};
        var path=Path.Combine(folder,"shortcut.json");
        File.WriteAllText(path,JsonSerializer.Serialize(first));
        QuickSearch? popup=null;
        void Show()
        {
            popup=new QuickSearch([new Game([new Listing("Steam","01","Test Game",0),new Listing("GOG","02","Test Game",null)],false),
                new Game([new Listing("Epic","03","Other",null)],false)],new(){{"Steam",DateTime.Today},{"GOG",DateTime.Today},{"Epic",DateTime.Today}});
            popup.Open();
        }
        using(var active=new Hotkey(source,folder,Show))
        {
            Check(active.Registered && active.Preference==first,"Initial registration");
            var other=Directory.CreateDirectory(Path.Combine(folder,"second")).FullName;
            File.WriteAllText(Path.Combine(other,"shortcut.json"),JsonSerializer.Serialize(second));
            using(var blockerSource=new HwndSource(new HwndSourceParameters("Conflicting shortcut")))
            using(var blocker=new Hotkey(blockerSource,other,()=>{}))
            {
                Check(blocker.Registered,"Test conflict registration");
                Check(active.Save(second)!=null && active.Preference==first && active.Registered,"Collision keeps prior binding");
                Check(active.Save(first with{Modifiers=ModifierKeys.None})!=null,"Reject bare letter");
            }
            Check(active.Save(second)==null && active.Registered,"Change shortcut");
            owner.Activate();
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
            Check(GetForegroundWindow()==hwnd,"Test window must be in front before opening");
            SendMessage(hwnd,0x0312,2,0);
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
            Check(popup is {IsVisible:true},"Open from hotkey message");
            var search=(TextBox)popup!.FindName("Search");
            Check(search.IsKeyboardFocused,"Focus on open");
            search.Text="tes";
            var detail=((TextBlock)popup.FindName("ListingDetails")).Text;
            Check(detail.Contains("Steam") && detail.Contains("GOG"),"Cross-store details");
            search.Text="missing";
            Check(((ListBox)popup.FindName("Matches")).Items.Count==0,"No matches");
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(search),0,Key.Escape)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent});
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
            Check(!popup.IsVisible,"Escape dismisses quick search");
            Check(GetForegroundWindow()==hwnd,"Escape restores the original window");
        }
        using(var restart=new Hotkey(source,folder,Show))
        {
            Check(restart.Registered && restart.Preference==second,"Release and persistence");
            Check(restart.Save(second with{Enabled=false})==null && !restart.Registered,"Disable");
        }
        using(var disabled=new Hotkey(source,folder,Show))
            Check(!disabled.Registered && !disabled.Preference.Enabled,"Remain disabled after restart");
        owner.Close();
        File.WriteAllText(Path.Combine(folder,"offline"),"1");
        var main=new MainWindow(new Library(folder));
        main.Show();
        Check(((ListBox)main.FindName("Results")).Items.Count==0,"Clean first launch");
        var input=Path.Combine(folder,"offline library.json");
        File.WriteAllText(input,JsonSerializer.Serialize(new Snapshot(DateTimeOffset.UtcNow.AddDays(-1),Snapshot.Known,
            [new("Steam","1","First",0),new("GOG","2","First",null),new("Epic","3","Second",null)])));
        main.Import(input);
        var query=(TextBox)main.FindName("Query");
        query.Text="fir";
        Check(((ListBox)main.FindName("Results")).Items.Count==1,"Import and filter offline");
        var tools=Path.Combine(folder,"sync tools");
        Directory.CreateDirectory(Path.Combine(tools,".private"));
        foreach(var f in new[]{"legendary.exe",".private/steam.xml",".private/gog-refresh-token.xml"}) File.WriteAllText(Path.Combine(tools,f),"test");
        File.WriteAllText(Path.Combine(tools,"Export-GameLibrary.ps1"),"""
            param($OutputDirectory,$LegendaryPath)
            Write-Host 'Fetching Epic library...'
            if(Test-Path "$PSScriptRoot/fail"){exit 1}
            $doc=Get-Content "$PSScriptRoot/../offline library.json" -Raw | ConvertFrom-Json
            $doc.ExportedAtUtc=[datetime]::UtcNow
            $doc.Entries[2].Title='Refreshed title'
            $doc | ConvertTo-Json -Depth 5 | Set-Content "$OutputDirectory/game-library.json"
            """);
        ExportTools.Inspect(tools).Remember(folder);
        void Sync(string expected)
        {
            ((Button)main.FindName("SyncButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var status=(TextBlock)main.FindName("SyncStatus");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(timer.Elapsed.TotalSeconds<20 && ((TextBlock)main.FindName("SyncLabel")).Text=="Cancel sync")
            {
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
                Thread.Sleep(40);
            }
            Check(status.Text.StartsWith(expected),"Sync UI "+status.Text);
        }
        Sync("Synced");
        File.WriteAllText(Path.Combine(tools,"fail"),"1");
        Sync("Sync failed");
        main.Close();
        File.Delete(input);
        main=new MainWindow(new Library(folder));
        main.Show();
        query=(TextBox)main.FindName("Query");
        query.Text="refreshed";
        Check(((ListBox)main.FindName("Results")).Items.Count==1,"Retain last good sync on restart");
        query.Focus();
        query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(query),0,Key.Down)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Check(((ListBox)main.FindName("Gallery")).IsKeyboardFocusWithin,"Arrow key moves to gallery");
        foreach(double scale in new[]{1.0,1.5,2.0})
        {
            var bitmap=new RenderTargetBitmap((int)(main.ActualWidth*scale),(int)(main.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(main);
            Check(((Button)main.FindName("SyncButton")).ActualWidth>100,"Sync remains available");
        }
        Console.WriteLine($"Offline first launch, sync, failure recovery, restart, keyboard and scaled rendering passed. Windows high contrast={SystemParameters.HighContrast}");
        string? dialogError=null;
        main.Dispatcher.InvokeAsync(()=>{
            var settings=main.OwnedWindows.Cast<Window>().Single();
            try
            {
                var panel=(StackPanel)settings.Content;
                var enable=Descendants<CheckBox>(panel).First();
                enable.IsChecked=true;
                enable.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Descendants<ComboBox>(panel).Single().SelectedItem=Shortcut.Name(first.Key);
                Descendants<Button>(panel).First(x=>x.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch(Exception ex){dialogError=ex.Message;}
            finally {if(settings.IsVisible) settings.Close();}
        },DispatcherPriority.ApplicationIdle);
        ((Button)main.FindName("ShortcutButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(dialogError==null && ((TextBlock)main.FindName("ShortcutLabel")).Text==first.ToString(),"Settings dialog save "+dialogError);
        main.Hide();
        SendMessage(new WindowInteropHelper(main).Handle,0x0312,1,0);
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
        var quick=application.Windows.OfType<QuickSearch>().Single();
        ((TextBox)quick.FindName("Search")).Text="first";
        Check(((TextBlock)quick.FindName("ListingDetails")).Text.Contains("GOG"),"Overlay uses all stores independent of filter");
        quick.Dismiss();
        main.Close();
        using var verifySource=new HwndSource(new HwndSourceParameters("Check release"));
        using var verify=new Hotkey(verifySource,folder,Show);
        Check(verify.Registered && verify.Preference==first,"Closing library releases shortcut");
        Console.WriteLine("Desktop shortcut, conflict, persistence, overlay, focus and release checks passed");
    }
    sealed class FakeImages : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            if(request.RequestUri!.Host=="api.gog.com")
                return Task.FromResult(new HttpResponseMessage {Content=new StringContent(
                    """{"_links":{"boxArtImage":{"href":"https://images.gog-statics.com/test.jpg"}}}""")});
            using var bytes=new MemoryStream();
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(10,15,96,96,PixelFormats.Bgra32,null,new byte[600],40)));
            encoder.Save(bytes);
            return Task.FromResult(new HttpResponseMessage {Content=new ByteArrayContent(bytes.ToArray())});
        }
    }
    static void CacheTests(string folder)
    {
        var handler=new FakeImages();
        using var covers=new Covers(folder,handler);
        var g=new Game([new Listing("Steam","42","Test",null)],false);
        BitmapSource? Read(bool online)=>covers.Load(g,online,CancellationToken.None).GetAwaiter().GetResult();
        Check(Read(false)==null && handler.Calls==0,"Offline cache miss");
        Check(Read(true)!=null && handler.Calls==1,"Download");
        Check(Read(false)!=null && handler.Calls==1,"Offline hit");
        var path=Directory.GetFiles(Path.Combine(folder,"covers")).Single();
        File.WriteAllText(path,"corrupt");
        Check(Read(false)==null && Read(true)!=null && handler.Calls==2,"Repair corrupt cover");
        covers.Replace(g,path);
        covers.Clear();
        Check(covers.HasCustom(g) && Read(false)!=null && !File.Exists(path),"Preserve manual art");
        covers.Reset(g);
        Check(Read(false)==null,"Remove manual art");
    }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var c=VisualTreeHelper.GetChild(parent,i);
            if(c is T item) yield return item;
            foreach(var next in Descendants<T>(c)) yield return next;
        }
    }
    static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }
    static void UpgradeChecks(string folder)
    {
        var dir=Path.Combine(folder,"preview with spaces");
        var input=Path.Combine(folder,"preview.json");
        Listing a=new("Steam","11","Shared",60),b=new("GOG","22","Shared",null);
        File.WriteAllText(input,JsonSerializer.Serialize(new Snapshot(DateTimeOffset.UtcNow,["Steam","GOG"],[a,b])));
        using(var old=new Library(dir))
        {
            old.Import(input,_=>true);
            old.Split(a,true);
            using var images=new Covers(dir,new FakeImages());
            var game=old.Games().Single(g=>g.Split);
            images.Load(game,true,CancellationToken.None).GetAwaiter().GetResult();
            images.Replace(game,Directory.GetFiles(Path.Combine(dir,"covers")).Single());
        }
        var setting=Path.Combine(dir,"shortcut.json");
        File.WriteAllText(setting,JsonSerializer.Serialize(Shortcut.Default with{Enabled=false}));
        var original=File.ReadAllText(setting);
        using(var raw=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(dir,"library.db")};Pooling=False"))
        {
            raw.Open();
            using var cmd=raw.CreateCommand();
            cmd.CommandText="PRAGMA user_version=0";
            cmd.ExecuteNonQuery();
        }
        using(var upgraded=new Library(dir))
        using(var art=new Covers(dir,new FakeImages()))
        {
            Check(upgraded.Games().Count==2 && art.HasCustom(upgraded.Games().Single(g=>g.Split)) && File.ReadAllText(setting)==original,"Upgrade preserves edits");
            upgraded.Split(a,false);
        }
        using(var restart=new Library(dir)) Check(restart.Games().Count==1,"Restart after upgrade");
        var backup=Directory.GetFiles(Path.Combine(dir,"backups"),"before-v1-*.db").Single();
        var recovery=Directory.CreateDirectory(Path.Combine(folder,"recover")).FullName;
        File.Copy(backup,Path.Combine(recovery,"library.db"));
        using var restored=new Library(recovery);
        Check(restored.Games().Count==2 && restored.Games().Any(g=>g.Split),"Recover pre-upgrade edits");
        Console.WriteLine("Upgrade, backup, offline restart and recovery passed");
    }
    [STAThread]
    static void Main(string[] args)
    {
        var temp=Directory.CreateTempSubdirectory("GameShelf-");
        try
        {
            if(args.Contains("--menu")) {MenuCheck(temp.FullName);return;}
            if(args.Contains("--desktop")) {DesktopChecks(temp.FullName);return;}
            if(args.Contains("--sync")) {SyncChecks.Offline(temp.FullName).GetAwaiter().GetResult();return;}
            if(args.Contains("--packaged")) {SyncChecks.Packaged(temp.FullName).GetAwaiter().GetResult();return;}
            if(args.Contains("--live-sync")) {SyncChecks.Live(temp.FullName,args[0]).GetAwaiter().GetResult();return;}
            var file=Path.Combine(temp.FullName,"input.json");
            var date=DateTimeOffset.UtcNow;
            Listing a=new("Steam","001","Baldur’s Gate 3",0), b=new("GOG","001","Baldur’s Gate 3",null),
                c=new("Epic","x","Cyberpunk 2077",null), d=new("Steam","2","Game",6);
            void Write(string[] stores,params Listing[] rows) =>
                File.WriteAllText(file,JsonSerializer.Serialize(new Snapshot(date,stores,rows)));
            using(var db=new Library(temp.FullName))
            {
                bool Import()=>db.Import(file,_=>false);
                void Reject()
                {
                    var before=db.Dates();
                    try { Import(); throw new Exception("Accepted invalid file"); }
                    catch(Exception ex) when(ex is JsonException or InvalidDataException) {}
                    Check(db.Games().Sum(g=>g.Rows.Length)==4 && db.Dates().SequenceEqual(before),"Rollback");
                }
                Write(Snapshot.Known,a,b,c,d);
                Check(Import()&&Import(),"Import twice");
                var games=db.Games();
                Check(games.Count==3 && Game.Search(games,"baldurs gate").Single().Rows.Length==2,"Grouping");
                Check(Game.Search(games,"cyberpnk").Single().Rows.Single()==c,"Typo");
                Check(Game.Search(games,"Game Deluxe Edition").Single().Rows.Single()==d,"Edition");
                Game Named(string name)=>new([a with{Title=name}],false);
                Game[] sample=[Named("Game III"),Named("Game II"),Named("Grand Theft Auto V")];
                Check(Game.Search(sample,"Game II").First().Title=="Game II","Sequel priority");
                Check(Game.Search(sample,"gta 5").Single().Title=="Grand Theft Auto V","Alias");
                db.Split(b,true);
                Check(Import()&&db.Games().Count==4,"Preserve split");
                db.Split(b,false);
                Write(["Steam"],a,a); Reject();
                Write(["Epic"],a); Reject();
                Write(["Steam"],a with{PlaytimeMinutes=-1}); Reject();
                Write(["Steam"],a with{Title=" "}); Reject();
                File.WriteAllText(file,"{"); Reject();
                date=date.AddDays(-1); Write(["Steam"],a); Reject();
                date=date.AddDays(2);
                Write(["Steam","GOG"],d);
                Check(!Import() && db.Games().Count==3,"Cancel empty store rollback");
                Write(["Steam"],a);
                Check(Import() && db.Games().SelectMany(g=>g.Rows).ToHashSet().SetEquals([a,b,c]),"Subset");
                Write(["Steam"]);
                Check(db.Import(file,_=>true) && db.Games().Sum(x=>x.Rows.Length)==2,"Confirmed empty");
            }
            File.Delete(file);
            using(var reopened=new Library(temp.FullName)) Check(reopened.Games().Count==2,"Offline restart");
            CacheTests(temp.FullName);
            UpgradeChecks(temp.FullName);
            Console.WriteLine("Synthetic checks and cover cache checks passed");
            if(args.Length==0) return;
            var source=Snapshot.Read(args[0]);
            var folder=Path.Combine(temp.FullName,"baseline");
            File.Copy(args[0],file);
            using(var db=new Library(folder))
            {
                db.Import(file,_=>false);
                db.Import(file,_=>false);
            }
            File.Delete(file);
            using var saved=new Library(folder);
            var all=saved.Games();
            Check(all.SelectMany(g=>g.Rows).ToHashSet().SetEquals(source.Entries),"Round trip");
            Console.WriteLine($"{source.Entries.Length} listings, {all.Count} groups, {all.Count(g=>g.Rows.Select(x=>x.Store).Distinct().Count()>1)} multi-store");
            var app=new App(resourcesOnly:true);
            app.InitializeComponent();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            bool live=args.Contains("--sample");
            using var covers=new Covers(folder,live?null:new FakeImages());
            var window=new MainWindow(saved,covers);
            window.Measure(new Size(1130,770));window.Arrange(new Rect(0,0,1130,770));window.UpdateLayout();
            var grid=(Grid)window.Content;
            grid.Measure(new Size(1100,720));grid.Arrange(new Rect(0,0,1100,720));grid.UpdateLayout();
            var gallery=(ListBox)window.FindName("Gallery");
            var buttons=Descendants<Button>(gallery).Where(b=>b.DataContext is Tile).ToArray();
            Check(buttons.Length>0 && buttons.Length<30,"Gallery virtualization");
            foreach(var button in buttons) button.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var start=System.Diagnostics.Stopwatch.StartNew();
            bool Painted(Button b)=>Descendants<Border>(b).Any(x=>x.Background is ImageBrush {ImageSource:not null});
            while(start.Elapsed.TotalSeconds<(live?25:5) && buttons.Any(b=>!Painted(b)))
            {
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
                Thread.Sleep(25);
            }
            foreach(var group in buttons.GroupBy(b=>((Tile)b.DataContext).Game.Stores))
                Console.WriteLine($"{group.Key} painted {group.Count(Painted)}/{group.Count()}");
            Check(buttons.Any(Painted),"Visible art");
            var bmp=new RenderTargetBitmap(1100,720,96,96,PixelFormats.Pbgra32);
            bmp.Render(grid);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory(".local");
            using(var output=File.Create(live?".local/gallery.png":".local/preview.png")) png.Save(output);
            void Click(string name)
            {
                ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);
                grid.UpdateLayout();
            }
            var scroll=Descendants<ScrollViewer>(gallery).First();
            scroll.ScrollToVerticalOffset(1200);
            grid.UpdateLayout();
            var offset=scroll.VerticalOffset;
            Click("Lines");
            Console.WriteLine($"Gallery y={offset} list index={Descendants<ScrollViewer>((ListBox)window.FindName("Results")).First().VerticalOffset}");
            Check(gallery.Visibility==Visibility.Collapsed,"List mode");
            Click("Tiles");
            Check(gallery.Visibility==Visibility.Visible,"Gallery mode");
            grid.UpdateLayout();
            scroll=Descendants<ScrollViewer>(gallery).First();
            Console.WriteLine($"Restored y={scroll.VerticalOffset}");
            Check(Math.Abs(scroll.VerticalOffset-offset)<300,"Preserve gallery position after list toggle");
            Check(window.FindName("Query") is TextBox,"Search field");
            var query=(TextBox)window.FindName("Query");
            query.Text=all.First().Title;
            Check(((ListBox)window.FindName("Results")).Items.Count>0,"UI search");
            var times=new List<double>();
            var layout=new List<double>();
            foreach(var g in all.Take(60))
            {
                var clock=System.Diagnostics.Stopwatch.StartNew();
                query.Text=g.Title;
                grid.UpdateLayout();
                layout.Add(clock.Elapsed.TotalMilliseconds);
                bmp.Render(grid);
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"Offscreen query through render p95 {times.Order().ElementAt((int)Math.Ceiling(times.Count*.95)-1):F1} ms");
            Console.WriteLine($"Query through layout p95 {layout.Order().ElementAt((int)Math.Ceiling(layout.Count*.95)-1):F1} ms");
            Console.WriteLine("Window and search smoke test passed");
        }
        finally { temp.Delete(true); }
    }
}
