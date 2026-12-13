using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    static readonly Option[] BasisOptions=[new("unknown","Не уточнено"),new("per_implement","Вес одного из снарядов"),new("single_implement","Один снаряд"),
        new("external_total","Суммарный внешний вес"),new("bodyweight","Собственный вес")];
    static readonly Option[] RepOptions=[new("unknown","Не уточнено"),new("together","Одновременно"),new("per_side","На каждую сторону"),new("total","Всего на обе стороны")];
    string? selectedExercise;
    async Task Library()
    {
        ActionButton("Новое упражнение",()=>ExerciseForm(null),true);
        var all=await Task.Run(()=>store.Exercises(true));var find=Box();var archived=new CheckBox{Content="Показывать архивные",Margin=new(0,4,0,9)};
        foreach(var e in all)e["category"]=string.Join(" · ",new[]{e.Str("muscle"),e.Str("equipment")}.Where(t=>t.Length>0));
        var top=Stack();Field(top,"Поиск по каталогу",find);find.ToolTip="Название, мышцы или оборудование";
        var muscle=Combo(new[]{"Все группы мышц"}.Concat(all.Select(e=>e.Str("muscle")).Where(m=>m.Length>0).Distinct().Order()).ToList());
        muscle.Margin=new(0,0,0,6);top.Children.Add(muscle);top.Children.Add(archived);
        var list=RecordList(all,"CatalogRow");
        var view=CollectionViewSource.GetDefaultView(all);
        void Filter(){view.Filter=o=>o is Row r&&(archived.IsChecked==true||r.Int("archived")==0)&&
            (muscle.SelectedIndex==0||r.Str("muscle")==muscle.SelectedItem?.ToString())&&
            (r.Str("name")+" "+r.Str("en")+" "+r.Str("muscle")+" "+r.Str("equipment")).Contains(find.Text,StringComparison.CurrentCultureIgnoreCase);
            if(list.SelectedIndex<0&&list.Items.Count>0)list.SelectedIndex=0;}
        muscle.SelectionChanged+=(_,_)=>Filter();find.TextChanged+=(_,_)=>Filter();archived.Checked+=(_,_)=>Filter();archived.Unchecked+=(_,_)=>Filter();
        var right=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        void Select()
        {
            if(list.SelectedItem is not Row e){right.Content=EmptyPanel("Упражнение не выбрано","Выберите строку в каталоге или измените фильтр.");return;}
            selectedExercise=e.Str("id");var p=Stack(SectionTitle(e.Str("name"),e.Str("en")));
            var media=store.Media(selectedExercise);
            var frames=media.Where(m=>m.Str("id").StartsWith("ever_")).OrderBy(m=>m.Str("id")).ToList();
            var preview=frames.FirstOrDefault()??media.FirstOrDefault(m=>m.Str("extension")!=".mp4");
            if(preview!=null)
            {
                var image=new Image{Height=158,Stretch=Stretch.Uniform};
                var surface=new Border{Child=image,Background=frames.Count>0?Brushes.White:Brush("Panel2"),CornerRadius=new(7),Padding=new(6),Margin=new(0,0,0,6)};
                p.Children.Add(surface);_ = LoadThumbnail(preview,image,surface);
            }
            var mediaBar=Bar();
            if(frames.Count>0)mediaBar.Children.Add(Act("Показать движение",()=>ShowMotion(e.Str("name"),frames)));
            foreach(var m in media.Where(m=>!m.Str("id").StartsWith("ever_")))
            {
                var open=Act(m.Str("extension")==".mp4"?"Открыть видео":"Открыть фото",()=>ShowMedia(m));open.ToolTip=m.Str("name");
                if(media.Count>1)open.Content=m.Str("name");mediaBar.Children.Add(open);
            }
            p.Children.Add(mediaBar);

            AddTechnique(p,e);
            var properties=Stack();
            DetailBlock(properties,"Оборудование",e.Str("equipment"));
            DetailBlock(properties,"Мышцы",string.Join(" · ",new[]{e.Str("muscle"),e.Str("secondary")}.Where(s=>s.Length>0)));
            DetailBlock(properties,"Учёт нагрузки",BasisOptions.First(x=>x.Id==e.Str("basis")).Name+"  ·  "+RepOptions.First(x=>x.Id==e.Str("rep_basis")).Name);
            DetailBlock(properties,"Альтернативы",string.Join(", ",e.Str("alternatives").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .Select(id=>all.FirstOrDefault(x=>x.Str("id")==id)?.Str("name")??id)));
            DetailBlock(properties,"ID для плана",e.Str("id"));
            p.Children.Add(new Expander{Header="Характеристики упражнения",Content=properties,Margin=new(0,12,0,0)});
            var actions=Bar(Act("Изменить",()=>ExerciseForm(e)),Act(e.Int("archived")==0?"Архивировать":"Вернуть",async()=>
            {store.ArchiveExercise(e.Str("id"),e.Int("archived")==0);await ShowPage("Упражнения");}),
                Act("Добавить медиа",async()=>{if(AddMedia(e.Str("id"),null))await ShowPage("Упражнения");}));
            actions.Margin=new(0,14,0,0);p.Children.Add(actions);

            right.Content=Scroll(Card(p));
        }
        var remembered=selectedExercise;
        list.SelectionChanged+=(_,_)=>Select();Filter();Body.Content=Split(Card(Below(top,list),12),right,.88,1.35);
        list.SelectedItem=all.FirstOrDefault(x=>x.Str("id")==remembered&&x.Int("archived")==0)??all.FirstOrDefault(x=>x.Int("archived")==0);
        if(list.SelectedItem==null)Select();
        Status.Text=$"Упражнений в каталоге — {all.Count}. Архивные упражнения сохраняются в истории.";
    }
    async Task LoadThumbnail(Row file,Image image,Border surface)
    {
        var currentStore=store;
        try
        {
            image.Source=await Task.Run(()=>
            {
                using var stream=new MemoryStream(currentStore.MediaBytes(file.Str("id")));
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth=480;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();return bitmap;
            });
        }
        catch(Exception ex) when(ex is IOException or NotSupportedException or FormatException or ArgumentException or System.Runtime.InteropServices.COMException){surface.Visibility=Visibility.Collapsed;}
    }
    static void DetailBlock(Panel panel,string title,string text)
    {
        if(string.IsNullOrWhiteSpace(text))return;
        var label=Text(title,12,"Muted",true);label.Margin=new(0,10,0,3);
        panel.Children.Add(label);panel.Children.Add(Text(text));
    }
    static void AddTechnique(Panel panel,Row exercise)
    {
        DetailBlock(panel,"Техника",exercise.Str("technique"));
        DetailBlock(panel,"Частая ошибка",exercise.Str("mistakes"));
    }
    async Task<StackPanel> WorkoutExerciseGuide(Row item,Target? target)
    {
        string id=item.Str("exercise_id");
        var panel=Stack(Sub(item.Str("label")));
        var exercise=store.Exercises(true).FirstOrDefault(e=>e.Str("id")==id);
        if(exercise!=null)AddTechnique(panel,exercise);
        if(!string.IsNullOrWhiteSpace(target?.Notes))DetailBlock(panel,"Подсказка из плана",target.Notes);
        else if(string.IsNullOrWhiteSpace(exercise?.Str("technique")))panel.Children.Add(Text("Описание техники пока не заполнено.",14,"Muted"));
        var media=id.Length==0?new List<Row>():store.Media(id);
        var frames=media.Where(m=>m.Str("id").StartsWith("ever_")).OrderBy(m=>m.Str("id")).ToList();
        if(frames.Count>0)panel.Children.Add(await MotionPanel(frames,false));
        var files=media.Where(m=>!m.Str("id").StartsWith("ever_")).ToList();
        foreach(var file in files)
        {
            string kind=file.Str("extension")==".mp4"?"Видео":"Фото";
            panel.Children.Add(Act(kind+" · "+file.Str("name"),()=>ShowMedia(file)));
        }
        if(media.Count==0)panel.Children.Add(Text("Фото и видео пока не добавлены.",13,"Muted"));
        if(exercise!=null)
        {
            DetailBlock(panel,"Оборудование",exercise.Str("equipment"));
            DetailBlock(panel,"Мышцы",string.Join(" · ",new[]{exercise.Str("muscle"),exercise.Str("secondary")}.Where(t=>t.Length>0)));
        }
        return panel;
    }
    async Task ExerciseForm(Row? e)
    {
        var f=new Form(this,e==null?"Новое упражнение":"Изменить упражнение",505,670);string V(string key)=>e?.Str(key)??"";
        var name=f.Input("Название",V("name"));var en=f.Input("Английское название",V("en"));
        var alias=f.Input("Алиасы через |",e==null?"":store.Aliases(e.Str("id")));var muscle=f.Input("Основная мышечная группа",V("muscle"));
        var second=f.Input("Вспомогательные группы через запятую",V("secondary"));var eq=f.Input("Оборудование",V("equipment"));var basis=f.Choose("Вес",BasisOptions,e?.Str("basis")??"unknown");
        var impl=f.Input("Количество одновременно используемых снарядов",V("implements"));var rep=f.Choose("Учёт повторов",RepOptions,e?.Str("rep_basis")??"unknown");
        var technique=f.Input("Техника",V("technique"),true);var errors=f.Input("Частые ошибки",V("mistakes"),true);var alternatives=f.Input("ID альтернатив через запятую",V("alternatives"));
        string id=e?.Str("id")??"custom_"+Format.Id();
        if(f.Ask(()=>store.SaveExercise(new(id,name.Text,en.Text,muscle.Text,second.Text,eq.Text,Pick(basis),Integer(impl),Pick(rep),technique.Text,errors.Text,alternatives.Text,alias.Text))))
        {selectedExercise=id;await ShowPage("Упражнения");}
    }
    bool AddMedia(string? exercise,string? day)
    {
        string? path=Open("Локальные материалы|*.jpg;*.jpeg;*.png;*.gif;*.mp4");if(path==null)return false;
        var f=new Form(this,"Локальный материал",460,355);var date=day==null?null:f.Input("Дата (ГГГГ-ММ-ДД)",day);
        var credit=f.Input("Автор, источник и лицензия",day==null?"":"Собственное фото");
        return f.Ask(()=>store.AddMedia(exercise,date?.Text,path,credit.Text),"Добавить");
    }
    async Task ShowMedia(Row m)
    {
        var bytes=await Task.Run(()=>store.MediaBytes(m.Str("id")));var f=new Form(this,m.Str("name"),730,590);
        f.Fields.Children.Add(Text(m.Str("attribution"),12,"Muted"));string ext=m.Str("extension");
        if(ext==".mp4")
        {
            string path=Path.Combine(Path.GetTempPath(),"ironlog-"+Format.Id()+".mp4");
            await File.WriteAllBytesAsync(path,bytes);
            var media=new MediaElement{Source=new Uri(path),LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,Height=335,Stretch=Stretch.Uniform};
            f.Fields.Children.Add(media);f.Fields.Children.Add(Bar(Button("Воспроизвести",media.Play),Button("Пауза",media.Pause)));
            f.Closed+=(_,_)=>{media.Close();try{File.Delete(path);}catch(IOException){}};
        }
        else
        {
            using var memory=new MemoryStream(bytes);var decoder=BitmapDecoder.Create(memory,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            var image=new Image{Source=decoder.Frames[0],Height=350,Stretch=Stretch.Uniform};f.Fields.Children.Add(image);
            if(decoder.Frames.Count>1)
            {int i=0;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};timer.Tick+=(_,_)=>{i=(i+1)%decoder.Frames.Count;image.Source=decoder.Frames[i];};timer.Start();f.Closed+=(_,_)=>timer.Stop();}
        }
        f.Ask(null,"Закрыть");
    }
    async Task ShowMotion(string name,List<Row> media)
    {
        var f=new Form(this,name,630,590);
        f.Fields.Children.Add(await MotionPanel(media,true));f.Ask(null,"Закрыть");
    }
    async Task<StackPanel> MotionPanel(List<Row> media,bool autoPlay)
    {
        var frames=await Task.Run(()=>media.Select(m=>
        {
            using var stream=new MemoryStream(store.MediaBytes(m.Str("id")));
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            frame.Freeze();return frame;
        }).ToArray());
        var panel=Stack();panel.Margin=new(0,12,0,7);
        var image=new Image{Source=frames[0],Height=autoPlay?310:205,Stretch=Stretch.Uniform};
        panel.Children.Add(new Border{Background=Brushes.White,Child=image,Padding=new(8),CornerRadius=new(4)});
        if(frames.Length>1)
        {
            var counter=Text("",13,"Muted");counter.Margin=new(0,5,0,5);panel.Children.Add(counter);int current=0;
            void Set(int i){current=(i+frames.Length)%frames.Length;image.Source=frames[current];counter.Text=$"Положение {current+1} из {frames.Length}";}
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};timer.Tick+=(_,_)=>Set(current+1);
            panel.Children.Add(Bar(Button("Сначала",()=>{timer.Stop();Set(0);}),Button("Следующее",()=>{timer.Stop();Set(current+1);}),Button("Воспроизвести",timer.Start),Button("Пауза",timer.Stop)));
            Set(0);if(autoPlay)panel.Loaded+=(_,_)=>timer.Start();panel.Unloaded+=(_,_)=>timer.Stop();
        }
        panel.Children.Add(Text(media[0].Str("attribution"),12,"Muted"));return panel;
    }
    async Task MeasuresPage()
    {
        var rows=await Task.Run(store.Measurements);
        foreach(var row in rows){row["date"]=Date(row.Str("day"));row["reading"]=F(row.Num("value"))+" "+row.Str("unit");}
        var table=Ui.Grid(rows,("Дата","[date]",86),("Параметр","[kind]",-1),("Значение","[reading]",90),("Комментарий","[notes]",-1));
        async Task Edit(Row? r)
        {
            var f=new Form(this,"Измерение",425,490);var date=f.Input("Дата (ГГГГ-ММ-ДД)",r?.Str("day")??Format.Today);
            var kind=f.Choose("Параметр",Store.Measures.Select(m=>new Option(m.Key,m.Key+" · "+m.Value.Unit)),r?.Str("kind")??"Вес тела");
            var value=f.Input("Значение",r?.Str("value")??"");var notes=f.Input("Комментарий",r?.Str("notes")??"",true);
            if(f.Ask(()=>store.SaveMeasure(r?.Str("id"),date.Text,Pick(kind),Number(value)??throw new InvalidDataException("Введите значение."),notes.Text)))await ShowPage("Измерения");
        }
        ActionButton("Записать измерение",()=>Edit(null),true);var edit=Act("Изменить",()=>table.SelectedItem is Row r?Edit(r):Task.CompletedTask);edit.IsEnabled=false;
        table.SelectionChanged+=(_,_)=>edit.IsEnabled=table.SelectedItem is Row;
        ActionButton("Добавить фото",async()=>{if(AddMedia(null,Format.Today))await ShowPage("Измерения");});
        var photos=store.Media(null);var p=Stack(SectionTitle("Фотографии формы",photos.Count==0?"Здесь можно сравнивать фотографии по датам.":null));
        foreach(var m in photos)p.Children.Add(Act(Date(m.Str("day"))+"  ·  "+m.Str("name"),()=>ShowMedia(m)));
        table.MouseDoubleClick+=(_,_)=>{if(table.SelectedItem is Row r)Run(()=>Edit(r));};var log=rows.Count==0?EmptyPanel("Первое измерение","Нажмите «Записать измерение», чтобы добавить вес, обхват или показатель восстановления."):
            Card(Below(SectionHeading("Журнал измерений",edit),table),12);
        if(rows.Count>0)table.SelectedIndex=0;
        var sidebar=Stack();
        if(rows.Count>0)
        {
            var latest=rows[0];string unit=latest.Str("unit");
            var metric=Stack(Text(latest.Str("kind"),14,"Muted",true),Text(F(latest.Num("value"))+" "+unit,32,"Accent",true),Text(Date(latest.Str("day")),13,"Muted"));
            var previous=rows.Skip(1).FirstOrDefault(r=>r.Str("kind")==latest.Str("kind")&&r.Str("unit")==unit);
            if(previous!=null&&latest.Num("value")-previous.Num("value") is double delta)
            {
                var change=Text((delta>0?"+":"")+F(delta)+" "+unit+" с "+Date(previous.Str("day")),13,"Muted");change.Margin=new(0,9,0,0);metric.Children.Add(change);
            }
            var tile=Card(metric);tile.Margin=new(0,0,0,12);sidebar.Children.Add(tile);
        }
        sidebar.Children.Add(Card(p));Body.Content=Split(log,Scroll(sidebar),1.8,1);
        Status.Text="Фотографии хранятся в личной базе. Включение числовых измерений в AI Workspace задаётся отдельно.";
    }
}
