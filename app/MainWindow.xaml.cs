using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GameShelf;

public partial class MainWindow : Window
{
    readonly Library db;
    List<Game> games = [];
    Dictionary<string,DateTime> dates = [];
    string filter = "All games";
    static Brush ColorBrush(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public MainWindow(Library library,Covers? images=null)
    {
        db=library;
        covers=images??new Covers(db.Folder);
        online=!File.Exists(Path.Combine(db.Folder,"offline"));
        galleryMode=!File.Exists(Path.Combine(db.Folder,"list"));
        InitializeComponent();
        SourceInitialized += (_,_)=>StartDesktop();
        Closing += (_,args)=>{
            if(syncing!=null)
            {
                args.Cancel=true;
                quitAfterSync=true;
                syncing.Cancel();
            }
            else StopDesktop();
        };
        Closed += (_,_)=>{ covers.Dispose(); db.Dispose(); };
        SetMode();
        RefreshLibrary();
        Loaded += (_,_)=>Query.Focus();
    }
    public void Import(string path)
    {
        try
        {
            if(!db.Import(path,s=>MessageBox.Show(this,$"This file contains zero {s} listings. Remove all saved {s} listings?",
                "Confirm empty library",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)) return;
            RefreshLibrary();
            ClearFilters(this,new());
        }
        catch(Exception ex)
        {
            MessageBox.Show(this,ex.Message+"\n\nCheck the JSON file or choose another export.","Import failed",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    void Browse(object sender,RoutedEventArgs e)
    {
        if(syncing!=null) return;
        var picker = new OpenFileDialog { Title="Select your Game Library export", Filter="Game library JSON|*.json",FileName="game-library.json" };
        if(db.Source is string last && Directory.Exists(Path.GetDirectoryName(last))) picker.InitialDirectory=Path.GetDirectoryName(last);
        if(picker.ShowDialog(this)==true) Import(picker.FileName);
    }
    void Reload(object sender,RoutedEventArgs e) { if(db.Source is string path) Import(path); }
    void RefreshLibrary()
    {
        games=db.Games();
        dates=db.Dates();
        Again.Visibility=db.Source==null?Visibility.Collapsed:Visibility.Visible;
        Again.ToolTip=db.Source;
        Footer.Text=dates.Count==0?"Local library   ·   No export loaded":string.Join("     ",Snapshot.Known.Select(s=>
            dates.TryGetValue(s,out var date)?$"{s}  {date:g}":s+"  missing"));
        DrawNavigation();
        UpdateResults();
    }
    bool Multiple(Game g)=>g.Rows.Select(x=>x.Store).Distinct().Count()>1;
    void DrawNavigation()
    {
        Nav.Children.Clear();
        void Label(string name) => Nav.Children.Add(new TextBlock { Text=name, Foreground=ColorBrush("#9098B1"),FontSize=11,
            FontWeight=FontWeights.Bold,Margin=new(12,0,0,10) });
        void Item(string name,int n,string icon,string color)
        {
            var row=new DockPanel();
            var count=new TextBlock{Text=n.ToString(),Foreground=ColorBrush("#C2C6DD"),FontSize=13};
            DockPanel.SetDock(count,Dock.Right);
            row.Children.Add(count);
            row.Children.Add(new TextBlock{Text=icon,FontFamily=new FontFamily("Segoe MDL2 Assets"),Width=26,Foreground=ColorBrush(color)});
            row.Children.Add(new TextBlock{Text=name});
            var button=new Button{Content=row,Background=ColorBrush(filter==name?"#393353":"Transparent"),Margin=new(0,1,0,1),Padding=new(11,11,11,11)};
            button.Click+=(_,_)=>{filter=name; DrawNavigation();UpdateResults(); Query.Focus();};
            Nav.Children.Add(button);
        }
        Label("LIBRARY");
        Item("All games",games.Count,"\uE80A","#BAAEFF");
        Item("Multi-store",games.Count(Multiple),"\uE8C8","#BAAEFF");
        Nav.Children.Add(new Border{Height=30});
        Label("STORES");
        string[] colors=["#7CB8FF","#C59CFF","#F7CC8F"];
        for(int i=0;i<3;i++)
        {
            var s=Snapshot.Known[i];
            Item(s,games.Sum(g=>g.Rows.Count(r=>r.Store==s)),"\uE91F",colors[i]);
        }
    }
    void ClearFilters(object sender,RoutedEventArgs e)
    {
        filter="All games";
        Query.Clear();
        DrawNavigation();
        UpdateResults();
        Query.Focus();
    }
    void EmptyAction(object sender,RoutedEventArgs e)
    {
        if(games.Count==0) Browse(sender,e); else ClearFilters(sender,e);
    }
    List<Game> filtered=[];
    void Changed(object sender,TextChangedEventArgs e) { if(IsInitialized) UpdateResults(true); }
    void UpdateResults(bool queryOnly=false)
    {
        Heading.Text=filter;
        if(!queryOnly)
        {
        filtered=games.Where(g=>filter switch {
            "All games"=>true,"Multi-store"=>Multiple(g),_=>g.Rows.Any(x=>x.Store==filter)
        }).ToList();
        Summary.Text=$"{filtered.Count:N0} title groups   ·   {filtered.Sum(g=>g.Rows.Count(r=>!Snapshot.Known.Contains(filter)||r.Store==filter)):N0} store listings";
        }
        var results=Game.Search(filtered,Query.Text).ToList();
        Results.ItemsSource=results;
        LayoutTiles(0);
        if(!galleryMode && results.Count>0) Results.ScrollIntoView(results[0]);
        Hint.Visibility=Query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Clear.Visibility=filter=="All games" && Query.Text.Length==0?Visibility.Hidden:Visibility.Visible;
        Notice.Visibility=Query.Text.Trim().Length>0?Visibility.Visible:Visibility.Collapsed;
        Notice.Text="Possible matches included. Only the listed titles are confirmed. Check the edition before buying.";
        ResultLabel.Text=$"{results.Count:N0} results     ·     "+(galleryMode?"Select a cover for details":"Enter or double-click for details");
        Empty.Visibility=results.Count==0?Visibility.Visible:Visibility.Collapsed;
        EmptyLabel.Text=dates.Count==0?"Welcome to GameShelf":games.Count==0?"Your library is empty":"No match in this view";
        Instructions.Text=games.Count==0?"Connect Steam, GOG and Epic from Accounts, then select Sync library. Or import a saved library JSON to browse offline.":
            "Try a shorter title or clear your filters. Some editions and add-ons may be missing from the export.";
        Action.Content=games.Count==0?"Choose export…":"Show all games";
    }
    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control) { Query.Focus();Query.SelectAll(); }
        else if(e.Key==Key.Escape) { Query.Clear();Query.Focus(); }
        else if(Query.IsKeyboardFocused && e.Key==Key.Down && galleryMode && Results.Items.Count>0)
        { Gallery.UpdateLayout(); VisibleTiles().FirstOrDefault()?.Focus(); }
        else if(Query.IsKeyboardFocused && e.Key==Key.Down && Results.Items.Count>0)
        { Results.SelectedIndex=0; Results.Focus(); (Results.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); }
        else if(e.Key==Key.Enter && (Results.IsKeyboardFocusWithin||Query.IsKeyboardFocused) && Results.Items.Count>0)
        { if(Query.IsKeyboardFocused) Results.SelectedIndex=0; Details(sender,e); }
        else return;
        e.Handled=true;
    }
    void Details(object sender,RoutedEventArgs e)
    {
        if(Results.SelectedItem is not Game game) return;
        ShowGame(game);
    }
    void ShowGame(Game game)
    {
        var content=new StackPanel{Margin=new(24)};
        var dialog=new Window {Owner=this,Title="Store listings",Width=470,SizeToContent=SizeToContent.Height,MaxHeight=520,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        foreach(var row in game.Rows)
        {
            content.Children.Add(new TextBlock{Text=row.Title,FontSize=19,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
            content.Children.Add(new TextBlock{Text=$"Owned on {row.Store}   ·   ID {row.Id}",Foreground=ColorBrush("#94E4C8"),Margin=new(0,6,0,4)});
            content.Children.Add(new TextBlock{Text=$"{dates[row.Store]:g}   ·   "+(row.PlaytimeMinutes is long m?$"{m:N0} min":"Playtime unavailable"),Margin=new(0,0,0,12)});
            if(game.Split||game.Rows.Length>1)
            {
                var change=new Button{Content=game.Split?"Group with matching titles":"Show this listing separately",Margin=new(0,0,0,18)};
                change.Click+=(_,_)=>{db.Split(row,!game.Split);dialog.Close();RefreshLibrary();};
                content.Children.Add(change);
            }
        }
        CoverActions(content,dialog,game);
        var close=new Button{Content="Close",IsCancel=true,IsDefault=true};
        close.Click+=(_,_)=>dialog.Close();
        content.Children.Add(close);
        dialog.ShowDialog();
    }
}
