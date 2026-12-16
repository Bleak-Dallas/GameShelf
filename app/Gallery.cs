using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameShelf;

public record Tile(Game Game,double Width,double Height);

public partial class MainWindow
{
    readonly Covers covers;
    bool online, galleryMode;
    int columns=1;
    readonly Dictionary<Button,CancellationTokenSource> requests=[];
    static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T value) yield return value;
            else foreach(var item in Children<T>(child)) yield return item;
        }
    }
    IEnumerable<Button> VisibleTiles()=>Children<Button>(Gallery).Where(b=>b.DataContext is Tile);
    int Anchor()
    {
        var list=galleryMode?Gallery:Results;
        var scroll=Children<ScrollViewer>(list).FirstOrDefault();
        if(scroll==null) return 0;
        if(!galleryMode) return (int)scroll.VerticalOffset;
        if(Gallery.Items.Count==0) return 0;
        var first=(Tile[])Gallery.Items[0];
        var height=Gallery.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement { ActualHeight: >0 } row
            ? row.ActualHeight : scroll.ExtentHeight/Gallery.Items.Count;
        return height>0?(int)Math.Floor((scroll.VerticalOffset+0.5)/height)*first.Length:0;
    }
    void GallerySize(object sender,SizeChangedEventArgs e)
    {
        if(e.WidthChanged && galleryMode) LayoutTiles(Anchor());
    }
    void LayoutTiles(int index)
    {
        if(!galleryMode) return;
        double width=Math.Max(300,Gallery.ActualWidth-SystemParameters.VerticalScrollBarWidth-6);
        columns=Math.Max(2,(int)(width/158));
        double cell=Math.Floor(width/columns);
        Gallery.ItemsSource=((List<Game>)Results.ItemsSource).Select(g=>new Tile(g,cell,Math.Round((cell-10)*1.45))).Chunk(columns).ToArray();
        if(index==0) Children<ScrollViewer>(Gallery).FirstOrDefault()?.ScrollToTop();
        else if(Gallery.Items.Count>0)
        {
            Gallery.UpdateLayout();
            var scroll=Children<ScrollViewer>(Gallery).FirstOrDefault();
            if(scroll!=null) scroll.ScrollToVerticalOffset(index/columns*scroll.ExtentHeight/Gallery.Items.Count);
        }
    }
    void SetMode()
    {
        Gallery.Visibility=galleryMode?Visibility.Visible:Visibility.Collapsed;
        StoreLabel.Visibility=TimeLabel.Visibility=Results.Visibility=galleryMode?Visibility.Collapsed:Visibility.Visible;
        Tiles.Background=ColorBrush(galleryMode?"#51437B":"#282F42");
        Lines.Background=ColorBrush(!galleryMode?"#51437B":"#282F42");
    }
    void Preference(string name,bool enabled)
    {
        try {
            var path=Path.Combine(db.Folder,name);
            if(enabled) File.WriteAllText(path,"1");
            else if(File.Exists(path)) File.Delete(path);
        } catch(Exception ex) {MessageBox.Show(this,ex.Message,"Could not save preference");}
    }
    void SwitchView(object sender,RoutedEventArgs e)
    {
        if(galleryMode==(sender==Tiles)) return;
        int index=Anchor();
        galleryMode=!galleryMode;
        Preference("list",!galleryMode);
        SetMode();
        UpdateLayout();
        if(galleryMode) LayoutTiles(index);
        else {
            Gallery.ItemsSource=null;
            Children<ScrollViewer>(Results).FirstOrDefault()?.ScrollToVerticalOffset(index);
        }
        ResultLabel.Text=$"{Results.Items.Count:N0} results     ·     "+(galleryMode?"Select a cover for details":"Enter or double-click for details");
    }
    void OpenTile(object sender,RoutedEventArgs e)
    {
        if(((Button)sender).DataContext is Tile t) ShowGame(t.Game);
    }
    void TileChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(sender is Button {IsLoaded:true} b) Paint(b);
    }
    void TileLoaded(object sender,RoutedEventArgs e)=>Paint((Button)sender);
    void TileUnloaded(object sender,RoutedEventArgs e)=>Stop((Button)sender);
    void Stop(Button button)
    {
        if(requests.Remove(button,out var active)) active.Cancel();
    }
    async void Paint(Button button)
    {
        Stop(button);
        if(button.DataContext is not Tile tile) return;
        var stack=(StackPanel)button.Content;
        var frame=(Border)stack.Children[0];
        var image=(Border)((Grid)frame.Child).Children[1];
        image.Background=null;
        using var source=new CancellationTokenSource();
        requests[button]=source;
        try
        {
            var bitmap=await covers.Load(tile.Game,online,source.Token);
            if(bitmap!=null && !source.IsCancellationRequested && ReferenceEquals(button.DataContext,tile))
                image.Background=new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};
        }
        catch(OperationCanceledException) {}
        catch(ObjectDisposedException) {}
        finally { if(requests.GetValueOrDefault(button)==source) requests.Remove(button); }
    }
    void Repaint()
    {
        foreach(var b in VisibleTiles().ToArray()) Paint(b);
    }
    void CoverActions(StackPanel panel,Window owner,Game game)
    {
        void Add(string label,Action action)
        {
            var b=new Button{Content=label,Margin=new(0,0,0,8)};
            b.Click+=(_,_)=>{
                try {action();Repaint();owner.Close();}
                catch(Exception ex){MessageBox.Show(owner,ex.Message,"Cover not updated");}
            };
            panel.Children.Add(b);
        }
        Add("Choose local cover…",()=>{
            var picker=new OpenFileDialog{Filter="Cover images|*.jpg;*.jpeg;*.png"};
            if(picker.ShowDialog(owner)==true) covers.Replace(game,picker.FileName);
        });
        if(covers.HasCustom(game)) Add("Restore store cover",()=>covers.Reset(game));
        else if(online) Add("Retry missing artwork",covers.Retry);
    }
    void CoverSettings(object sender,RoutedEventArgs e)
    {
        var panel=new StackPanel{Margin=new(24)};
        var owner=new Window{Owner=this,Title="Cover settings",Width=425,ResizeMode=ResizeMode.NoResize,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Content=panel};
        var toggle=new CheckBox{Content="Load artwork from stores while browsing",IsChecked=online,Foreground=Brushes.White};
        toggle.Click+=(_,_)=>{online=toggle.IsChecked==true; Preference("offline",!online);Repaint();};
        panel.Children.Add(toggle);
        panel.Children.Add(new TextBlock{Text="Only visible games request artwork. Steam and GOG receive product IDs. Epic images use Legendary’s local metadata. Turn this off to use saved images only.",TextWrapping=TextWrapping.Wrap,Margin=new(0,14,0,20)});
        var retry=new Button{Content="Retry missing covers",Margin=new(0,0,0,8)};
        retry.Click+=(_,_)=>{covers.Retry();Repaint();owner.Close();};
        panel.Children.Add(retry);
        var clear=new Button{Content="Clear downloaded covers…"};
        clear.Click+=(_,_)=>{
            if(MessageBox.Show(owner,"Clear downloaded covers and pause downloads? Your custom images will stay.","Clear covers",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            online=false;toggle.IsChecked=false;Preference("offline",true);
            foreach(var b in requests.Keys.ToArray()) Stop(b);
            try {covers.Clear();} catch(Exception ex){MessageBox.Show(owner,ex.Message);}
            Repaint();
        };
        panel.Children.Add(clear);
        owner.ShowDialog();
    }
}
