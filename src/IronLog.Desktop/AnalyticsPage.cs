using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IronLog.Core;
using static IronLog.Desktop.Ui;
namespace IronLog.Desktop;

public partial class MainWindow
{
    bool analyticsFiltersOpen;
    Filter analyticsFilter=new();string analyticsMetric="Подходы",bodyKind="Вес тела";
    static readonly string[] ChartNames=["Подходы","Максимальный рабочий вес","Повторы при весе","Тоннаж","Расчётный 1ПМ","Частота по неделям",
        "Средний RIR","Персональные рекорды","Недельный тоннаж","Месячный тоннаж","План и факт","Физические параметры"];
    async Task AnalyticsPage()
    {
        var f=analyticsFilter;var exercises=store.Exercises(true);var plans=store.Plans();
        var dates=Bar();TextBox from=Box(f.From??""),to=Box(f.To??""),load=Box(f.AtWeight?.ToString()??"");
        StackPanel FieldIn(WrapPanel bar,string label,FrameworkElement child,double width)
        {var box=new StackPanel{Width=width,Margin=new(0,0,9,4)};Field(box,label,child);bar.Children.Add(box);return box;}
        var exp=Options(new[]{new Option("","Все упражнения")}.Concat(exercises.Select(r=>new Option(r.Str("id"),r.Str("name")))),f.Exercise??"");
        var mus=Options(new[]{new Option("","Все группы")}.Concat(exercises.Select(r=>r.Str("muscle")).Where(m=>m.Length>0).Distinct().Order().Select(m=>new Option(m,m))),f.Muscle??"");
        var plan=Options(new[]{new Option("","Все планы")}.Concat(plans.Select(r=>new Option(r.Str("id"),r.Str("title")))),f.Plan??"");
        FieldIn(dates,"С (ГГГГ-ММ-ДД)",from,112);FieldIn(dates,"По (ГГГГ-ММ-ДД)",to,112);FieldIn(dates,"Мышцы",mus,147);FieldIn(dates,"План",plan,135);
        var warm=new CheckBox{Content="С разминкой",IsChecked=f.Warmups,Margin=new(0,22,10,0)};var controls=Bar();ComboBox? variant=null;
        var metric=Combo(ChartNames,analyticsMetric);var kind=Combo(Store.Measures.Keys.ToArray(),bodyKind);
        FieldIn(controls,"Показатель",metric,188);FieldIn(controls,"Упражнение",exp,205);
        var loadField=FieldIn(controls,"Вес для повторов, кг",load,124);
        var bodyField=FieldIn(controls,"Параметр тела",kind,143);
        dates.Children.Add(warm);
        void MetricFields()
        {
            loadField.Visibility=Equals(metric.SelectedItem,"Повторы при весе")?Visibility.Visible:Visibility.Collapsed;
            bodyField.Visibility=Equals(metric.SelectedItem,"Физические параметры")?Visibility.Visible:Visibility.Collapsed;
        }
        metric.SelectionChanged+=(_,_)=>MetricFields();MetricFields();
        async Task Apply()
        {
            string? DayOf(TextBox t)=>string.IsNullOrWhiteSpace(t.Text)?null:Format.IsoDay(t.Text.Trim());
            string? IdOf(ComboBox c)=>Pick(c) is {Length:>0} s?s:null;
            string? a=DayOf(from),b=DayOf(to);if(a!=null&&b!=null&&string.CompareOrdinal(a,b)>0)throw new InvalidDataException("Проверьте начало и конец периода.");
            analyticsFilter=new(a,b,IdOf(exp),IdOf(mus),IdOf(plan),warm.IsChecked==true,loadField.Visibility==Visibility.Visible?Number(load):f.AtWeight,variant==null||IdOf(exp)!=f.Exercise?null:IdOf(variant));
            analyticsMetric=metric.SelectedItem!.ToString()!;bodyKind=kind.SelectedItem!.ToString()!;await ShowPage("Аналитика");
        }
        var apply=Act("Применить",Apply,true);apply.VerticalAlignment=VerticalAlignment.Bottom;controls.Children.Add(apply);
        var tuple=await Task.Run(()=>(store.Analyze(f),store.Measurements()));var s=tuple.Item1;
        var days=analyticsMetric=="План и факт"?s.Days:s.Days.Where(day=>day.Sessions>0).ToList();
        if(f.Exercise!=null && s.Variants.Length>1)
        {
            string Caption(string value){var parts=value.Split('/');return (BasisOptions.FirstOrDefault(x=>x.Id==parts[0])?.Name??parts[0])+
                (parts[1].Length>0?" × "+parts[1]:"")+" · "+(RepOptions.FirstOrDefault(x=>x.Id==parts[2])?.Name??parts[2]);}
            variant=Options(new[]{new Option("","Все варианты")}.Concat(s.Variants.Select(v=>new Option(v,Caption(v)))),f.Variant??"");
            FieldIn(dates,"Вариант учёта нагрузки",variant,230);
        }
        ActionButton("Карта мышц",()=>Done(()=>MuscleMap(s.Muscles)));
        string formatUnit=analyticsMetric switch{"Тоннаж" or "Недельный тоннаж" or "Месячный тоннаж" or "Максимальный рабочий вес" or "Расчётный 1ПМ"=>"кг","Средний RIR"=>"RIR","Физические параметры"=>Store.Measures[bodyKind].Unit,"Повторы при весе"=>"повт.","Частота по неделям"=>"трен.","Персональные рекорды"=>"рек.","План и факт" or "Подходы"=>"подх.",_=>""};
        List<PointValue> pts;
        if(analyticsMetric=="Физические параметры")pts=tuple.Item2.Where(x=>x.Str("kind")==bodyKind && (f.From==null||string.CompareOrdinal(x.Str("day"),f.From)>=0)
            &&(f.To==null||string.CompareOrdinal(x.Str("day"),f.To)<=0)).OrderBy(x=>x.Str("day")).Select(x=>new PointValue(x.Str("day"),x.Num("value"))).ToList();
        else if(analyticsMetric is "Недельный тоннаж" or "Месячный тоннаж" or "Частота по неделям")
            pts=days.GroupBy(d=>analyticsMetric=="Месячный тоннаж"?d.Day[..7]+"-01":Metrics.Week(d.Day)).Select(g=>new PointValue(g.Key,
                analyticsMetric=="Частота по неделям"?g.Sum(d=>d.Sessions):g.Any(d=>d.Volume.HasValue)?g.Sum(d=>d.Volume):null)).ToList();
        else pts=days.Select(d=>new PointValue(d.Day,analyticsMetric=="План и факт"&&d.Sessions==0?null:analyticsMetric switch
        {"Максимальный рабочий вес"=>d.MaxWeight,"Повторы при весе"=>d.MaxReps,"Тоннаж"=>d.Volume,"Расчётный 1ПМ"=>d.Estimate,
         "Средний RIR"=>d.Rir,"Персональные рекорды"=>d.Records,_=>d.Sets},analyticsMetric=="План и факт"?d.Target:null)).ToList();
        var chart=new TrendChart{Unit=formatUnit,MinHeight=140};chart.Set(pts);
        string label=analyticsMetric=="Физические параметры"?bodyKind:analyticsMetric;
        var section=Stack(Sub(label));string hint=analyticsMetric switch
        {"Максимальный рабочий вес" or "Расчётный 1ПМ" when f.Exercise==null=>"Выберите упражнение и нажмите «Применить».",
         "Повторы при весе" when f.Exercise==null||f.AtWeight==null=>"Выберите упражнение и укажите вес.",
         "Максимальный рабочий вес" or "Повторы при весе" or "Расчётный 1ПМ" when s.Variants.Length>1&&f.Variant==null=>"У этого упражнения несколько вариантов учёта. Выберите один вариант для графика веса.",
         "Расчётный 1ПМ"=>"Приблизительная оценка по подходам с 1–10 повторениями.",
         "План и факт"=>"Сплошная линия — выполненные подходы, пунктир — назначенные.",_=>""};
        if(hint.Length>0)section.Children.Add(Text(hint,13,"Muted"));
        var latest=pts.LastOrDefault(point=>point.Value.HasValue);
        var chartHeader=new DockPanel();
        if(latest!=null)
        {
            var value=Stack(Text(F(latest.Value)+" "+formatUnit,26,"Accent",true),Text(Date(latest.Day),12,"Muted"));
            value.Margin=new(12,0,0,7);DockPanel.SetDock(value,Dock.Right);chartHeader.Children.Add(value);
        }
        chartHeader.Children.Add(section);
        var pane=Below(chartHeader,chart);var chartBox=Card(pane);
        var filters=new Expander{Header="Период и дополнительные фильтры",Content=dates,IsExpanded=analyticsFiltersOpen};
        filters.Expanded+=(_,_)=>analyticsFiltersOpen=true;filters.Collapsed+=(_,_)=>analyticsFiltersOpen=false;
        var presets=Bar();
        foreach(int length in new[]{30,90,0})
        {
            presets.Children.Add(Act(length==0?"Вся история":length+" дней",async()=>
            {
                from.Text=length==0?"":DateTime.Today.AddDays(1-length).ToString("yyyy-MM-dd");
                to.Text=length==0?"":Format.Today;
                await Apply();
            }));
        }
        dates.Children.Add(presets);
        var toolbar=Card(Stack(controls,filters),10);toolbar.Margin=new(0,0,0,12);
        string period=(f.From==null&&f.To==null)?"Вся история":(f.From==null?"С начала дневника":"С "+Date(f.From))+(f.To==null?" по сегодня":" по "+Date(f.To));
        var summary=Text(period+"   ·   "+CountText(days.Sum(d=>d.Sessions),"тренировка","тренировки","тренировок"),13,"Muted");summary.Margin=new(0,0,0,8);section.Children.Add(summary);
        Body.Content=Below(toolbar,chartBox);
        Status.Text=$"Тренировок за период — {days.Sum(d=>d.Sessions)}. Подходов без расчёта внешнего тоннажа — {s.UnknownVolume}.";
    }
    void MuscleMap(List<MuscleStats> stats)
    {
        var f=new Form(this,"Нагрузка мышечных групп",760,590);var groups=stats.ToDictionary(s=>s.Muscle,StringComparer.OrdinalIgnoreCase);
        var info=Text("Выберите область фигуры или строку таблицы.",14,"Muted");var figures=new WrapPanel();
        void Select(string muscle)
        {groups.TryGetValue(muscle,out var g);info.Text=$"{muscle}   ·   Прямых подходов — {g?.Direct??0}   ·   Косвенных — {g?.Indirect??0}";}
        foreach(bool back in new[]{false,true})
        {
            var c=new Canvas{Width=118,Height=223};var frame=Stack(Text(back?"Сзади":"Спереди",12,"Muted",true),c);frame.Margin=new(5,0,5,0);figures.Children.Add(frame);
            void Shape(string geo,string? m)
            {
                Brush fill=Brush("Panel2");if(m!=null&&groups.TryGetValue(m,out var g)&&g.Direct+g.Indirect>0)fill=Brush("Accent");
                var shape=new System.Windows.Shapes.Path{Data=Geometry.Parse(geo),Fill=fill,Stroke=Brush("Edge"),StrokeThickness=1.3,Opacity=m==null?1:.8};
                if(m!=null){shape.Cursor=System.Windows.Input.Cursors.Hand;shape.ToolTip=m;shape.MouseLeftButtonUp+=(_,_)=>Select(m);}
                c.Children.Add(shape);
            }
            Shape("M48,9 Q58,-1 68,9 L66,25 Q59,35 51,25 Z",null);
            Shape("M50,30 L66,30 70,36 83,40 91,53 99,82 105,109 97,113 87,86 78,66 76,100 81,115 76,165 70,214 61,214 60,163 58,135 55,163 53,214 44,214 39,164 34,115 41,99 39,66 31,87 20,113 12,109 19,81 29,52 35,41 48,35 Z",null);
            Shape("M35,42 Q41,37 48,37 L44,49 34,59 29,56 Z M73,38 Q80,38 86,47 L89,56 82,61 75,49 Z","Плечи");
            Shape("M31,60 L39,53 37,73 29,86 22,82 Z M79,53 L86,61 95,83 88,86 80,72 Z",back?"Трицепс":"Бицепс");
            Shape("M21,84 L28,88 18,108 14,108 Z M90,88 L96,84 102,108 98,108 Z","Предплечья");
            if(back)
            {
                Shape("M47,37 L58,32 72,38 72,45 59,59 45,45 Z","Трапеция");
                Shape("M43,49 L58,62 74,49 72,75 65,92 53,92 45,75 Z","Спина");
                Shape("M42,99 Q58,90 75,99 L78,113 69,126 59,119 48,127 38,113 Z","Ягодицы");
                Shape("M39,122 L48,130 56,123 52,156 43,160 Z M61,123 L70,130 77,122 73,160 64,156 Z","Задняя поверхность бедра");
            }
            else
            {
                Shape("M45,44 Q53,39 58,44 L57,63 44,66 40,57 Z M60,44 Q68,39 75,44 L77,57 72,66 60,63 Z","Грудь");
                Shape("M47,69 L70,69 68,88 60,99 51,89 Z","Пресс");
                Shape("M38,111 L55,124 51,157 43,164 37,139 Z M63,124 L79,111 79,139 72,164 65,157 Z","Квадрицепс");
            }
            Shape("M42,169 L51,164 51,181 46,201 Z M64,165 L73,169 69,201 64,183 Z","Икры");
        }
        var table=Ui.Grid(stats,("Группа","Muscle",-1),("Прямые","Direct",68),("Косвенные","Indirect",83));table.SelectionChanged+=(_,_)=>{if(table.SelectedItem is MuscleStats s)Select(s.Muscle);};
        var top=Stack(info);top.Margin=new(0,5,0,12);f.Ask(null,"Закрыть",Below(top,Split(figures,table,.9,1.3)));
    }
}
