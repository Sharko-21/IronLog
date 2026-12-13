using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IronLog.Core;
using static IronLog.Desktop.Ui;

namespace IronLog.Desktop;

public partial class MainWindow
{
    int overviewDays=30;
    DateTime? calendarMonth;
    static readonly CultureInfo Russian=CultureInfo.GetCultureInfo("ru-RU");
    static string SessionName(Row row)
    {
        string title=row.Str("title");
        if(title=="Тренировка из дневника" && row.Str("movements").Length>0)return row.Str("movements");
        return title;
    }
    static string MonthName(DateTime day)=>Russian.TextInfo.ToTitleCase(day.ToString("MMMM yyyy",Russian));
    static TextBlock OneLine(string value,double size,string tone="Ink",bool bold=false)
    {
        var t=Text(value,size,tone,bold);
        t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=value;
        return t;
    }
    static DockPanel SectionHeading(string label,UIElement? trailing=null)
    {
        var header=new DockPanel{Margin=new(0,0,0,9)};
        if(trailing!=null){DockPanel.SetDock(trailing,Dock.Right);header.Children.Add(trailing);}
        header.Children.Add(Text(label,17,"Ink",true));return header;
    }
    static string Plural(int n,string one,string few,string many)=>
        n%100 is >=11 and <=14?many:(n%10) switch{1=>one,2 or 3 or 4=>few,_=>many};
    static string CountText(int n,string one,string few,string many)=>n+" "+Plural(n,one,few,many);

    async Task Overview()
    {
        Heading.Text="Обзор тренировок";
        ActionButton("Импорт дневника",()=>ImportFile());
        var result=await Task.Run(()=>(history:store.Workouts(),schedule:store.Schedule()));
        var completed=result.history.Where(r=>r.Str("state")!="active").ToList();
        var visible=completed.Where(r=>r.Int("hidden")==0).ToList();
        var active=result.history.FirstOrDefault(r=>r.Str("state")=="active");
        var next=result.schedule.FirstOrDefault(r=>string.CompareOrdinal(r.Str("day"),Format.Today)>=0);
        var pageBody=Stack();
        var hero=WorkoutBanner(active,next,visible.FirstOrDefault());
        hero.Margin=new(0,0,0,14);pageBody.Children.Add(hero);
        var activity=Card(new Grid(),17);
        var calendar=Card(new Grid(),15);
        void Activity()=>activity.Child=ActivitySummary(completed,Activity);
        void Calendar()=>calendar.Child=ActivityCalendar(visible,Calendar);
        Activity();Calendar();
        var middle=new Grid();
        middle.ColumnDefinitions.Add(new(){Width=new(1.45,GridUnitType.Star)});
        middle.ColumnDefinitions.Add(new(){Width=new(12)});
        middle.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        middle.RowDefinitions.Add(new(){Height=GridLength.Auto});
        middle.RowDefinitions.Add(new(){Height=GridLength.Auto});
        middle.Children.Add(activity);middle.Children.Add(calendar);
        System.Windows.Controls.Grid.SetColumn(calendar,2);
        void Reflow()
        {
            bool narrow=middle.ActualWidth is >0 and <680;
            System.Windows.Controls.Grid.SetColumnSpan(activity,narrow?3:1);
            System.Windows.Controls.Grid.SetColumn(calendar,narrow?0:2);
            System.Windows.Controls.Grid.SetColumnSpan(calendar,narrow?3:1);
            System.Windows.Controls.Grid.SetRow(calendar,narrow?1:0);
            calendar.Margin=narrow?new(0,12,0,0):new(0);
        }
        middle.SizeChanged+=(_,_)=>Reflow();pageBody.Children.Add(middle);
        var archive=Act("Весь дневник  →",()=>OpenHistory(null));
        var heading=SectionHeading("Последние занятия",archive);heading.Margin=new(0,16,0,5);pageBody.Children.Add(heading);
        if(visible.Count==0)
            pageBody.Children.Add(Text("В журнале пока нет видимых занятий.",14,"Muted"));
        foreach(var workout in visible.Take(5))pageBody.Children.Add(RecentSession(workout));
        Body.Content=Scroll(pageBody);
        Status.Text="В дневнике  "+CountText(completed.Count,"тренировка","тренировки","тренировок");
    }

    Border WorkoutBanner(Row? active,Row? next,Row? recent)
    {
        var hero=new Grid{MinHeight=160,ClipToBounds=true};
        var art=new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/Assets/strength-header.jpg")))
            {Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Right,AlignmentY=AlignmentY.Center};
        hero.Background=art;
        var shade=new LinearGradientBrush{StartPoint=new(0,0.5),EndPoint=new(1,0.5)};
        shade.GradientStops.Add(new(Color.FromArgb(245,17,21,18),0));
        shade.GradientStops.Add(new(Color.FromArgb(220,17,21,18),.40));
        shade.GradientStops.Add(new(Color.FromArgb(0,17,21,18),.77));
        var overlay=new Border{Background=shade};hero.Children.Add(overlay);
        var copy=new StackPanel{Margin=new(22,16,20,16),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        bool paused=active?["paused_at"]!=null;
        var label=Text(paused?"Тренировка на паузе":active!=null?"Тренировка в процессе":next!=null?"Следующая по плану":"Сегодня, "+DateTime.Today.ToString("d MMMM",Russian),13);
        label.Foreground=new SolidColorBrush(Color.FromRgb(213,226,205));copy.Children.Add(label);
        var title=OneLine(active?.Str("title")??next?.Str("title")??"Свободная тренировка",29,"Ink",true);
        title.Foreground=Brushes.White;title.Margin=new(0,2,0,2);copy.Children.Add(title);
        string info=active!=null?CountText(active.Int("set_count"),"сохранённый подход","сохранённых подхода","сохранённых подходов"):
            next!=null?Date(next.Str("day")):recent!=null?"Последнее занятие  ·  "+Date(recent.Str("day")):"Упражнения можно выбрать по ходу занятия.";
        var detail=Text(info,13);detail.Foreground=Brushes.Gainsboro;copy.Children.Add(detail);
        var start=Act(paused?"Открыть тренировку  →":active!=null?"Продолжить тренировку  →":"Начать тренировку  →",async()=>
        {
            if(store.Active()==null){store.Start(next?.Str("id"));activeItem=null;}
            await ShowPage("Тренировка");
        },true);
        start.Background=new SolidColorBrush(Color.FromRgb(192,222,130));start.Foreground=new SolidColorBrush(Color.FromRgb(23,34,14));start.BorderThickness=new(0);
        start.Margin=new(0,12,0,0);start.HorizontalAlignment=HorizontalAlignment.Left;
        var bannerActions=Bar(start);
        if(active==null&&next!=null)
        {
            var preview=PreviewButton(next);preview.Margin=new(8,12,0,0);bannerActions.Children.Add(preview);
        }
        copy.Children.Add(bannerActions);
        hero.SizeChanged+=(_,_)=>title.MaxWidth=Math.Max(200,hero.ActualWidth*.67);
        hero.Children.Add(copy);
        var box=new Border{CornerRadius=new(9),Child=hero};
        box.SizeChanged+=(_,_)=>hero.Clip=new RectangleGeometry(new Rect(0,0,box.ActualWidth,box.ActualHeight),9,9);
        return box;
    }
    FrameworkElement ActivitySummary(List<Row> records,Action redraw)
    {
        var dates=records.Where(r=>r.Str("day").Length>0).ToLookup(r=>r.Str("day"));
        var labels=Bar();
        foreach(int n in new[]{7,30,90})
        {
            var b=Button(n.ToString(),()=>{overviewDays=n;redraw();});b.Padding=new(8,2,8,2);b.MinHeight=25;b.Margin=new(2,0,0,0);
            b.ToolTip="Последние "+n+" дней";if(n==overviewDays){b.SetResourceReference(BackgroundProperty,"Sel");b.SetResourceReference(ForegroundProperty,"Accent");}
            labels.Children.Add(b);
        }
        var first=DateTime.Today.AddDays(1-overviewDays);
        var days=Enumerable.Range(0,overviewDays).Select(i=>first.AddDays(i)).ToArray();
        int CountSets(DateTime d)=>dates[d.ToString("yyyy-MM-dd")].Sum(r=>r.Int("set_count"));
        var p=Stack(SectionHeading("Активность",labels));var stats=new StackPanel{Orientation=Orientation.Horizontal};
        void Stat(int n,string label)
        {
            var cell=Stack(Text(n.ToString(),34,"Ink",true),Text(label,12,"Muted"));
            cell.Margin=new(0,0,30,0);stats.Children.Add(cell);
        }
        Stat(days.Sum(d=>dates[d.ToString("yyyy-MM-dd")].Count()),"Тренировки");Stat(days.Sum(CountSets),"Подходы");
        p.Children.Add(stats);var bars=new UniformGrid{Rows=1,Height=63,Margin=new(0,15,0,5)};
        double max=Math.Max(1,days.Max(CountSets));
        foreach(var day in days)
        {
            int n=CountSets(day);var host=new Grid{Background=Brushes.Transparent,ToolTip=day.ToString("d MMMM",Russian)+" · "+CountText(n,"подход","подхода","подходов")};
            var bar=new Border{Height=n==0?2:Math.Max(3,60*n/max),Margin=new(1,0,1,0),VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new(2,2,0,0)};
            bar.SetResourceReference(Border.BackgroundProperty,n>0?"Accent":"Edge");host.Children.Add(bar);bars.Children.Add(host);
        }
        p.Children.Add(bars);var axis=new DockPanel();var end=Text("Сегодня",11,"Muted");DockPanel.SetDock(end,Dock.Right);axis.Children.Add(end);
        axis.Children.Add(Text(first.ToString("d MMMM",Russian),11,"Muted"));p.Children.Add(axis);return p;
    }
    FrameworkElement ActivityCalendar(List<Row> records,Action redraw)
    {
        var byDay=records.Where(r=>r.Str("day").Length>0).ToLookup(r=>r.Str("day"));
        var recent=records.FirstOrDefault(r=>r.Str("day").Length>0);
        var initial=recent!=null && DateTime.TryParse(recent.Str("day"),out var dt)?dt:DateTime.Today;
        var month=calendarMonth??new DateTime(initial.Year,initial.Month,1);
        var arrows=Bar();foreach(int offset in new[]{-1,1})
        {
            var btn=Button(offset<0?"‹":"›",()=>{calendarMonth=month.AddMonths(offset);redraw();});
            btn.ToolTip=offset<0?"Предыдущий месяц":"Следующий месяц";btn.Padding=new(7,0,7,0);btn.MinHeight=24;btn.Margin=new(2,0,0,0);arrows.Children.Add(btn);
        }
        var p=Stack(SectionHeading(MonthName(month),arrows));
        var days=new UniformGrid{Columns=7};
        foreach(string name in new[]{"Пн","Вт","Ср","Чт","Пт","Сб","Вс"}){var t=Text(name,11,"Muted");t.HorizontalAlignment=HorizontalAlignment.Center;days.Children.Add(t);}
        int lead=((int)month.DayOfWeek+6)%7;for(int i=0;i<lead;i++)days.Children.Add(new Border());
        for(int i=1;i<=DateTime.DaysInMonth(month.Year,month.Month);i++)
        {
            DateTime day=month.AddDays(i-1);string iso=day.ToString("yyyy-MM-dd");
            int count=byDay[iso].Count();
            if(count>0)
            {
                var b=Act(i.ToString(),()=>OpenHistory(null,iso));b.MinHeight=23;b.Padding=new(1,0,1,0);b.Margin=new(2,1,2,1);b.BorderThickness=new(0);
                b.SetResourceReference(BackgroundProperty,"Sel");b.SetResourceReference(ForegroundProperty,"Accent");b.FontWeight=FontWeights.SemiBold;
                b.ToolTip=day.ToString("d MMMM",Russian)+" · "+CountText(count,"занятие","занятия","занятий");days.Children.Add(b);
            }
            else{var t=Text(i.ToString(),13,"Muted");t.MinHeight=23;t.Margin=new(0,1,0,1);t.TextAlignment=TextAlignment.Center;days.Children.Add(t);}
        }
        p.Children.Add(days);return p;
    }
    Button RecentSession(Row workout)
    {
        var row=new DockPanel();
        var date=Text(Date(workout.Str("day")),13,"Muted");date.Width=95;DockPanel.SetDock(date,Dock.Left);row.Children.Add(date);
        int n=workout.Int("set_count");var count=Text(CountText(n,"подход","подхода","подходов")+"    ›",13,"Muted");DockPanel.SetDock(count,Dock.Right);row.Children.Add(count);
        row.Children.Add(OneLine(SessionName(workout),14,"Ink",true));
        var b=Act(SessionName(workout),()=>OpenHistory(workout.Str("id")));
        b.Content=row;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new(12,9,12,9);b.Margin=new(0,0,0,3);
        b.SetResourceReference(BackgroundProperty,"Panel");return b;
    }
}
