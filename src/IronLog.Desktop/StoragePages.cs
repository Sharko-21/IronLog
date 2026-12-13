using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    readonly Dictionary<string,(long Length,DateTime Changed)> observed=new(StringComparer.OrdinalIgnoreCase);
    List<string> ready=[];ListBox? inbox;Action? refreshInbox;string watched="";
    void ScanIncoming()
    {
        if(watched.Length==0)return;
        try
        {
            var dir=new DirectoryInfo(Path.Combine(watched,"incoming"));if(!dir.Exists)return;
            var files=dir.EnumerateFiles("*.json").Take(250).ToList();var stable=new List<string>();
            foreach(var file in files)
            {
                var stamp=(file.Length,file.LastWriteTimeUtc);
                if(file.Length>0&&observed.TryGetValue(file.FullName,out var past)&&past==stamp)stable.Add(file.FullName);
                observed[file.FullName]=stamp;
            }
            foreach(var path in observed.Keys.Except(files.Select(f=>f.FullName),StringComparer.OrdinalIgnoreCase).ToArray())observed.Remove(path);
            stable.Sort(StringComparer.OrdinalIgnoreCase);
            if(!stable.SequenceEqual(ready))
            {
                ready=stable;if(page=="AI Workspace"&&inbox!=null){inbox.ItemsSource=ready.Select(p=>new Option(p,Path.GetFileName(p))).ToList();inbox.SelectedIndex=0;refreshInbox?.Invoke();}
                if(ready.Count>0)Status.Text=$"AI Workspace · файлов к проверке — {ready.Count}";
            }
        }
        catch(IOException){ }catch(UnauthorizedAccessException){ }
    }
    ExportOptions ExportSettings()
    {
        string range=store.Setting("range","all"),from=store.Setting("export_from"),to=store.Setting("export_to");
        string? a=null,b=null;
        if(int.TryParse(range,out int days)){a=DateTime.Today.AddDays(1-days).ToString("yyyy-MM-dd");b=Format.Today;}
        else if(range=="custom"){a=from.Length==0?null:from;b=to.Length==0?null:to;}
        return new(a,b,store.Setting("share_profile")=="1",store.Setting("share_metrics")=="1",store.Setting("share_notes")=="1");
    }
    async Task ExportNow()
    {
        string root=store.Setting("workspace");
        if(root.Length==0){string? selected=Folder("Выберите пустую папку для AI Workspace");if(selected==null)return;root=selected;}
        var options=ExportSettings();var snapshot=await Task.Run(()=>store.ExportWorkspace(root,options));
        store.SetSetting("workspace",root);watched=root;ScanIncoming();Status.Text="Снимок "+snapshot[..8]+" сохранён в "+root;
    }
    async Task WorkspacePage()
    {
        string root=store.Setting("workspace");watched=root;
        var left=Stack(SectionTitle("Настройки экспорта",root.Length>0?root:"Выберите папку для обмена файлами с ИИ."));
        var ranges=new[]{new Option("all","Вся история"),new Option("30","Последние 30 дней"),new Option("90","Последние 90 дней"),new Option("180","Последние 180 дней"),new Option("custom","Свой период")};
        var range=Options(ranges,store.Setting("range","all"));Field(left,"Период",range);
        var from=Box(store.Setting("export_from"));var to=Box(store.Setting("export_to"));var dates=Split(Stack(Text("С (ГГГГ-ММ-ДД)",12,"Muted"),from),Stack(Text("По (ГГГГ-ММ-ДД)",12,"Muted"),to));left.Children.Add(dates);
        void VisibleDates()=>dates.Visibility=Pick(range)=="custom"?Visibility.Visible:Visibility.Collapsed;
        VisibleDates();range.SelectionChanged+=(_,_)=>VisibleDates();
        CheckBox Flag(string text,string key)
        {var box=new CheckBox{Content=Text(text,14),IsChecked=store.Setting(key)=="1",Margin=new(0,7,0,2)};left.Children.Add(box);return box;}
        var profile=Flag("Включать профиль и цели","share_profile");var metrics=Flag("Включать измерения тела и восстановления","share_metrics");
        var notes=Flag("Включать личные комментарии и исходный текст","share_notes");var auto=Flag("Обновлять контекст после тренировки","auto_workspace");
        var personal=Stack();var goals=Box(store.Setting("goals"),true);goals.Height=61;Field(personal,"Цели и предпочтения",goals);
        var eq=Box(store.Setting("equipment"),true);eq.Height=61;Field(personal,"Доступное оборудование",eq);
        left.Children.Add(new Expander{Header="Цели и оборудование",Content=personal,Margin=new(0,12,0,12)});
        void Persist()
        {
            if(Pick(range)=="custom")
            {
                if(from.Text.Length>0)Format.IsoDay(from.Text);if(to.Text.Length>0)Format.IsoDay(to.Text);
                if(from.Text.Length>0&&to.Text.Length>0&&string.CompareOrdinal(from.Text,to.Text)>0)throw new InvalidDataException("Проверьте границы периода.");
            }
            store.SetSettings(new(){["range"]=Pick(range),["export_from"]=from.Text,["export_to"]=to.Text,
                ["share_profile"]=profile.IsChecked==true?"1":"0",["share_metrics"]=metrics.IsChecked==true?"1":"0",
                ["share_notes"]=notes.IsChecked==true?"1":"0",["auto_workspace"]=auto.IsChecked==true?"1":"0",
                ["goals"]=goals.Text,["equipment"]=eq.Text});
        }
        // Exports from this view apply the currently visible choices.
        ActionButton("Экспортировать контекст",async()=>
        {Persist();await ExportNow();if(root.Length==0&&watched.Length>0)await ShowPage("AI Workspace");},true);
        ActionButton("Выбрать папку",async()=>
        {
            var sel=Folder("Пустая папка или рабочая папка IronLog");if(sel==null)return;
            await Task.Run(()=>Store.PrepareWorkspace(sel));Persist();store.SetSetting("workspace",sel);
            watched=sel;observed.Clear();ready.Clear();await ShowPage("AI Workspace");
        });
        left.Children.Add(Act("Сохранить настройки",()=>Done(()=>{Persist();Status.Text="Настройки экспорта сохранены.";})));
        refreshInbox=null;inbox=new ListBox{ItemsSource=ready.Select(p=>new Option(p,Path.GetFileName(p))).ToList(),DisplayMemberPath="Name",MinHeight=80};inbox.SelectedIndex=0;ScanIncoming();
        var right=Stack(SectionTitle("Входящие планы"));
        var bar=Bar(Act("Проверить",async()=>{if(inbox.SelectedItem is Option o)await PlanFromFile(o.Id);}),
            Act("Отклонить",()=>Done(()=>{if(inbox.SelectedItem is Option o && Confirm("Переместить выбранный файл в rejected?"))
                {var raw=Store.ReadPlanFile(o.Id);Store.MoveIncoming(root,o.Id,raw,false);ScanIncoming();}})));
        bar.Margin=new(0,10,0,0);right.Children.Add(bar);
        var empty=EmptyPanel("Новых планов пока нет",root.Length==0?"После выбора рабочей папки здесь появятся входящие планы.":"Поместите JSON-файл плана в папку incoming.");
        empty.BorderThickness=new(0);var content=new Grid();content.Children.Add(inbox);content.Children.Add(empty);
        void Refresh()
        {
            empty.Visibility=ready.Count==0?Visibility.Visible:Visibility.Collapsed;
            inbox.Visibility=ready.Count==0?Visibility.Collapsed:Visibility.Visible;bar.Visibility=inbox.Visibility;
        }
        refreshInbox=Refresh;Refresh();
        var rightPanel=Card(Below(right,content));Body.Content=Split(Scroll(Card(left)),rightPanel,1.08,1);
        Status.Text="Фотографии и файлы исходных книг остаются в личной базе.";await Task.CompletedTask;
    }
    void StoragePage()
    {
        ActionButton("Резервная копия",async()=>{var path=Save("IronLog-"+Format.Today+".ironlog.zip","Архив IronLog|*.ironlog.zip");if(path!=null){await Task.Run(()=>store.Backup(path));Status.Text="Резервная копия сохранена. "+path;}},true);
        ActionButton("Восстановить",async()=>
        {
            var archive=Open("Архив IronLog|*.ironlog.zip");if(archive==null)return;
            var root=Folder("Выберите пустую папку для восстановленного дневника");if(root==null)return;
            var restored=await Task.Run(()=>Store.Restore(archive,root));await SwitchStore(restored);Status.Text="Дневник восстановлен в "+root;
        });
        var main=Stack(SectionTitle("Личный дневник",store.Root));
        main.Children.Add(Bar(Act("Открыть другую базу",async()=>{var root=Folder("Папка данных IronLog");if(root==null)return;var next=await Task.Run(()=>new Store(root));await SwitchStore(next);})));
        var auto=new CheckBox{Content="Ежедневная локальная резервная копия",IsChecked=store.Setting("auto_backup","1")=="1",Margin=new(0,11,0,5)};
        auto.Click+=(_,_)=>store.SetSetting("auto_backup",auto.IsChecked==true?"1":"0");var settings=Stack(SectionTitle("Настройки"));settings.Children.Add(auto);
        var notify=new CheckBox{Content="Уведомления Windows об окончании отдыха",IsChecked=store.Setting("notify","1")=="1",Margin=new(0,5,0,10)};
        notify.Click+=(_,_)=>store.SetSetting("notify",notify.IsChecked==true?"1":"0");settings.Children.Add(notify);
        var export=Stack(SectionTitle("Экспорт данных"));
        foreach(var (label,name,filter,action) in new (string,string,string,Action<string>)[]{
            ("Сохранить SQLite","ironlog.sqlite","SQLite|*.sqlite",store.SaveDatabase),("Сохранить JSON","ironlog.json","JSON|*.json",store.ExportJson),
            ("Сохранить CSV","подходы.csv","CSV|*.csv",store.ExportCsv)})
        {
            var button=Act(label,async()=>{var dest=Save(name,filter);if(dest!=null){await Task.Run(()=>action(dest));Status.Text="Экспорт сохранён. "+dest;}});
            string description=name.EndsWith(".csv")?"Упражнения и подходы для таблицы":name.EndsWith(".json")?"Записи, исходные данные и медиа":"Копия базы вместе с медиа";
            var row=new DockPanel();var arrow=Text("↓",18,"Accent",true);arrow.Margin=new(10,0,0,0);DockPanel.SetDock(arrow,Dock.Right);row.Children.Add(arrow);
            row.Children.Add(Stack(Text(label,15,"Ink",true),Text(description,13,"Muted")));
            button.Content=row;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Padding=new(12,10,12,10);button.Margin=new(0,0,0,7);
            System.Windows.Automation.AutomationProperties.SetName(button,label);export.Children.Add(button);
        }
        var config=Card(settings);config.Margin=new(0,12,0,0);
        var formats=Card(export);formats.VerticalAlignment=VerticalAlignment.Top;
        var storage = Stack(Card(main),config);
        AddGitHubSettings(storage);
        Body.Content=Scroll(Split(storage,formats));
    }
    async Task SwitchStore(Store next)
    {
        StopGitHubBackup();
        store=next;App.Remember(next.Root);watched=next.Setting("workspace");observed.Clear();ready.Clear();activeItem=null;selectedWorkout=null;restEnd=null;pausedAt=null;started=null;setDrafts.Clear();
        StartGitHubBackup();
        historyQuery="";hiddenHistory=false;calendarMonth=null;setDrafts.Clear();
        App.Colors(store.Setting("theme")=="light");ThemeCaption();await ShowPage(store.Active()==null?"Обзор":"Тренировка");
    }
}
