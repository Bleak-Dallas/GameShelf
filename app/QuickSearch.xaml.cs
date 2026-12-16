using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace GameShelf;

public partial class QuickSearch : Window
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    List<Game> games=[];
    nint previous;
    bool closing;
    public QuickSearch(List<Game> library,Dictionary<string,DateTime> refreshed)
    {
        InitializeComponent();
        RefreshLibrary(library,refreshed);
        Closing+=(_,_)=>closing=true;
        Deactivated+=(_,_)=>{if(!closing) Close();};
    }
    public void RefreshLibrary(List<Game> library,Dictionary<string,DateTime> dates)
    {
        games=library;
        Freshness.Text=string.Join("    ·    ",Snapshot.Known.Select(s=>dates.TryGetValue(s,out var d)?$"{s} {d:d}":s+" missing"));
        SearchChanged(this,EventArgs.Empty);
    }
    public void Open()
    {
        previous=GetForegroundWindow();
        var bounds=Forms.Screen.FromHandle(previous).WorkingArea;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        void Center()
        {
            var scale=System.Windows.Media.VisualTreeHelper.GetDpi(this);
            int w=Math.Min(bounds.Width,(int)(Width*scale.DpiScaleX));
            int h=Math.Min(bounds.Height,(int)(Height*scale.DpiScaleY));
            SetWindowPos(handle,0,bounds.Left+(bounds.Width-w)/2,bounds.Top+(bounds.Height-h)/3,w,h,0x0014);
        }
        Center();
        Show();
        Center();
        Activate();
        Search.Focus();
    }
    public void Dismiss()
    {
        if(closing) return;
        closing=true;
        Close();
        if(previous!=0) SetForegroundWindow(previous);
    }
    void ExitSearch(object sender,RoutedEventArgs e)=>Dismiss();
    void SearchChanged(object sender,EventArgs e)
    {
        var results=Game.Search(games,Search.Text).ToList();
        Placeholder.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Matches.ItemsSource=results;
        Status.Text=results.Count==0?"No match in saved listings. Some editions or add-ons may be missing.":
            $"{results.Count:N0} results    ·    ↑ ↓ to inspect    ·    Check the exact edition below";
        if(results.Count>0)
        {
            Matches.SelectedIndex=0;
            Matches.ScrollIntoView(results[0]);
        }
        else Info.Visibility=Visibility.Collapsed;
    }
    void SelectGame(object sender,RoutedEventArgs e)
    {
        if(Matches.SelectedItem is not Game game) return;
        Info.Visibility=Visibility.Visible;
        ListingDetails.Text=string.Join("\n",game.Rows.Select(r=>$"{r.Store}  ·  {r.Title}  ·  ID {r.Id}"));
    }
    void Navigate(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape) Dismiss();
        else if(e.Key is Key.Down or Key.Up && Matches.Items.Count>0)
        {
            Matches.SelectedIndex=Math.Clamp(Matches.SelectedIndex+(e.Key==Key.Down?1:-1),0,Matches.Items.Count-1);
            Matches.ScrollIntoView(Matches.SelectedItem);
            Search.Focus();
        }
        else return;
        e.Handled=true;
    }
}
