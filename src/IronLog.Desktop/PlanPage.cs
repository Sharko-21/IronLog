using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    static string Prescription(Target t)=>$"{t.Sets} × "+(t.RepsMin==t.RepsMax?t.RepsMin.ToString():$"{t.RepsMin}–{t.RepsMax}")+(t.RepBasis=="per_side"?" на сторону":"")+
        (t.WeightBasis=="bodyweight"?" · свой вес":t.WeightKg==null?"":" · "+(t.WeightBasis=="per_implement"?"по ":"")+F(t.WeightKg)+" кг")
        +(t.TargetRir==null?"":" · RIR "+F(t.TargetRir))+$" · отдых {t.RestSeconds} с"+(t.WarmupSets==0?"":$" · разминка {t.WarmupSets}")
        +(t.Superset.Length==0?"":" · суперсет "+t.Superset);
    async Task PlanPage()
    {
        ActionButton("Создать план",()=>EditPlan(null),true);ActionButton("Импорт JSON",async()=>
        {var path=Open("Тренировочный план (*.json)|*.json");if(path!=null)await PlanFromFile(path);});
        var data=await Task.Run(()=>(Plans:store.Plans(),Days:store.Schedule(),Names:store.Exercises(true)));
        var names=data.Names.ToDictionary(row=>row.Str("id"),row=>row.Str("name"));
        var dates=ScheduleList(data.Days);
        var detail=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        void SelectDay()
        {
            if(dates.SelectedItem is not Row day)
            {
                detail.Content=EmptyPanel("Расписание пусто","Создайте план или импортируйте готовый JSON.");return;
            }
            var assignment=JsonSerializer.Deserialize<Assignment>(day.Str("data"),Format.Json)!;
            var date=DateOnly.Parse(day.Str("day"),Format.Inv);
            var heading=SectionTitle(assignment.Title,date.ToString("d MMMM yyyy",Russian)+"   ·   "+CountText(assignment.Exercises.Length,"упражнение","упражнения","упражнений"));
            var start=Act("Начать тренировку",async()=>{store.Start(day.Str("id"));await ShowPage("Тренировка");},true);
            var move=Act("Перенести",async()=>
            {
                var form=new Form(this,"Перенести тренировку",380,270);
                var field=form.Input("Новая дата (ГГГГ-ММ-ДД)",day.Str("day"));
                if(form.Ask(()=>store.Reschedule(day.Str("id"),field.Text)))await ShowPage("Планы");
            });
            var items=Stack();
            foreach(var target in assignment.Exercises)
            {
                var line=Stack(Text(names.GetValueOrDefault(target.ExerciseId,target.ExerciseId),15,"Ink",true),Text(Prescription(target),13,"Muted"));
                var divider=new Border{Child=line,BorderThickness=new(0,0,0,1),Padding=new(0,9,0,9)};
                divider.SetResourceReference(Border.BorderBrushProperty,"Edge");items.Children.Add(divider);
            }
            detail.Content=Card(Below(Stack(heading,Bar(start,PreviewButton(day),move)),Scroll(items)));
        }
        dates.SelectionChanged+=(_,_)=>SelectDay();
        var left=Card(Below(SectionTitle("Расписание",CountText(data.Days.Count,"тренировка в плане","тренировки в плане","тренировок в плане")),dates),12);
        Body.Content=Split(left,detail,.9,1.4);
        if(data.Days.Count>0)dates.SelectedIndex=0;else SelectDay();
        ActionButton("Мои планы",()=>ManagePlans(data.Plans));
        Status.Text="Выберите дату в расписании, чтобы посмотреть упражнения.";
    }
    Button PreviewButton(Row day)=>Act("Предпросмотр",()=>Done(()=>ShowSchedulePreview(day)));
    void ShowSchedulePreview(Row day)
    {
        var assignment=JsonSerializer.Deserialize<Assignment>(day.Str("data"),Format.Json)!;
        var names=store.Exercises(true).ToDictionary(e=>e.Str("id"),e=>e.Str("name"));
        var summary=SectionTitle(assignment.Title,DateOnly.Parse(day.Str("day"),Format.Inv).ToString("dddd, d MMMM yyyy",Russian)+
            "   ·   "+CountText(assignment.Exercises.Length,"упражнение","упражнения","упражнений")+"   ·   "+
            CountText(assignment.Exercises.Sum(e=>e.Sets),"рабочий подход","рабочих подхода","рабочих подходов"));
        var content=Stack();
        if(assignment.Goal.Length>0)content.Children.Add(SectionTitle("Цель занятия",assignment.Goal));
        if(assignment.Notes.Length>0)content.Children.Add(SectionTitle("Заметка к тренировке",assignment.Notes));
        foreach(var target in assignment.Exercises)
        {
            var exercise=Stack(Text(names.GetValueOrDefault(target.ExerciseId,target.ExerciseId),16,"Ink",true),Text(Prescription(target),14,"Accent"));
            if(target.Notes.Length>0)DetailBlock(exercise,"Техника и подсказки",target.Notes);
            if(target.Alternatives.Length>0)DetailBlock(exercise,"Варианты замены",string.Join(", ",target.Alternatives.Select(id=>names.GetValueOrDefault(id,id))));
            var card=Card(exercise,12);card.Margin=new(0,0,6,8);content.Children.Add(card);
        }
        var form=new Form(this,"Предпросмотр тренировки",650,630);
        form.Height=Math.Min(form.Height,SystemParameters.WorkArea.Height-20);
        var close=Button("Закрыть",()=>form.DialogResult=false);close.IsCancel=true;close.IsDefault=true;
        form.Buttons.Children.Add(close);
        form.Layout.Children.Add(Below(summary,Scroll(content)));form.ShowDialog();
    }
    ListBox ScheduleList(List<Row> schedule)
    {
        foreach(var day in schedule)
        {
            var date=DateOnly.Parse(day.Str("day"),Format.Inv);
            day["number"]=date.Day;day["month"]=date.ToString("MMM",Russian).TrimEnd('.');
            day["weekday"]=date.ToString("dddd",Russian);
        }
        var list=RecordList(schedule,"ScheduleRow");
        list.MouseDoubleClick+=(_,e)=>
        {
            if(e.ChangedButton==MouseButton.Left&&e.OriginalSource is DependencyObject source&&
               ItemsControl.ContainerFromElement(list,source) is ListBoxItem {Content:Row day})
            {e.Handled=true;Run(()=>Done(()=>ShowSchedulePreview(day)));}
        };
        list.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter&&list.SelectedItem is Row day){e.Handled=true;if(!e.IsRepeat)Run(()=>Done(()=>ShowSchedulePreview(day)));}
        };
        return list;
    }
    async Task ManagePlans(List<Row> plans)
    {
        foreach(var plan in plans)plan["status"]=plan.Int("archived")==1?"В архиве":"Действует";
        var form=new Form(this,"Мои планы",680,470);
        var list=Ui.Grid(plans,("Название","[title]",-1),("Редакция","[current_revision]",80),("Состояние","[status]",105));
        if(plans.Count==0){form.Ask(null,"Закрыть",EmptyPanel("Планов пока нет","Создайте первый план на странице расписания."));return;}
        list.SelectedIndex=0;
        var versions=Button("Редакции",()=>{if(list.SelectedItem is Row p)ShowRevisions(p,form);});
        string operation="";
        Button Choose(string caption,string value)=>Button(caption,()=>{if(list.SelectedItem is Row){operation=value;form.DialogResult=true;}});
        var archive=Choose("В архив","archive");
        void ArchiveCaption()=>archive.Content=list.SelectedItem is Row p&&p.Int("archived")==1?"Вернуть из архива":"В архив";
        ArchiveCaption();list.SelectionChanged+=(_,_)=>ArchiveCaption();
        form.Layout.Children.Add(Below(Bar(Choose("Изменить","edit"),versions,archive),list));
        form.Buttons.Children.Add(Button("Закрыть",()=>form.DialogResult=false));
        if(form.ShowDialog()!=true||list.SelectedItem is not Row selected)return;
        if(operation=="edit")await EditPlan(JsonSerializer.Deserialize<Plan>(selected.Str("data"),Format.Json));
        if(operation=="archive"){store.ArchivePlan(selected.Str("id"),selected.Int("archived")==0);await ShowPage("Планы");}
    }
    async Task PlanFromFile(string path)
    {
        string raw=await Task.Run(()=>Store.ReadPlanFile(path));
        if(await Task.Run(()=>store.WasAccepted(raw)))
        {
            string root=store.Setting("workspace");
            if(root.Length>0 && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.Combine(root,"incoming"),StringComparison.OrdinalIgnoreCase)
                && Confirm("Эта редакция уже сохранена. Переместить её из incoming в imported?"))
                {Store.MoveIncoming(root,path,raw,true);ScanIncoming();}
            Status.Text="Эта редакция уже сохранена.";return;
        }
        if(await ReviewPlan(raw,path))await ShowPage("Планы");
    }
    void ShowRevisions(Row plan,Window owner)
    {
        var f=new Form(owner,"Редакции · "+plan.Str("title"),790,560);var versions=store.Versions(plan.Str("id"));
        var grid=Ui.Grid(versions,("Ред.","[revision]",55),("Название","[title]",-1));
        var raw=Box("",true);raw.IsReadOnly=true;raw.FontFamily=new("Consolas");raw.FontSize=12;
        grid.SelectionChanged+=(_,_)=>{if(grid.SelectedItem is Row r)raw.Text=r.Str("data");};grid.SelectedIndex=0;
        f.Ask(null,"Закрыть",Split(grid,raw,.7,1.3));
    }
    async Task<bool> ReviewPlan(string raw,string? path=null)
    {
        var preview=await Task.Run(()=>store.PreviewPlan(raw));var p=preview.Plan;
        var f=new Form(this,"Проверка плана",720,595);var names=store.Exercises(true).ToDictionary(x=>x.Str("id"),x=>x.Str("name"));
        f.Fields.Children.Add(Sub(p.Title+"  ·  редакция "+p.Revision));f.Fields.Children.Add(Text(
            $"Новые тренировки — {preview.NewDays}, изменены — {preview.ChangedDays}, сняты — {preview.RemovedDays}.",14,"Muted"));
        foreach(var w in preview.Warnings)f.Fields.Children.Add(Text(w,13));
        foreach(var line in preview.Changes)f.Fields.Children.Add(Text(line,13,"Muted"));
        foreach(var w in p.Workouts)
        {
            var h=Sub(Date(w.Date)+"  ·  "+w.Title);h.Margin=new(0,12,0,4);f.Fields.Children.Add(h);
            if(w.Goal.Length>0)f.Fields.Children.Add(Text(w.Goal));if(w.Notes.Length>0)f.Fields.Children.Add(Text(w.Notes,13,"Muted"));
            foreach(var t in w.Exercises){f.Fields.Children.Add(Text(names[t.ExerciseId]+"    "+Prescription(t),13));if(t.Notes.Length>0)f.Fields.Children.Add(Text(t.Notes,12,"Muted"));}
        }
        if(!f.Ask(null,"Принять редакцию"))return false;
        if(path!=null&&Store.ReadPlanFile(path)!=raw)throw new IOException("Файл изменился после предпросмотра.");
        await Task.Run(()=>store.AcceptPlan(raw));
        var root=store.Setting("workspace");if(path!=null&&root.Length>0)Store.MoveIncoming(root,path,raw,true);
        Status.Text="Редакция сохранена в локальной базе.";return true;
    }
    async Task EditPlan(Plan? existing)
    {
        var f=new Form(this,existing==null?"Новый тренировочный план":"Редактировать план",920,715);
        var shell=existing??new Plan();var title=Box(existing?.Title??"");var goal=Box(string.Join("\n",shell.Goals));
        var days=shell.Workouts.ToList();var dayList=new ListBox{DisplayMemberPath="Name",MinHeight=65};var targets=new ListBox{DisplayMemberPath="Name"};
        var choices=ExerciseChoices().ToList();var names=choices.ToDictionary(x=>x.Id,x=>x.Name);
        var head=new StackPanel();Field(head,"Название плана",title);Field(head,"Цель плана",goal);
        var start=Box(existing?.Period.Start??"");var finish=Box(existing?.Period.End??"");
        var startBox=new StackPanel();var finishBox=new StackPanel();Field(startBox,"Начало периода (по умолчанию первый день)",start);
        Field(finishBox,"Конец периода (по умолчанию последний день)",finish);head.Children.Add(Split(startBox,finishBox));
        void FillTargets(){int i=dayList.SelectedIndex;targets.ItemsSource=i<0?new List<Option>():days[i].Exercises.Select(t=>new Option(t.ExerciseId,names.GetValueOrDefault(t.ExerciseId,t.ExerciseId)+"   "+Prescription(t))).ToList();}
        void Refresh(int i){dayList.ItemsSource=days.Select(w=>new Option(w.WorkoutId,Date(w.Date)+"  ·  "+w.Title)).ToList();dayList.SelectedIndex=days.Count==0?-1:Math.Clamp(i,0,days.Count-1);FillTargets();}
        void EditDay(bool add)
        {
            int idx=dayList.SelectedIndex;if(!add&&idx<0)return;var w=add?new Assignment():days[idx];var dialog=new Form(f,add?"Добавить день":"Изменить день",435,495);
            var d=dialog.Input("Дата (ГГГГ-ММ-ДД)",w.Date);var label=dialog.Input("Название",w.Title);var aim=dialog.Input("Цель занятия",w.Goal);var note=dialog.Input("Инструкции",w.Notes,true);
            if(dialog.Ask(()=>{Format.IsoDay(d.Text);if(string.IsNullOrWhiteSpace(label.Text))throw new InvalidDataException("Введите название.");}))
            {var updated=w with{Date=d.Text,Title=label.Text.Trim(),Goal=aim.Text,Notes=note.Text};if(add)days.Add(updated);else days[idx]=updated;Refresh(add?days.Count-1:idx);}
        }
        void EditTarget(bool add)
        {
            int i=dayList.SelectedIndex,j=targets.SelectedIndex;if(i<0){EditDay(true);i=dayList.SelectedIndex;}if(i<0 || !add&&j<0)return;
            var items=days[i].Exercises.ToList();var result=TargetForm(f,add?null:items[j],choices);
            if(result==null)return;if(add)items.Add(result);else items[j]=result;days[i]=days[i] with{Exercises=items.ToArray()};FillTargets();targets.SelectedIndex=add?items.Count-1:j;
        }
        void ChangeTarget(int offset,bool remove=false)
        {
            int i=dayList.SelectedIndex,j=targets.SelectedIndex;if(i<0||j<0)return;var items=days[i].Exercises.ToList();
            if(remove)items.RemoveAt(j);else{int k=j+offset;if(k<0||k>=items.Count)return;(items[j],items[k])=(items[k],items[j]);}
            days[i]=days[i] with{Exercises=items.ToArray()};FillTargets();if(items.Count>0)targets.SelectedIndex=Math.Clamp(j+offset,0,items.Count-1);
        }
        dayList.SelectionChanged+=(_,_)=>FillTargets();dayList.MouseDoubleClick+=(_,_)=>EditDay(false);targets.MouseDoubleClick+=(_,_)=>EditTarget(false);
        var left=Below(Stack(Sub("Тренировочные дни"),Bar(Button("Добавить",()=>EditDay(true)),Button("Изменить",()=>EditDay(false)),
            Button("Убрать",()=>{int i=dayList.SelectedIndex;if(i>=0){days.RemoveAt(i);Refresh(i);}}))),dayList);
        var right=Below(Stack(Sub("Упражнения дня"),Bar(Button("Добавить",()=>EditTarget(true)),Button("Изменить",()=>EditTarget(false)),
            Button("↑",()=>ChangeTarget(-1)),Button("↓",()=>ChangeTarget(1)),Button("Убрать",()=>ChangeTarget(0,true)))),targets);
        Refresh(0);string raw="";
        if(!f.Ask(()=>{
            if(days.Count==0 || string.IsNullOrWhiteSpace(title.Text) || days.Any(w=>w.Exercises.Length==0))throw new InvalidDataException("Укажите название, хотя бы один день и упражнения для каждого дня.");
            var range=days.Select(w=>w.Date).Order().ToList();
            var p=shell with{Revision=existing==null?1:existing.Revision+1,Title=title.Text.Trim(),Goals=goal.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries),
                Period=new(start.Text.Trim().Length==0?range[0]:Format.IsoDay(start.Text.Trim()),
                    finish.Text.Trim().Length==0?range[^1]:Format.IsoDay(finish.Text.Trim())),Workouts=days.ToArray()};
            raw=JsonSerializer.Serialize(p,Format.Json);store.PreviewPlan(raw);
        },"Проверить план",Below(head,Split(left,right,.8,1.3))))return;
        if(await ReviewPlan(raw))await ShowPage("Планы");
    }
    Target? TargetForm(Window owner,Target? existing,List<Option> choices)
    {
        var t=existing??new Target();var f=new Form(owner,"Параметры упражнения",490,660);
        var ex=f.Choose("Упражнение",choices,existing?.ExerciseId);var sets=f.Input("Рабочие подходы",t.Sets.ToString());
        var lo=f.Input("Повторы от",t.RepsMin.ToString());var hi=f.Input("Повторы до",t.RepsMax.ToString());var kg=f.Input("Целевой вес, кг",t.WeightKg?.ToString()??"");
        var basis=f.Choose("Вес",BasisOptions,t.WeightBasis);
        var count=f.Input("Количество одновременно используемых снарядов (1 или 2)",t.Implements?.ToString()??"");
        var rep=f.Choose("Учёт повторов",RepOptions,t.RepBasis);
        var rir=f.Input("Целевой RIR",t.TargetRir?.ToString()??"");var rest=f.Input("Отдых, с",t.RestSeconds.ToString());var warm=f.Input("Разминочные подходы",t.WarmupSets.ToString());
        var group=f.Input("Суперсет, необязательно",t.Superset);var alt=f.Input("ID альтернатив через запятую",string.Join(", ",t.Alternatives));var notes=f.Input("Инструкции",t.Notes,true);
        Target? result=null;
        f.Ask(()=>{
            result=t with{ExerciseId=Pick(ex),Sets=Integer(sets)??0,RepsMin=Integer(lo)??0,RepsMax=Integer(hi)??0,WeightKg=Number(kg),WeightBasis=Pick(basis),
                Implements=Integer(count),RepBasis=Pick(rep),TargetRir=Number(rir),RestSeconds=Integer(rest)??0,WarmupSets=Integer(warm)??0,Superset=group.Text,
                Alternatives=alt.Text.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),Notes=notes.Text};
            if(result.ExerciseId.Length==0||result.Sets is <1 or >100 || result.RepsMin<0 || result.RepsMax<result.RepsMin ||
                result.WarmupSets is <0 or >20 || result.RestSeconds is <0 or >3600 || result.Implements is not(null or 1 or 2) ||
                result.TargetRir is <0 or >10 || result.WeightKg is <0 or >2000 || result.Alternatives.Any(a=>!choices.Any(c=>c.Id==a)))
                {result=null;throw new InvalidDataException("Проверьте диапазоны и ID альтернатив.");}
        });
        return f.DialogResult==true?result:null;
    }
}
