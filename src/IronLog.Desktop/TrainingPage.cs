using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    string? activeItem;TextBlock? clockLabel;DateTimeOffset? started,restEnd,pausedAt;TimeSpan pausedDuration;Func<Task>? logAction;
    System.Windows.Forms.NotifyIcon? notifier;
    int ticks;
    sealed record SetDraft(string Weight,string Reps,string Reserve,string Rest,bool Warmup);
    readonly Dictionary<string,SetDraft> setDrafts=new();
    sealed class ExerciseStep(Row row) : System.ComponentModel.INotifyPropertyChanged
    {
        public Row Data {get;}=row;
        public string Name=>Data.Str("label");
        public Target? Plan {get;}=row["target"] is string json?JsonSerializer.Deserialize<Target>(json,Format.Json):null;
        public string Assignment
        {
            get
            {
                if(Plan is not {} t)return "Свободное упражнение";
                string reps=t.RepsMin==t.RepsMax?t.RepsMin.ToString():$"{t.RepsMin}–{t.RepsMax}";
                string load=t.WeightBasis=="bodyweight"?" · свой вес":t.WeightKg is {} kg
                    ?" · "+(t.WeightBasis=="per_implement"?"по ":"")+F(kg)+" кг":"";
                string side=t.RepBasis=="per_side"?" на сторону":"";
                return CountText(t.Sets,"подход","подхода","подходов")+" × "+reps+" повт."+side+load;
            }
        }
        string progress="";
        public string Progress
        {
            get=>progress;
            set{if(progress==value)return;progress=value;PropertyChanged?.Invoke(this,new(nameof(Progress)));}
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
    void Tick()
    {
        var now=DateTimeOffset.UtcNow;
        if(clockLabel!=null && started.HasValue)
        {
            var instant=pausedAt??now;
            var elapsed=instant-started.Value-pausedDuration;
            if(elapsed<TimeSpan.Zero)elapsed=TimeSpan.Zero;
            var left=restEnd-instant;
            clockLabel.Text=(pausedAt.HasValue?"На паузе":"Время занятия")+$"  {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"+
                (left is {TotalSeconds:>0} r?$"     Отдых  {(int)r.TotalMinutes:00}:{r.Seconds:00}":"");
        }
        if(pausedAt==null && restEnd is {} end && now>=end)
        {
            restEnd=null;Status.Text="Отдых завершён. Можно записывать следующий подход.";
            if(store.Setting("notify","1")=="1")
            {
                try{notifier??=new System.Windows.Forms.NotifyIcon{Icon=System.Drawing.SystemIcons.Information,Visible=true,Text="IronLog"};
                    notifier.ShowBalloonTip(3500,"IronLog","Отдых завершён",System.Windows.Forms.ToolTipIcon.Info);}
                catch(System.ComponentModel.Win32Exception){System.Media.SystemSounds.Asterisk.Play();}
            }
        }
        if(++ticks%3==0&&!busy)ScanIncoming();
    }
    async Task ActivePage()
    {
        var wid=store.Active();if(wid==null)
        {
            started=null;restEnd=null;pausedAt=null;activeItem=null;setDrafts.Clear();ActionButton("Свободная тренировка",async()=>{store.Start();activeItem=null;await ShowPage("Тренировка");},true);
            var schedule=await Task.Run(store.Schedule);
            var g=ScheduleList(schedule);
            if(schedule.Count>0)g.SelectedIndex=0;
            var top=Stack(Sub("Предстоящие тренировки"));
            if(schedule.Count>0)
            {
                var preview=Act("Предпросмотр",()=>Done(()=>{if(g.SelectedItem is Row s)ShowSchedulePreview(s);}));
                var start=Act("Начать выбранную",async()=>{if(g.SelectedItem is Row s){store.Start(s.Str("id"));activeItem=null;await ShowPage("Тренировка");}},true);
                top.Children.Add(Bar(preview,start));
            }
            else top.Children.Add(Text("Вы можете начать свободную тренировку или создать план.",14,"Muted"));
            Body.Content=Card(Below(top,g));return;
        }
        var state=await Task.Run(()=>(store.Workouts().Single(r=>r.Str("id")==wid),store.Items(wid)));
        var workout=state.Item1;var items=state.Item2;
        started=DateTimeOffset.Parse(workout.Str("started"));
        pausedAt=DateTimeOffset.TryParse(workout.Str("paused_at"),out var pauseStart)?pauseStart:null;
        pausedDuration=TimeSpan.FromTicks(Convert.ToInt64(workout["paused_ticks"]));
        restEnd=DateTimeOffset.TryParse(workout.Str("rest_until"),out var end)&&end>(pausedAt??DateTimeOffset.UtcNow)?end:null;
        bool isPaused=pausedAt.HasValue;
        Heading.Text=workout.Str("title");clockLabel=Text("",16,"Accent",true);
        clockLabel.VerticalAlignment=VerticalAlignment.Center;clockLabel.Margin=new(0,0,16,6);Tick();
        var pause=Act(isPaused?"Продолжить":"Пауза",async()=>
        {
            store.SetWorkoutPaused(wid,!isPaused);
            await ShowPage("Тренировка");
        },isPaused);
        var reset=Act("Сбросить тренировку…",async()=>
        {
            bool planned=workout.Str("schedule_id").Length>0;
            string result=planned?"Плановая тренировка снова появится в расписании.":"Свободная тренировка будет отменена.";
            if(!Confirm("Сбросить текущее занятие? Все записанные в нём подходы будут удалены. "+result))return;
            store.CancelWorkout(wid);
            restEnd=null;
            await ShowPage("Тренировка");
            Status.Text=planned?"Занятие отменено. Проверьте расписание тренировок.":"Свободная тренировка отменена.";
        });
        var timing=new DockPanel();
        var timerActions=Bar(pause,reset);DockPanel.SetDock(timerActions,Dock.Right);timing.Children.Add(timerActions);timing.Children.Add(clockLabel);
        clockLabel.FontSize=18;clockLabel.Margin=new(6,0,8,2);
        var timerBar=Card(timing,8);timerBar.Margin=new(0,0,0,10);
        ActionButton("Добавить упражнение",async()=>{if(ChooseExercise("Добавить упражнение") is string ex){activeItem=store.AddItem(wid,ex);await ShowPage("Тренировка");}});
        ActionButton("Завершить занятие",async()=>
        {
            var f=new Form(this,"Завершить тренировку",450,455);var feeling=f.Input("Самочувствие");var difficulty=f.Input("Субъективная сложность от 1 до 10");var notes=f.Input("Комментарий",workout.Str("notes"),true);
            if(!f.Ask(()=>store.Finish(wid,feeling.Text,Integer(difficulty),notes.Text),"Завершить"))return;
            restEnd=null;pausedAt=null;setDrafts.Clear();await OpenHistory(wid);
            if(store.Setting("auto_workspace")=="1"&&store.Setting("workspace").Length>0)await ExportNow();
            if(store.Setting("auto_backup","1")=="1")await Task.Run(store.RefreshDailyBackup);
        });
        var logged=items.ToDictionary(r=>r.Str("id"),r=>store.Sets(r.Str("id")));
        void UpdateCount(ExerciseStep step)
        {
            var row=step.Data;
            var target=step.Plan;
            int n=logged[row.Str("id")].Count(s=>s.Int("warmup")==0);
            step.Progress=row.Int("skipped")==1?"Пропущено":n==0?"":target==null?"Записано · "+CountText(n,"подход","подхода","подходов"):
                n>target.Sets?$"Выполнено {n} · план {target.Sets}":$"Выполнено {n} из {target.Sets}";
        }
        var steps=items.Select(r=>new ExerciseStep(r)).ToList();
        foreach(var step in steps)UpdateCount(step);
        var progressText=Text("",13,"Muted",true);
        var progressBar=new ProgressBar{Minimum=0,Height=5,Margin=new(0,5,0,11)};
        progressBar.SetResourceReference(ForegroundProperty,"Accent");
        var planned=steps.Sum(step=>step.Plan?.Sets??0);
        void SessionProgress()
        {
            int work=0,fulfilled=0;
            foreach(var step in steps)
            {
                int count=logged[step.Data.Str("id")].Count(set=>set.Int("warmup")==0);
                work+=count;fulfilled+=Math.Min(count,step.Plan?.Sets??0);
            }
            progressText.Text=planned==0?"Записано: "+CountText(work,"рабочий подход","рабочих подхода","рабочих подходов"):
                $"По плану выполнено {fulfilled} из {planned}"+(work>fulfilled?$"   ·   сверх плана {work-fulfilled}":"");
            progressBar.Visibility=planned>0?Visibility.Visible:Visibility.Collapsed;
            progressBar.Maximum=Math.Max(planned,1);progressBar.Value=fulfilled;
        }
        SessionProgress();
        var list=new ListBox{ItemsSource=steps,ItemTemplate=(DataTemplate)FindResource("ExerciseRow"),ItemContainerStyle=(Style)FindResource("JournalItem"),
            BorderThickness=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        list.SetResourceReference(BackgroundProperty,"Panel");ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        var entry=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top};
        Func<Task>? openGuide=null;
        void Select()
        {
            logAction=null;openGuide=null;
            if(list.SelectedItem is not ExerciseStep step)
            {
                var empty=Stack(Sub("Первое упражнение"),Text("Выберите движение из каталога, чтобы записать первый подход.",14,"Muted"));
                var choose=Act("Выбрать упражнение",async()=>{if(ChooseExercise("Первое упражнение") is string ex){activeItem=store.AddItem(wid,ex);await ShowPage("Тренировка");}},true);
                choose.HorizontalAlignment=HorizontalAlignment.Left;choose.Margin=new(0,14,0,0);empty.Children.Add(choose);entry.Content=Card(empty);return;
            }
            var it=step.Data;
            string id=it.Str("id");activeItem=id;
            var sets=logged[id];var target=step.Plan;
            var exerciseHeader=new DockPanel();
            var panel=Stack(exerciseHeader);
            var guidance=Stack();
            if(target!=null)
            {
                panel.Children.Add(Text("План  ·  "+Prescription(target),14,"Accent"));
                if(target.Notes.Length>0)guidance.Children.Add(Text(target.Notes,13,"Muted"));
                if(target.Alternatives.Length>0)guidance.Children.Add(Text("Альтернативы  ·  "+string.Join(", ",target.Alternatives),13,"Muted"));
            }
            var guideButton=Act("Техника, фото и видео",()=>openGuide?.Invoke()??Task.CompletedTask);
            guideButton.HorizontalAlignment=HorizontalAlignment.Right;guideButton.VerticalAlignment=VerticalAlignment.Top;
            guideButton.Padding=new(8,4,8,4);guideButton.Margin=new(8,0,0,4);DockPanel.SetDock(guideButton,Dock.Right);
            exerciseHeader.Children.Add(guideButton);exerciseHeader.Children.Add(Text(it.Str("label"),22,"Ink",true));
            var prev=store.Previous(it.Str("exercise_id"),wid).FirstOrDefault();
            var last=sets.LastOrDefault();
            setDrafts.TryGetValue(id,out var draft);
            var kg=Box(draft?.Weight??last?.Str("weight")??target?.WeightKg?.ToString()??"");
            var reps=Box(draft?.Reps??last?.Str("reps")??"");
            var rir=Box(draft?.Reserve??"");var rest=Box(draft?.Rest??(target?.RestSeconds??90).ToString());
            var warm=new CheckBox{Content="Разминочный подход",IsChecked=draft?.Warmup??false,Margin=new(0,7,0,6)};
            void SaveDraft()=>setDrafts[id]=new(kg.Text,reps.Text,rir.Text,rest.Text,warm.IsChecked==true);
            foreach(var input in new[]{kg,reps,rir,rest})input.TextChanged+=(_,_)=>SaveDraft();
            warm.Checked+=(_,_)=>SaveDraft();warm.Unchecked+=(_,_)=>SaveDraft();
            var form=Stack();var number=Text("",17,"Ink",true);form.Children.Add(number);
            var inputs=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=3};
            foreach(var pair in new[]{("Вес, кг",kg),("Повторы",reps),("RIR",rir)})
            {
                var col=Stack();col.Margin=new(0,0,8,0);pair.Item2.FontSize=22;pair.Item2.MinHeight=42;
                Field(col,pair.Item1,pair.Item2);inputs.Children.Add(col);
            }
            rir.ToolTip="Сколько повторов оставалось в запасе. Можно оставить пустым.";
            form.Children.Add(inputs);
            if(prev!=null)
            {
                var prevBar=Bar();
                var lastTime=Text(Date(prev.Str("day"))+"   ·   "+F(prev.Num("weight"))+" кг × "+F(prev.Num("reps")),13,"Muted");lastTime.Margin=new(0,0,10,3);prevBar.Children.Add(lastTime);
                var use=Button("Повторить прошлый",()=>{kg.Text=prev.Str("weight");reps.Text=prev.Str("reps");reps.Focus();reps.SelectAll();});
                use.ToolTip="Подставить вес и повторы из прошлого занятия";use.MinHeight=27;use.Padding=new(8,3,8,3);prevBar.Children.Add(use);form.Children.Add(prevBar);
            }
            var extra=Stack();Field(extra,"Отдых после подхода, с",rest);extra.Children.Add(warm);
            var options=new Expander{Header="Отдых и разминка",Content=extra,IsExpanded=warm.IsChecked==true,Margin=new(0,2,0,8)};
            
            var actual=Ui.Grid(sets,("№","[pos]",40),("Вес, кг","[weight]",-1),("Повторы","[reps]",-1),("RIR","[rir]",46),("Тип","[kind]",-1));
            void SetNumber()
            {
                int work=sets.Count(s=>s.Int("warmup")==0);
                if(warm.IsChecked==true)number.Text="Разминочный подход "+(sets.Count-work+1);
                else if(target==null)number.Text="Подход "+(work+1);
                else if(work<target.Sets)number.Text=$"Рабочий подход {work+1} из {target.Sets}";
                else number.Text="Дополнительный рабочий подход "+(work-target.Sets+1);
            }
            warm.Checked+=(_,_)=>SetNumber();warm.Unchecked+=(_,_)=>SetNumber();
            void Refresh()
            {
                foreach(var set in sets)set["kind"]=set.Int("warmup")==1?"Разминка":"Рабочий";
                SetNumber();
                actual.Items.Refresh();actual.Height=Math.Min(205,42+36*sets.Count);
                actual.Visibility=sets.Count>0?Visibility.Visible:Visibility.Collapsed;
                UpdateCount(step);SessionProgress();
            }
            Task Log()
            {
                if(isPaused)return Task.CompletedTask;
                var seconds=Integer(rest);
                if(seconds is <0 or >3600)throw new InvalidDataException("Время отдыха — от 0 до 3600 секунд.");
                store.LogSet(id,Number(kg),Integer(reps),Number(rir),warm.IsChecked==true,seconds);
                it["skipped"]=0;sets.Clear();sets.AddRange(store.Sets(id));
                int duration=seconds??target?.RestSeconds??90;
                restEnd=duration>0?DateTimeOffset.UtcNow.AddSeconds(duration):null;
                rir.Clear();SaveDraft();Refresh();reps.Focus();reps.SelectAll();
                Status.Text="Подход сохранён.";return Task.CompletedTask;
            }
            logAction=isPaused?null:Log;
            var save=Act("Записать подход",Log,true);save.IsEnabled=!isPaused;save.ToolTip=isPaused?"Продолжите тренировку, чтобы записать подход.":"Enter в числовом поле или Ctrl+Enter";save.MinHeight=37;
            foreach(var field in new[]{kg,reps,rir})
                field.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;if(!e.IsRepeat)Run(Log);}};
            var actions=Bar(save);
            if(items.IndexOf(it)+1<items.Count)
                actions.Children.Add(Button("Следующее упражнение  →",()=>{list.SelectedIndex=items.IndexOf(it)+1;list.ScrollIntoView(list.SelectedItem);}));
            actions.Margin=new(0,4,0,2);form.Children.Add(actions);form.Children.Add(options);
            var box=Card(form,14);box.Margin=new(0,9,0,10);panel.Children.Add(box);
            actual.MouseDoubleClick+=(_,_)=>{if(actual.SelectedItem is Row s && SetForm(id,s)){sets.Clear();sets.AddRange(store.Sets(id));Refresh();}};
            var savedTitle=Sub("Записанные подходы");
            savedTitle.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=actual});
            panel.Children.Add(savedTitle);panel.Children.Add(actual);
            if(guidance.Children.Count>0){var guideCard=Card(guidance,10);guideCard.Margin=new(0,8,0,8);panel.Children.Add(guideCard);}
            panel.Children.Add(Bar(Act(it.Int("skipped")==1?"Вернуть упражнение":"Пропустить упражнение",async()=>{store.SetSkipped(id,it.Int("skipped")==0);await ShowPage("Тренировка");}),
                Act("Заменить",async()=>{if(ChooseExercise("Замена упражнения") is string ex){activeItem=store.ReplaceItem(id,ex);await ShowPage("Тренировка");}})));
            var editor=Scroll(panel);
            openGuide=async()=>
            {
                if(!ReferenceEquals(entry.Content,editor))return;
                var guide=await WorkoutExerciseGuide(it,target);
                if(!ReferenceEquals(list.SelectedItem,step)||!ReferenceEquals(entry.Content,editor))return;
                void Back()
                {
                    entry.Content=editor;logAction=isPaused?null:Log;guideButton.Focus();
                }
                var back=Button("← К записи подхода",Back);
                back.HorizontalAlignment=HorizontalAlignment.Left;
                var details=Below(back,Scroll(Card(guide)));
                details.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Back();}};
                logAction=null;entry.Content=details;back.Focus();
            };
            Refresh();entry.Content=editor;entry.VerticalContentAlignment=VerticalAlignment.Stretch;
            reps.Loaded+=(_,_)=>{if(!list.IsKeyboardFocusWithin){reps.Focus();reps.SelectAll();}};
        }
        list.MouseDoubleClick+=(_,e)=>
        {
            if(e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject source||
                ItemsControl.ContainerFromElement(list,source) is not ListBoxItem item||!item.IsSelected||openGuide==null)return;
            e.Handled=true;Run(openGuide);
        };
        list.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key!=Key.Enter||Keyboard.Modifiers!=ModifierKeys.None||openGuide==null)return;
            e.Handled=true;if(!e.IsRepeat)Run(openGuide);
        };
        list.SelectionChanged+=(_,_)=>Select();
        EnableWorkoutReorder(list,wid);
        Body.Content=Below(timerBar,Split(Card(Below(Stack(Sub("Упражнения"),progressText,progressBar),list),10),entry,.74,1.48));
        list.SelectedItem=steps.FirstOrDefault(x=>x.Data.Str("id")==activeItem)??steps.FirstOrDefault(x=>x.Data.Int("skipped")==0&&(x.Plan==null||logged[x.Data.Str("id")].Count(s=>s.Int("warmup")==0)<x.Plan.Sets))??steps.FirstOrDefault();if(items.Count==0)Select();
        if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        Status.Text=isPaused?"Тренировка на паузе. Нажмите «Продолжить», когда будете готовы.":"Enter в поле веса или повторов сохраняет подход.";
    }
}
