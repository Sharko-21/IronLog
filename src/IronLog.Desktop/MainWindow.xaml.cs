using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IronLog.Core;
using Microsoft.Win32;
using static IronLog.Desktop.Ui;

namespace IronLog.Desktop;

public partial class MainWindow : Window
{
    Store store;
    readonly string? initialFile;
    string page="Обзор";
    bool busy;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly Dictionary<string,Button> links=[];
    internal MainWindow(Store store,string? initialFile)
    {
        this.store=store;this.initialFile=initialFile;watched=store.Setting("workspace");InitializeComponent();
        (string Name,string Glyph)[] sections=[("Обзор","\uE80F"),("Дневник","\uE8FD"),("Планы","\uE787"),("Тренировка","\uE916"),
            ("Упражнения","\uE8F1"),("Аналитика","\uE9D9"),("Измерения","\uE9D2"),("AI Workspace","\uE838"),("Хранилище","\uE8B7")];
        foreach(var (name,glyph) in sections)
        {
            if(name is "Упражнения" or "AI Workspace")
            {
                var divider=new Border{Height=1,Margin=new(6,10,6,9)};
                divider.SetResourceReference(Border.BackgroundProperty,"Edge");Nav.Children.Add(divider);
            }
            var icon=Text(glyph,16);icon.FontFamily=new("Segoe MDL2 Assets");icon.Width=30;
            var content=new StackPanel{Orientation=Orientation.Horizontal,Width=145};content.Children.Add(icon);content.Children.Add(Text(name,14));
            var btn=Button(name,()=>Run(()=>ShowPage(name)));btn.Content=content;btn.Padding=new(8,7,8,7);btn.BorderThickness=new(0);btn.Margin=new(0,0,0,3);
            Nav.Children.Add(btn);links.Add(name,btn);
        }
        PageHeader.SizeChanged+=(_,_)=>Actions.MaxWidth=Math.Max(200,PageHeader.ActualWidth*.64);
        SizeChanged+=(_,_)=>FitNavigation(ActualWidth);
        ThemeCaption();
        Loaded+=async (_,_)=>await Execute(async()=>
        {
            StartGitHubBackup();
            await ShowPage(store.Active()==null?"Обзор":"Тренировка");
            if(initialFile!=null)await ImportFile(initialFile);
            if(store.Setting("auto_backup","1")=="1")await Task.Run(store.DailyBackup);
        });
        timer.Tick+=(_,_)=>Tick();timer.Start();Closed+=(_,_)=>{timer.Stop();notifier?.Dispose();StopGitHubBackup();};
        PreviewKeyDown+=(_,e)=>
        {
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.I){Run(()=>ImportFile());e.Handled=true;}
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.N){Run(()=>EditPlan(null));e.Handled=true;}
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.Enter && page=="Тренировка" && logAction!=null){if(!e.IsRepeat)Run(logAction);e.Handled=true;}
            if(e.Key==Key.F5){Run(()=>ShowPage(page));e.Handled=true;}
        };
    }
    void FitNavigation(double width)
    {
        bool compact=width<1040;
        RailColumn.Width=new GridLength(compact?74:192);
        BrandLabel.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        foreach(var (name,button) in links)
        {
            var content=(StackPanel)button.Content;
            content.Width=compact?22:142;
            content.Children[1].Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            button.ToolTip=name;
            System.Windows.Automation.AutomationProperties.SetName(button,name);
        }
        ThemeCaption();
    }
    void ThemeCaption()
    {
        bool light=((SolidColorBrush)Brush("Page")).Color.R>128;
        string text=light?"Тёмная тема":"Светлая тема";
        bool compact=RailColumn.Width.Value<100;
        ThemeButton.Content=compact?(light?"◐":"☼"):text;
        ThemeButton.ToolTip=text;
        System.Windows.Automation.AutomationProperties.SetName(ThemeButton,text);
    }
    void ToggleTheme(object sender,RoutedEventArgs e)=>Run(async()=>
    {bool light=store.Setting("theme")!="light";store.SetSetting("theme",light?"light":"dark");App.Colors(light);ThemeCaption();await ShowPage(page);});
    void Run(Func<Task> action)=>_ = Execute(action);
    async Task Execute(Func<Task> action)
    {
        if(busy)return;busy=true;Progress.Visibility=Visibility.Visible;Mouse.OverrideCursor=Cursors.AppStarting;
        try{await action();}
        catch(Exception ex){Status.Text=ex.Message;MessageBox.Show(this,ex.Message,"IronLog",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{busy=false;Progress.Visibility=Visibility.Hidden;Mouse.OverrideCursor=null;}
    }
    Button Act(string label,Func<Task> action,bool primary=false)=>Button(label,()=>Run(action),primary);
    void ActionButton(string label,Func<Task> action,bool primary=false)=>Actions.Children.Add(Act(label,action,primary));
    static Task Done(Action a){a();return Task.CompletedTask;}
    async Task ShowPage(string next)
    {
        page=next;Actions.Children.Clear();Heading.Text=next;Status.Text="Локальная база SQLite";logAction=null;clockLabel=null;
        foreach(var (name,button) in links)
        {
            bool selected=name==next;
            button.SetResourceReference(BackgroundProperty,selected?"Sel":"Rail");
            foreach(TextBlock text in ((StackPanel)button.Content).Children)
                text.SetResourceReference(TextBlock.ForegroundProperty,selected?"Accent":"Muted");
        }
        switch(next)
        {
            case "Обзор":await Overview();break;
            case "Дневник":await History();break;
            case "Упражнения":await Library();break;
            case "Планы":await PlanPage();break;
            case "Тренировка":await ActivePage();break;
            case "AI Workspace":await WorkspacePage();break;
            case "Аналитика":await AnalyticsPage();break;
            case "Измерения":await MeasuresPage();break;
            case "Хранилище":StoragePage();break;
        }
    }
    string? Open(string filter)
    {
        var dlg=new OpenFileDialog{Filter=filter,CheckFileExists=true};return dlg.ShowDialog(this)==true?dlg.FileName:null;
    }
    string? Save(string name,string filter)
    {
        var dlg=new SaveFileDialog{FileName=name,Filter=filter,AddExtension=true,OverwritePrompt=true};return dlg.ShowDialog(this)==true?dlg.FileName:null;
    }
    string? Folder(string title)
    {var dlg=new OpenFolderDialog{Title=title,Multiselect=false};return dlg.ShowDialog(this)==true?dlg.FolderName:null;}
    bool Confirm(string message)=>MessageBox.Show(this,message,"IronLog",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    IEnumerable<Option> ExerciseChoices()=>store.Exercises().Select(r=>new Option(r.Str("id"),r.Str("name")));
    static TextBlock Sub(string value){var t=Text(value,17,"Ink",true);t.Margin=new(0,2,0,9);return t;}
    internal async void RunVisualCheck(string target,bool suite=false,bool compact=false)
    {
        try
        {
            timer.Stop();Width=compact?860:1200;Height=compact?620:780;
            int cw=(int)Width-16,ch=(int)Height-45;FitNavigation(Width);
            if(suite)Directory.CreateDirectory(target);
            var pages=suite?links.Keys.ToArray():new[]{store.Active()==null?"Обзор":"Тренировка"};
            for(int theme=0;theme<(suite?2:1);theme++)
            {
                if(suite){App.Colors(theme==1);ThemeCaption();}
                foreach(string section in pages)
                {
                    await ShowPage(section);
                    await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.DataBind);
                    Measure(new Size(Width,Height));Arrange(new Rect(0,0,Width,Height));UpdateLayout();
                    var visual=(FrameworkElement)Content;visual.Measure(new Size(cw,ch));visual.Arrange(new Rect(0,0,cw,ch));visual.UpdateLayout();
                    var bmp=new RenderTargetBitmap(cw,ch,96,96,PixelFormats.Pbgra32);bmp.Render(visual);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                    string path=suite?Path.Combine(target,section+(theme==0?"-dark":"-light")+".png"):target;
                    using var file=File.Create(path);encoder.Save(file);
                }
            }
            Application.Current.Shutdown();
        }
        catch(Exception ex){File.WriteAllText(target+".error",ex.ToString());Application.Current.Shutdown(1);}
    }
}
