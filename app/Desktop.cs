using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace GameShelf;

public partial class MainWindow
{
    Hotkey? binding;
    Forms.NotifyIcon? tray;
    QuickSearch? overlay;
    void StartDesktop()
    {
        var source=(HwndSource)PresentationSource.FromVisual(this);
        binding=new Hotkey(source,db.Folder,ToggleSearch);
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Open Library",null,(_,_)=>RestoreLibrary());
        menu.Items.Add("Quick Search",null,(_,_)=>Dispatcher.InvokeAsync(ToggleSearch));
        menu.Items.Add("Quick search hotkey…",null,(_,_)=>Dispatcher.InvokeAsync(()=>{RestoreLibrary();ConfigureShortcut(this,new());}));
        menu.Items.Add("Quit",null,(_,_)=>Dispatcher.InvokeAsync(Close));
        tray=new Forms.NotifyIcon{Icon=TrayIcon(),ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>RestoreLibrary();
        UpdateShortcut();
        if(binding.Error!=null) Loaded+=ShowConflict;
    }
    static System.Drawing.Icon TrayIcon()
    {
        using var stream=Application.GetResourceStream(new Uri("/GameShelf;component/Assets/gameshelf.ico",UriKind.Relative)).Stream;
        using var icon=new System.Drawing.Icon(stream,32,32);
        return (System.Drawing.Icon)icon.Clone();
    }
    void ShowConflict(object sender,RoutedEventArgs e)
    {
        Loaded-=ShowConflict;
        Dispatcher.InvokeAsync(()=>ConfigureShortcut(this,new()));
    }
    void RestoreLibrary()
    {
        if(!IsVisible) Show();
        if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
    }
    void StopDesktop()
    {
        binding?.Dispose();
        binding=null;
        overlay?.Close();
        if(tray!=null)
        {
            tray.Visible=false;
            tray.Icon?.Dispose();
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            tray=null;
        }
    }
    void UpdateShortcut()
    {
        if(binding==null || tray==null) return;
        ShortcutLabel.Text=binding.Error==null?binding.Preference.ToString():"Unavailable · change";
        tray.Text="GameShelf  ·  "+ShortcutLabel.Text;
    }
    void ToggleSearch()
    {
        if(binding==null || !IsEnabled) return;
        if(overlay!=null){ overlay.Dismiss();return; }
        overlay=new QuickSearch(games,dates);
        overlay.Closed+=(_,_)=>overlay=null;
        overlay.Open();
    }
    void ConfigureShortcut(object sender,RoutedEventArgs e)
    {
        if(binding==null || !IsEnabled) return;
        var panel=new StackPanel{Margin=new(24)};
        var dialog=new Window{Owner=this,Title="Quick search hotkey",Background=Background,Width=470,
            ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
        void Label(string text)=>panel.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=ColorBrush("#BEC6DD"),Margin=new(0,8,0,14)});
        CheckBox Box(string name)=>new(){Content=name,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,15,0)};
        var enabled=Box("Enable global shortcut");
        panel.Children.Add(enabled);
        Label("Choose Ctrl or Alt, optionally add Shift, then select a key. The shortcut works while GameShelf is running.");
        var control=Box("Ctrl");
        var alt=Box("Alt");
        var shift=Box("Shift");
        var key=new ComboBox{ItemsSource=Shortcut.Keys.Select(Shortcut.Name).ToArray(),Width=95,Padding=new(6),MaxDropDownHeight=220};
        key.Resources[typeof(TextBlock)]=new Style(typeof(TextBlock));
        System.Windows.Automation.AutomationProperties.SetName(key,"Shortcut key");
        var row=new StackPanel{Orientation=Orientation.Horizontal,Children={control,alt,shift,key}};
        panel.Children.Add(row);
        var preview=new TextBlock{FontSize=19,Foreground=ColorBrush("#C7BAFF"),Margin=new(0,15,0,8)};
        panel.Children.Add(preview);
        var error=new TextBlock{Foreground=ColorBrush("#FFD99E"),TextWrapping=TextWrapping.Wrap};
        panel.Children.Add(error);
        Label("Hide to tray keeps quick search available. Closing the library with X or choosing Quit exits GameShelf.");
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        panel.Children.Add(actions);
        var reset=new Button{Content="Default"};
        var cancel=new Button{Content="Cancel",IsCancel=true,Margin=new(8,0,8,0)};
        var save=new Button{Content="Save shortcut",IsDefault=true,Background=ColorBrush("#51437B")};
        actions.Children.Add(reset);actions.Children.Add(cancel);actions.Children.Add(save);
        Shortcut Read()
        {
            if(enabled.IsChecked!=true) return binding.Preference with{Enabled=false};
            var mods=(control.IsChecked==true?ModifierKeys.Control:0)|(alt.IsChecked==true?ModifierKeys.Alt:0)|(shift.IsChecked==true?ModifierKeys.Shift:0);
            return new(mods,key.SelectedIndex<0?Key.None:Shortcut.Keys[key.SelectedIndex]);
        }
        void Refresh()
        {
            row.IsEnabled=enabled.IsChecked==true;
            var next=Read();
            preview.Text=next.Valid?next.ToString():"Choose Ctrl or Alt";
            save.IsEnabled=next.Valid;
            error.Text="";
        }
        void Set(Shortcut value)
        {
            enabled.IsChecked=value.Enabled;
            control.IsChecked=value.Modifiers.HasFlag(ModifierKeys.Control);
            alt.IsChecked=value.Modifiers.HasFlag(ModifierKeys.Alt);
            shift.IsChecked=value.Modifiers.HasFlag(ModifierKeys.Shift);
            key.SelectedIndex=Array.IndexOf(Shortcut.Keys,value.Key);
            Refresh();
        }
        foreach(var box in new[]{enabled,control,shift,alt}) box.Click+=(_,_)=>Refresh();
        key.SelectionChanged+=(_,_)=>Refresh();
        reset.Click+=(_,_)=>Set(Shortcut.Default);
        Set(binding.Preference);
        error.Text=binding.Error??"";
        save.Click+=(_,_)=>{
            if(binding.Save(Read()) is string failure) {error.Text=failure;return;}
            UpdateShortcut();
            dialog.Close();
        };
        dialog.ShowDialog();
    }
    void HideLibrary(object sender,RoutedEventArgs e)=>Hide();
}
