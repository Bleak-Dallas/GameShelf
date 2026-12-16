using System.IO;
using System.Windows;

namespace GameShelf;
public partial class App : Application
{
    readonly bool resourcesOnly;
    public App() {}
    public App(bool resourcesOnly) => this.resourcesOnly=resourcesOnly;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(resourcesOnly) return;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GameShelf");
            var window = new MainWindow(new Library(folder));
            window.Show();
            if(e.Args.Length==1) window.Import(e.Args[0]);
        }
        catch(Exception ex)
        {
            MessageBox.Show(ex.Message,"GameShelf could not start");
            Shutdown(1);
        }
    }
}
