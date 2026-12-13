using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using IronLog.Core;

namespace IronLog.Desktop;

public partial class App : Application
{
    internal static readonly string DefaultRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IronLog");
    static readonly string Config=Path.Combine(DefaultRoot,"data-location.txt");
    static string LocalProfile
    {
        get
        {
            string? exe=Environment.ProcessPath;
            string dir=exe!=null&&Path.GetFileNameWithoutExtension(exe).Equals("IronLog",StringComparison.OrdinalIgnoreCase)
                ?Path.GetDirectoryName(exe)!:AppContext.BaseDirectory;
            return Path.Combine(dir,"ironlog.profile");
        }
    }
    static string SavedRoot()=>File.Exists(LocalProfile)?Path.GetFullPath(File.ReadAllText(LocalProfile).Trim(),Path.GetDirectoryName(LocalProfile)!):
        File.Exists(Config)?File.ReadAllText(Config).Trim():Path.Combine(DefaultRoot,"data");
    internal static void Remember(string root)
    {
        string pointer=File.Exists(LocalProfile)?LocalProfile:Config;
        Store.AtomicFile(pointer,p=>File.WriteAllText(p,root));
    }
    internal static void Colors(bool light)
    {
#pragma warning disable WPF0001 // Opt in to the native Fluent theme switch on the pinned WPF runtime.
        Current.ThemeMode=light?ThemeMode.Light:ThemeMode.Dark;
#pragma warning restore WPF0001
        string[] names=["Page","Rail","Panel","Panel2","Ink","Muted","Edge","Accent","AccentInk","Sel"];
        string[] hex=light?["#F3F4EF","#FAFBF7","#FFFFFF","#EFF1EA","#22251E","#586051","#D9DDD1","#416014","#FFFFFF","#E4EFCE"]
            :["#141615","#101211","#1D201E","#292D29","#F1F3EC","#AAB3A8","#363B35","#C0DE82","#17220E","#343F29"];
        for(int i=0;i<names.Length;i++){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex[i]));b.Freeze();Current.Resources[names[i]]=b;}
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
        CultureInfo.DefaultThreadCurrentUICulture=CultureInfo.GetCultureInfo("ru-RU");
        string? Arg(string key){int pos=Array.IndexOf(e.Args,key);return pos>=0&&pos+1<e.Args.Length?e.Args[pos+1]:null;}
        try
        {
            var root=Arg("--data-dir")??SavedRoot();
            var store=new Store(root);
            Colors(store.Setting("theme")=="light");
            var window=new MainWindow(store,Arg("--preview"));MainWindow=window;
            if(Arg("--visual-check") is string target){window.RunVisualCheck(target);return;}
            if(Arg("--visual-suite") is string folder){window.RunVisualCheck(folder,true,e.Args.Contains("--compact"));return;}
            window.Show();
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"IronLog",MessageBoxButton.OK,MessageBoxImage.Error);Shutdown(1);}
    }
}
