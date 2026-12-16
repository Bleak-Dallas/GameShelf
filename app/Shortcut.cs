using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Interop;

namespace GameShelf;

public record Shortcut(ModifierKeys Modifiers,Key Key,bool Enabled=true)
{
    public static readonly Shortcut Default=new(ModifierKeys.Control|ModifierKeys.Alt,Key.G);
    public static readonly Key[] Keys=Enum.GetValues<Key>().Where(k=> k is >=Key.A and <=Key.Z
        or >=Key.D0 and <=Key.D9 or >=Key.F1 and <=Key.F11 or Key.Space).ToArray();
    public static string Name(Key key)=>key is >=Key.D0 and <=Key.D9 ? (key-Key.D0).ToString():key.ToString();
    public bool Valid=>Keys.Contains(Key) && (Modifiers & ~(ModifierKeys.Control|ModifierKeys.Shift|ModifierKeys.Alt))==0
        && (Modifiers & (ModifierKeys.Control|ModifierKeys.Alt))!=0;
    public override string ToString()
    {
        if(!Enabled) return "Disabled";
        return (Modifiers.HasFlag(ModifierKeys.Control)?"Ctrl + ":"")+(Modifiers.HasFlag(ModifierKeys.Alt)?"Alt + ":"")
            +(Modifiers.HasFlag(ModifierKeys.Shift)?"Shift + ":"")+Name(Key);
    }
}

public sealed class Hotkey : IDisposable
{
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint hwnd,int id);
    readonly HwndSource source;
    readonly string file;
    readonly Action invoke;
    int active;
    public Shortcut Preference {get;private set;}=Shortcut.Default;
    public string? Error {get;private set;}
    public bool Registered=>active!=0;
    public Hotkey(HwndSource window,string folder,Action show)
    {
        source=window;
        invoke=show;
        file=Path.Combine(folder,"shortcut.json");
        source.AddHook(Dispatch);
        try
        {
            if(File.Exists(file)) Preference=JsonSerializer.Deserialize<Shortcut>(File.ReadAllText(file))
                ?? throw new InvalidDataException();
            if(!Preference.Valid) throw new InvalidDataException();
            Error=Apply(Preference,false);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Preference=Shortcut.Default;
            Error="The saved shortcut could not be read. Choose a shortcut and save again.";
        }
    }
    nint Dispatch(nint hwnd,int message,nint id,nint data,ref bool handled)
    {
        if(message==0x0312 && active!=0 && id==active)
        {
            handled=true;
            invoke();
        }
        return 0;
    }
    public string? Save(Shortcut next)=>Apply(next,true);
    string? Apply(Shortcut next,bool persist)
    {
        if(!next.Valid) return "Choose Ctrl or Alt and a key. Shift is optional.";
        // Reserve the replacement first. A conflict or write failure must leave the old binding active.
        bool newBinding=next.Enabled && (!Registered || next!=Preference);
        int candidate=active==1?2:1;
        if(newBinding && !RegisterHotKey(source.Handle,candidate,0x4000u|(uint)next.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(next.Key)))
            return $"{next} is unavailable or already in use. Choose another combination.";
        if(persist)
        {
            try
            {
                File.WriteAllText(file+".tmp",JsonSerializer.Serialize(next));
                File.Move(file+".tmp",file,true);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                if(newBinding) UnregisterHotKey(source.Handle,candidate);
                return "Unable to save the shortcut. Check access to the GameShelf data folder.";
            }
        }
        if(Registered && (newBinding || !next.Enabled)) UnregisterHotKey(source.Handle,active);
        active=next.Enabled?(newBinding?candidate:active):0;
        Preference=next;
        Error=null;
        return null;
    }
    public void Dispose()
    {
        if(Registered) UnregisterHotKey(source.Handle,active);
        active=0;
        source.RemoveHook(Dispatch);
    }
}
