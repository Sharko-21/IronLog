using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    string? selectedWorkout;
    async Task ImportFile(string? path=null)
    {
        path??=Open("Дневник (*.xlsx;*.csv;*.tsv)|*.xlsx;*.csv;*.tsv");if(path==null)return;
        var file=await Task.Run(()=>Diary.Load(path));var f=new Form(this,"Предпросмотр дневника",1070,680);
        var summary=Text("",14,"Ink",true);var attention=new CheckBox{Content="Только строки для проверки",Margin=new(12,5,0,8)};
        var note=Text("Исправления применяются к импорту. Дважды щёлкните ячейку, чтобы изменить её. Пустые даты и упражнения наследуются внутри блока.",13,"Muted");
        var grid=Ui.Grid(file.Rows);grid.IsReadOnly=false;
        grid.Columns.Add(new DataGridCheckBoxColumn{Header="Взять",Binding=new Binding("Include"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=50});
        foreach(var col in new (string,string,double,bool)[]{("Строка","Line",62,true),("Дата или отметка","DateCell",115,false),("Упражнение","Exercise",-1.45,false),
            ("Вес × повторы × подходы","Result",-1,false),("Комментарий","Note",-.8,false),("Проверка","Review",-1,true)})
        {var c=Column(col.Item1,col.Item2,col.Item3);c.IsReadOnly=col.Item4;grid.Columns.Add(c);}
        var view=CollectionViewSource.GetDefaultView(file.Rows);
        void Refresh()
        {
            grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);
            Diary.Mark(file.Rows);var blocks=Diary.Parse(file.Rows);
            summary.Text=$"{file.Name}  ·  Блоков тренировок — {blocks.Count}  ·  Подходов — {blocks.Sum(b=>b.Entries.Sum(e=>e.Count??0))}";
            view.Filter=o=>attention.IsChecked!=true || o is SourceLine r&&r.Review.Length>0&&r.Review!="Заголовок";view.Refresh();
        }
        attention.Checked+=(_,_)=>Refresh();attention.Unchecked+=(_,_)=>Refresh();Refresh();
        var tools=Bar(Button("Пересчитать",Refresh),attention);
        var top=Stack(summary,note,tools);note.Margin=new(0,5,0,8);
        if(!f.Ask(Refresh,"Импортировать",Below(top,grid)))return;
        var result=await Task.Run(()=>store.ImportDiary(file));await ShowPage("Дневник");
        if(!result.SameFile&&store.Setting("auto_backup","1")=="1")await Task.Run(store.RefreshDailyBackup);
        Status.Text=result.SameFile?"Этот файл уже импортирован.":$"Добавлено тренировок — {result.Added}, подходов — {result.Sets}. Совпали — {result.Matched}. Блоков с изменениями — {result.Conflicts}.";
        if(result.Conflicts>0)MessageBox.Show(this,$"В {result.Conflicts} блоках с той же датой и позицией изменились записи. Существующие блоки сохранены. Сверьте их по исходным строкам в дневнике.","Совпадения в истории",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    bool hiddenHistory;
    string historyQuery="";
    Task OpenHistory(string? id,string query="")
    {
        selectedWorkout=id;
        hiddenHistory=false;historyQuery=query;
        return ShowPage("Дневник");
    }
    async Task History()
    {
        ActionButton("Импорт дневника",()=>ImportFile());
        ActionButton("Новая тренировка",()=>ShowPage("Тренировка"));
        var workouts=await Task.Run(store.Workouts);
        foreach(var row in workouts)
        {
            row["display_day"]=DateTime.TryParse(row.Str("day"),out var date)?date.ToString("d MMM yyyy",Russian):"Без даты";
            row["display_title"]=SessionName(row);
            row["display_count"]=row.Int("set_count")+" подх.";
            row["search"]=Format.Norm(string.Join(" ",row.Str("display_day"),Date(row.Str("day")),row.Str("day"),row.Str("title"),row.Str("movements")));
        }
        var view=CollectionViewSource.GetDefaultView(workouts);
        var find=Box(historyQuery);
        var clear=Button("×",()=>{find.Clear();find.Focus();});
        clear.ToolTip="Сбросить поиск";clear.Padding=new(8,0,8,0);clear.Margin=new(4,0,0,0);
        var search=new DockPanel();DockPanel.SetDock(clear,Dock.Right);search.Children.Add(clear);search.Children.Add(find);
        var mode=Combo(new[]{"Журнал тренировок","Скрытые тренировки"},hiddenHistory?"Скрытые тренировки":"Журнал тренировок");
        var head=Stack(mode);Field(head,"Дата, упражнение или название",search);
        var list=new ListBox{ItemsSource=view,ItemTemplate=(DataTemplate)FindResource("SessionRow"),ItemContainerStyle=(Style)FindResource("JournalItem"),
            BorderThickness=new(0),Padding=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        list.SetResourceReference(BackgroundProperty,"Panel");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        var detail=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        void Select()
        {
            if(list.SelectedItem is Row r){selectedWorkout=r.Str("id");detail.Content=HistoryDetails(r);}
            else detail.Content=hiddenHistory&&find.Text.Length==0?EmptyPanel("Скрытых тренировок нет","Скрытые занятия можно восстановить здесь."):EmptyPanel("Нет подходящих тренировок","Попробуйте другую дату или название упражнения.");
        }
        void Filter()
        {
            historyQuery=find.Text;
            var terms=Format.Norm(historyQuery).Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var prior=selectedWorkout;
            view.Filter=o=>o is Row r && (r.Int("hidden")==1)==hiddenHistory && terms.All(r.Str("search").Contains);
            var match=workouts.FirstOrDefault(r=>r.Str("id")==prior && view.Contains(r));
            list.SelectedItem=match??view.Cast<Row>().FirstOrDefault();
            clear.IsEnabled=historyQuery.Length>0;
            Status.Text="Найдено занятий  ·  "+list.Items.Count;
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);else Select();
        }
        mode.SelectionChanged+=(_,_)=>{hiddenHistory=mode.SelectedIndex==1;find.Clear();Filter();};
        list.SelectionChanged+=(_,_)=>Select();find.TextChanged+=(_,_)=>Filter();
        Body.Content=Split(Card(Below(head,list),9),detail,.83,1.45);
        Filter();
    }

    FrameworkElement HistoryDetails(Row workout)
    {
        string wid=workout.Str("id");
        var items=store.Items(wid);
        string title=workout.Str("title");
        var panel=Stack(Text(DateTime.TryParse(workout.Str("day"),out var day)?day.ToString("dddd, d MMMM yyyy",Russian):"Без даты",20,"Ink",true));
        if(title!="Тренировка из дневника")panel.Children.Add(Text(title,15));
        panel.Children.Add(Text(CountText(items.Count,"запись","записи","записей")+"   ·   "+CountText(workout.Int("set_count"),"подход","подхода","подходов"),13,"Muted"));
        var edit=Act("Изменить занятие",async()=>
        {
            var f=new Form(this,"Изменить тренировку",450,440);var date=f.Input("Дата (ГГГГ-ММ-ДД), можно оставить пустой",workout.Str("day"));
            var name=f.Input("Название",title);var note=f.Input("Комментарий",workout.Str("notes"),true);
            if(f.Ask(()=>store.EditWorkout(wid,date.Text,name.Text,note.Text)))await ShowPage("Дневник");
        });
        var add=Act("Добавить упражнение",async()=>{if(ChooseExercise("Добавить упражнение") is string id){store.AddItem(wid,id);await ShowPage("Дневник");}});
        var bar=Bar(add,edit);
        if(workout.Str("state")!="active")
        {
            bool hidden=workout.Int("hidden")==1;
            bar.Children.Add(Act(hidden?"Восстановить в журнале":"Скрыть из журнала",async()=>
            {
                store.SetWorkoutHidden(wid,!hidden);
                await ShowPage("Дневник");
                Status.Text=hidden?"Тренировка восстановлена в журнале.":"Тренировка перемещена в «Скрытые тренировки».";
            }));
        }
        bar.Margin=new(0,12,0,6);panel.Children.Add(bar);
        if(workout.Str("notes").Length>0)panel.Children.Add(Text(workout.Str("notes"),13,"Muted"));
        foreach(var it in items)
        {
            var sets=store.Sets(it.Str("id"));
            string label=it.Str("label") is {Length:>0} name?name:"Упражнение не указано";
            var groups=sets.GroupBy(s=>(s.Num("weight"),s.Num("reps"),s.Int("warmup"))).Select(g=>
            {
                var (kg,reps,warmup)=g.Key;
                string result=CountText(g.Count(),"подход","подхода","подходов")+" × "+F(reps)+" повт.";
                return (kg.HasValue?F(kg)+" кг   ·   ":"")+result+(warmup==1?"   ·   разминка":"");
            });
            string summary=sets.Count>0?string.Join("\n",groups):it.Num("duration_min") is double mins?F(mins)+" мин":
                it.Str("raw_result").Length>0?it.Str("raw_result"):"Результат не указан";
            var h=Stack(Text(label,15,"Ink",true),Text(summary,13,"Muted"));
            var exp=new Expander{Header=h,HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new(0,5,0,0)};
            exp.Expanded+=(_,_)=>{if(exp.Content==null)exp.Content=SetDetails(it,sets);};
            panel.Children.Add(exp);
        }
        return Scroll(Card(panel,16));
    }
    FrameworkElement SetDetails(Row item,List<Row> sets)
    {
        string id=item.Str("id");
        var top=Stack();
        if(item["source_line"]!=null)top.Children.Add(Text("Строка "+item.Str("source_line")+"   ·   "+item.Str("raw_result"),12,"Muted"));
        if(item.Str("notes").Length>0)top.Children.Add(Text(item.Str("notes"),13,"Muted"));
        foreach(var s in sets)s["kind"]=s.Int("classified")==0?"Не указан":s.Int("warmup")==1?"Разминка":"Рабочий";
        var g=Ui.Grid(sets,("№","[pos]",36),("Вес, кг","[weight]",-1),("Повторы","[reps]",-1),("RIR","[rir]",46),("Тип","[kind]",-1));
        g.Height=Math.Min(240,42+sets.Count*36);if(sets.Count>0){g.SelectedIndex=0;top.Children.Add(g);}
        async Task Edit(){if(g.SelectedItem is Row r && SetForm(id,r))await ShowPage("Дневник");}
        var change=Act("Изменить подход",Edit);var remove=Act("Удалить",async()=>
        {if(g.SelectedItem is Row r&&Confirm("Удалить выбранный подход?")){store.DeleteSet(r.Str("id"));await ShowPage("Дневник");}});
        change.IsEnabled=remove.IsEnabled=sets.Count>0;
        var tools=Bar(Act("Добавить подход",async()=>{if(SetForm(id,null))await ShowPage("Дневник");}),change,remove,Act("Править запись",async()=>
        {
            var f=new Form(this,"Правка записи",485,470);var ex=f.Choose("Упражнение",new[]{new Option("","Текстовая запись")}.Concat(ExerciseChoices()),item.Str("exercise_id"));
            var label=f.Input("Название в дневнике",item.Str("label"));var notes=f.Input("Комментарий",item.Str("notes"),true);
            if(f.Ask(()=>store.EditItem(id,Pick(ex)==""?null:Pick(ex),label.Text,notes.Text)))await ShowPage("Дневник");
        }));
        tools.Margin=new(0,7,0,0);top.Children.Add(tools);g.MouseDoubleClick+=(_,_)=>Run(Edit);return top;
    }
    bool SetForm(string item,Row? set)
    {
        var f=new Form(this,set==null?"Добавить подход":"Изменить подход",380,435);
        var kg=f.Input("Фактический вес, кг",set?.Str("weight")??"");var reps=f.Input("Повторы",set?.Str("reps")??"");var rir=f.Input("RIR, необязательно",set?.Str("rir")??"");
        var types=new List<Option>{new("work","Рабочий"),new("warm","Разминка")};
        if(set!=null)types.Add(new("unknown","Не указан"));
        var type=f.Choose("Тип подхода",types,set?.Int("classified")==0?"unknown":set?.Int("warmup")==1?"warm":"work");
        return f.Ask(()=>{if(set==null)store.LogSet(item,Number(kg),Integer(reps),Number(rir),Pick(type)=="warm");
            else store.EditSet(set.Str("id"),Number(kg),Integer(reps),Number(rir),Pick(type)=="warm",Pick(type)!="unknown");});
    }
    string? ChooseExercise(string title)
    {
        var f=new Form(this,title,530,530);var query=Box();var choices=ExerciseChoices().ToList();var list=new ListBox{ItemsSource=choices,DisplayMemberPath="Name"};
        query.TextChanged+=(_,_)=>{list.ItemsSource=choices.Where(x=>x.Name.Contains(query.Text,StringComparison.CurrentCultureIgnoreCase)).ToList();list.SelectedIndex=0;};
        list.SelectedIndex=0;var head=Stack();Field(head,"Поиск по названию",query);
        return f.Ask(()=>{if(list.SelectedItem==null)throw new InvalidDataException("Выберите упражнение.");},"Выбрать",Below(head,list))?(list.SelectedItem as Option)?.Id:null;
    }
}
