using System.Globalization;
using System.Text.Json;
namespace IronLog.Core;

public sealed record Filter(string? From=null,string? To=null,string? Exercise=null,string? Muscle=null,
    string? Plan=null,bool Warmups=false,double? AtWeight=null,string? Variant=null);
public sealed record DayStats(string Day,int Sessions,int Sets,double? Volume,double? MaxWeight,double? MaxReps,double? Rir,double? Estimate,int Records,int Target);
public sealed record MuscleStats(string Muscle,int Direct,int Indirect);
public sealed record Statistics(List<DayStats> Days,List<MuscleStats> Muscles,int UnknownVolume,string[] Variants);
public static class Metrics
{
    public static double? Volume(double? kg,int? reps,string basis,int? count,string repBasis)
    {
        if(kg==null || reps==null || repBasis=="unknown") return null;
        int? units=basis switch{"single_implement" or "external_total"=>1,"per_implement"=>count,_=>null};
        return units==null?null:kg*reps*units*(repBasis=="per_side"?2:1);
    }
    public static double? Estimate(double? kg,int? reps) => kg is >0 && reps is >=1 and <=10
        ? (reps==1?kg:kg*(1+reps/30.0)):null;
    public static string Week(string day)
    {
        var dt=DateTime.ParseExact(day,"yyyy-MM-dd",Format.Inv);
        return dt.AddDays(-(((int)dt.DayOfWeek+6)%7)).ToString("yyyy-MM-dd",Format.Inv);
    }
}
public sealed partial class Store
{
    internal const string FactsSql="""
        SELECT w.id AS workout_id,w.day,w.title,w.notes AS workout_notes,w.state,sc.plan_id,
        i.id AS item_id,i.exercise_id,i.label,i.notes AS item_notes,i.raw_result,i.duration_min,i.source_line,i.skipped,i.target,
        e.muscle,e.secondary,s.id AS set_id,s.pos,s.weight,s.reps,s.rir,s.warmup,s.basis,s.implements,s.rep_basis,s.classified
        FROM workouts w LEFT JOIN schedule sc ON sc.id=w.schedule_id LEFT JOIN items i ON i.workout_id=w.id
        LEFT JOIN exercises e ON e.id=i.exercise_id LEFT JOIN sets s ON s.item_id=i.id
        ORDER BY w.day,w.rowid,i.pos,s.pos
        """;
    public Statistics Analyze(Filter f) => Read(d=>
    {
        bool DateOk(string day)=>day.Length!=0 && (f.From==null || string.CompareOrdinal(day,f.From)>=0)
            && (f.To==null || string.CompareOrdinal(day,f.To)<=0);
        bool ExerciseOk(string id,string muscle)=>(f.Exercise==null || f.Exercise==id) && (f.Muscle==null || f.Muscle==muscle);
        var all=d.Rows(FactsSql).Where(r=>r.Str("state")!="active" && ExerciseOk(r.Str("exercise_id"),r.Str("muscle"))
            && (f.Plan==null || r.Str("plan_id")==f.Plan) && (f.Warmups || r.Int("warmup")==0)).ToList();
        static string Variant(Row r)=>r.Str("basis")+"/"+r.Str("implements")+"/"+r.Str("rep_basis");
        var variants=all.Where(r=>r["set_id"]!=null && DateOk(r.Str("day"))).Select(Variant).Distinct().Order().ToArray();
        if(f.Variant!=null)all=all.Where(r=>Variant(r)==f.Variant).ToList();
        var facts=all.Where(r=>DateOk(r.Str("day"))).ToList();
        var sets=facts.Where(r=>r["set_id"]!=null).ToList();
        double? Vol(Row r)=>Metrics.Volume(r.Num("weight"),(int?)r.Num("reps"),r.Str("basis"),(int?)r.Num("implements"),r.Str("rep_basis"));
        var best=new Dictionary<(string,string,string,int),double>();var records=new Dictionary<string,int>();
        foreach(var g in all.Where(r=>r["day"]!=null && r["exercise_id"]!=null && r.Num("weight")>0 && r.Num("reps")>0).GroupBy(r=>r.Str("day")).OrderBy(g=>g.Key))
            foreach(var e in g.GroupBy(r=>(r.Str("exercise_id"),r.Str("basis"),r.Str("rep_basis"),r.Int("implements"))))
            {
                double weight=e.Max(r=>r.Num("weight")!.Value);
                if(best.TryGetValue(e.Key,out double past) && weight>past) records[g.Key]=records.GetValueOrDefault(g.Key)+1;
                best[e.Key]=Math.Max(past,weight);
            }
        var muscleById=d.Rows("SELECT id,muscle FROM exercises").ToDictionary(r=>r.Str("id"),r=>r.Str("muscle"));
        var planned=new Dictionary<string,int>();
        var scheduled=d.Rows(ScheduleSql);
        scheduled.AddRange(d.Rows("SELECT s.* FROM schedule s JOIN workouts w ON w.schedule_id=s.id"));
        foreach(var s in scheduled.Where(s=>DateOk(s.Str("day")) && (f.Plan==null || s.Str("plan_id")==f.Plan)))
        {
            var a=JsonSerializer.Deserialize<Assignment>(s.Str("data"),Format.Json)!;
            int n=a.Exercises.Where(e=>ExerciseOk(e.ExerciseId,muscleById.GetValueOrDefault(e.ExerciseId,"")))
                .Sum(e=>e.Sets+(f.Warmups?e.WarmupSets:0));
            if(n>0) planned[a.Date]=planned.GetValueOrDefault(a.Date)+n;
        }
        var byDay=facts.ToLookup(r=>r.Str("day"));
        var days=new List<DayStats>();
        foreach(string day in byDay.Select(g=>g.Key).Union(planned.Keys).Order(StringComparer.Ordinal))
        {
            var g=byDay[day];var actual=g.Where(r=>r["set_id"]!=null).ToList();
            var volume=actual.Select(Vol).Where(v=>v.HasValue).ToList();
            bool compatible=variants.Length<=1 || f.Variant!=null;
            var measured=actual.Where(r=>r.Num("reps")>0).ToArray();
            days.Add(new(day,g.Select(r=>r.Str("workout_id")).Distinct().Count(),actual.Count,
                volume.Count==0?null:volume.Sum(),f.Exercise!=null && compatible?measured.Max(r=>r.Num("weight")):null,
                f.Exercise!=null && f.AtWeight!=null && compatible?actual.Where(r=>r.Num("weight")==f.AtWeight).Max(r=>r.Num("reps")):null,
                actual.Average(r=>r.Num("rir")),f.Exercise!=null && compatible?measured.Max(r=>Metrics.Estimate(r.Num("weight"),(int?)r.Num("reps"))):null,
                records.GetValueOrDefault(day),planned.GetValueOrDefault(day)));
        }
        var muscles=new Dictionary<string,(int direct,int indirect)>();
        foreach(var r in sets)
        {
            var primary=r.Str("muscle");
            if(primary.Length>0){var p=muscles.GetValueOrDefault(primary);muscles[primary]=(p.direct+1,p.indirect);}
            foreach(var m in r.Str("secondary").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string key=char.ToUpper(m[0])+m[1..];var old=muscles.GetValueOrDefault(key);muscles[key]=(old.direct,old.indirect+1);
            }
        }
        return new Statistics(days,muscles.Select(k=>new MuscleStats(k.Key,k.Value.direct,k.Value.indirect)).OrderByDescending(x=>x.Direct).ToList(),
            sets.Count(r=>Vol(r)==null),variants);
    });
    public static readonly Dictionary<string,(string Unit,double Min,double Max)> Measures=new()
    {
        ["Вес тела"]=("кг",1,500),["Жир"]=("%",0,100),["Грудь"]=("см",1,300),["Талия"]=("см",1,300),
        ["Бёдра"]=("см",1,300),["Бицепс"]=("см",1,150),["Бедро"]=("см",1,180),["Сон"]=("ч",0,24),
        ["Самочувствие"]=("из 10",1,10),["Питание"]=("ккал",0,20000),["Белок"]=("г",0,1000)
    };
    public List<Row> Measurements()=>Read(d=>d.Rows("SELECT * FROM measurements ORDER BY day DESC,rowid DESC"));
    public void SaveMeasure(string? id,string day,string kind,double value,string note)
    {
        Format.IsoDay(day);
        if(!Measures.TryGetValue(kind,out var m) || !double.IsFinite(value) || value<m.Min || value>m.Max)
            throw new InvalidDataException("Проверьте значение измерения и единицы.");
        Write(d=>d.Exec("INSERT INTO measurements VALUES(@p0,@p1,@p2,@p3,@p4,@p5) ON CONFLICT(id) DO UPDATE SET day=excluded.day,kind=excluded.kind,value=excluded.value,unit=excluded.unit,notes=excluded.notes",
            id??Format.Id(),day,kind,value,m.Unit,note));
    }
    public void AddMedia(string? exercise,string? day,string path,string attribution)
    {
        if(day!=null) Format.IsoDay(day);
        var file=new FileInfo(path);var ext=file.Extension.ToLowerInvariant();
        if(file.Length==0 || file.Length>100_000_000 || ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".mp4"))
            throw new InvalidDataException("Выберите PNG, JPEG, GIF или MP4 до 100 МБ.");
        if(string.IsNullOrWhiteSpace(attribution)) throw new InvalidDataException("Укажите источник и право использования материала.");
        var bytes=File.ReadAllBytes(path);
        bool ok=ext switch{".png"=>bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}),
            ".jpg" or ".jpeg"=>bytes.AsSpan().StartsWith(new byte[]{255,216,255}),".gif"=>bytes.AsSpan().StartsWith("GIF8"u8),
            ".mp4"=>bytes.Length>=12 && bytes.AsSpan(4,4).SequenceEqual("ftyp"u8),_=>false};
        if(!ok) throw new InvalidDataException("Содержимое файла не соответствует его расширению.");
        Write(d=>d.Exec("INSERT INTO media VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",Format.Id(),exercise,day,file.Name,ext,attribution,bytes));
    }
    public List<Row> Media(string? exercise)=>Read(d=>d.Rows(
        "SELECT id,day,name,extension,attribution FROM media WHERE exercise_id IS @p0 ORDER BY rowid DESC",exercise));
    public byte[] MediaBytes(string id)=>Read(d=>(byte[])d.Scalar("SELECT data FROM media WHERE id=@p0",id)!);
}
