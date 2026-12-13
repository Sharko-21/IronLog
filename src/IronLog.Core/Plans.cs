using System.Text.Json;
using Json.Schema;

namespace IronLog.Core;

public sealed record Period(string Start,string End);
public sealed record Target
{
    public string ExerciseId {get;init;}="";
    public int Sets {get;init;}=3;
    public int RepsMin {get;init;}=8;
    public int RepsMax {get;init;}=12;
    public double? WeightKg {get;init;}
    public string WeightBasis {get;init;}="unknown";
    public int? Implements {get;init;}
    public string RepBasis {get;init;}="unknown";
    public double? TargetRir {get;init;}
    public int RestSeconds {get;init;}=90;
    public int WarmupSets {get;init;}
    public string Notes {get;init;}="";
    public string Superset {get;init;}="";
    public string[] Alternatives {get;init;}=[];
}
public sealed record Assignment
{
    public string WorkoutId {get;init;}=Format.Id();
    public string Date {get;init;}=Format.Today;
    public string Title {get;init;}="Тренировка";
    public string Goal {get;init;}="";
    public string Notes {get;init;}="";
    public Target[] Exercises {get;init;}=[];
}
public sealed record Plan
{
    public int SchemaVersion {get;init;}=1;
    public string PlanId {get;init;}=Format.Id();
    public int Revision {get;init;}=1;
    public string Title {get;init;}="Мой план";
    public string CreatedBy {get;init;}="IronLog";
    public string? SourceSnapshotId {get;init;}
    public Period Period {get;init;}=new(Format.Today,Format.Today);
    public string[] Goals {get;init;}=[];
    public Assignment[] Workouts {get;init;}=[];
}
public sealed record PlanPreview(Plan Plan,string Json,int NewDays,int ChangedDays,int RemovedDays,List<string> Warnings,List<string> Changes);
public sealed partial class Store
{
    static readonly Lazy<JsonSchema> PlanSchema=new(()=>JsonSchema.FromText(Format.Asset("workout-plan.schema.json")));
    public static Plan Example(string? day=null)
    {
        day??=Format.Today;
        return new(){Title="Моя тренировка",Period=new(day,day),Workouts=[new(){Title="Силовая тренировка",Date=day,
            Exercises=[new(){ExerciseId="dumbbell_flat_bench_press",Sets=2,RepsMin=8,RepsMax=12,WeightBasis="per_implement",Implements=2}]}]};
    }
    static Plan DecodePlan(string raw)
    {
        if(raw.Length>2_000_000) throw new InvalidDataException("Предел размера плана — 2 миллиона символов.");
        using var parsed=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=32,AllowDuplicateProperties=false});
        if(!PlanSchema.Value.Evaluate(parsed.RootElement).IsValid)
            throw new InvalidDataException("Структура плана не соответствует workout-plan.schema.json. Проверьте поля, типы и диапазоны значений.");
        return JsonSerializer.Deserialize<Plan>(raw,Format.Json)??throw new InvalidDataException("Пустой план.");
    }
    public PlanPreview PreviewPlan(string json)
    {
        var p=DecodePlan(json);return Read(d=>InspectPlan(d,p));
    }
    static PlanPreview InspectPlan(Db d,Plan p)
    {
        Format.IsoDay(p.Period.Start);Format.IsoDay(p.Period.End);
        if(string.CompareOrdinal(p.Period.Start,p.Period.End)>0) throw new InvalidDataException("Начало периода позже окончания.");
        int rev=Convert.ToInt32(d.Scalar("SELECT current_revision FROM plans WHERE id=@p0",p.PlanId));
        if(p.Revision!=rev+1) throw new InvalidDataException($"Ожидается редакция {rev+1}. Эта редакция уже импортирована или пропущена предыдущая.");
        var ids=d.Rows("SELECT id FROM exercises WHERE archived=0").Select(r=>r.Str("id")).ToHashSet();
        var seen=new HashSet<string>();var warnings=new List<string>();var changes=new List<string>();
        if(p.SourceSnapshotId!=null && p.SourceSnapshotId!=d.Scalar("SELECT value FROM settings WHERE key='last_snapshot'") as string)
            warnings.Add("План ссылается на снимок, отличный от последнего экспорта этой базы.");
        var old=d.Rows("SELECT external_id,data FROM schedule WHERE plan_id=@p0 AND revision=@p1",p.PlanId,rev)
            .ToDictionary(r=>r.Str("external_id"),r=>r.Str("data"));
        int added=0,changed=0;
        var occupied=d.Rows("""
            SELECT DISTINCT s.day FROM schedule s JOIN plans p ON p.id=s.plan_id AND p.current_revision=s.revision
            WHERE p.archived=0 AND p.id<>@p0
            """,p.PlanId).Select(r=>r.Str("day")).ToHashSet();
        foreach(var w in p.Workouts)
        {
            Format.IsoDay(w.Date);
            if(string.CompareOrdinal(w.Date,p.Period.Start)<0 || string.CompareOrdinal(w.Date,p.Period.End)>0)
                throw new InvalidDataException("Дата за пределами периода плана. "+w.Date);
            if(!seen.Add(w.WorkoutId)) throw new InvalidDataException("Повтор workout_id в плане.");
            if(occupied.Contains(w.Date)) warnings.Add(w.Date+" — на этот день уже есть занятие в другом плане.");
            foreach(var e in w.Exercises)
            {
                if(!ids.Contains(e.ExerciseId) || e.Alternatives.Any(a=>!ids.Contains(a)))
                    throw new InvalidDataException("Неизвестное или архивное упражнение в "+w.Title+". Проверьте exercise_id и alternatives. "+e.ExerciseId);
                if(e.RepsMin>e.RepsMax) throw new InvalidDataException("Нижняя граница повторов выше верхней. "+e.ExerciseId);
            }
            if(!old.TryGetValue(w.WorkoutId,out var previous)) added++;
            else if(previous!=JsonSerializer.Serialize(w,Format.Json))
            {
                changed++;
                var before=JsonSerializer.Deserialize<Assignment>(previous,Format.Json)!;
                changes.Add($"{before.Date} {before.Title} → {w.Date} {w.Title}. Упражнений {before.Exercises.Length} → {w.Exercises.Length}, рабочих подходов {before.Exercises.Sum(x=>x.Sets)} → {w.Exercises.Sum(x=>x.Sets)}.");
                for(int pos=0;pos<Math.Max(before.Exercises.Length,w.Exercises.Length);pos++)
                {
                    var a=before.Exercises.ElementAtOrDefault(pos);var b=w.Exercises.ElementAtOrDefault(pos);
                    if(JsonSerializer.Serialize(a,Format.Json)==JsonSerializer.Serialize(b,Format.Json))continue;
                    string Describe(Target? t)=>t==null?"—":$"{t.ExerciseId}, {t.Sets} × {t.RepsMin}–{t.RepsMax}, {t.WeightKg?.ToString()??"—"} кг, RIR {t.TargetRir?.ToString()??"—"}, отдых {t.RestSeconds} с, разминка {t.WarmupSets}";
                    changes.Add($"Позиция {pos+1}. {Describe(a)} → {Describe(b)}");
                }
            }
        }
        foreach(var missing in old.Where(x=>!seen.Contains(x.Key))){var w=JsonSerializer.Deserialize<Assignment>(missing.Value,Format.Json)!;changes.Add("Снято назначение "+w.Date+" · "+w.Title);}
        var canonical=JsonSerializer.Serialize(p,Format.Json);
        return new(p,canonical,added,changed,old.Keys.Count(k=>!seen.Contains(k)),warnings.Distinct().ToList(),changes);
    }
    public void AcceptPlan(string raw)
    {
        var p=DecodePlan(raw);
        Write(d=>
        {
            var preview=InspectPlan(d,p);
            d.Exec("INSERT INTO plans VALUES(@p0,@p1,0) ON CONFLICT(id) DO UPDATE SET current_revision=excluded.current_revision,archived=0",p.PlanId,p.Revision);
            d.Exec("INSERT INTO plan_versions VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",p.PlanId,p.Revision,p.Title,preview.Json,Format.Hash(preview.Json),Format.Utc());
            foreach(var w in p.Workouts) d.Exec("INSERT INTO schedule VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                Format.Id(),p.PlanId,p.Revision,w.WorkoutId,w.Date,w.Title,JsonSerializer.Serialize(w,Format.Json));
            return true;
        });
    }
    public List<Row> Plans() => Read(d=>d.Rows("""
        SELECT p.id,p.archived,p.current_revision,v.title,v.data FROM plans p JOIN plan_versions v
        ON p.id=v.plan_id AND p.current_revision=v.revision ORDER BY p.archived,v.created DESC
        """));
    public List<Row> Versions(string id)=>Read(d=>d.Rows("SELECT revision,created,title,data FROM plan_versions WHERE plan_id=@p0 ORDER BY revision DESC",id));
    public bool WasAccepted(string json)
    {
        var p=DecodePlan(json);var digest=Format.Hash(JsonSerializer.Serialize(p,Format.Json));
        return Read(d=>d.Scalar("SELECT 1 FROM plan_versions WHERE plan_id=@p0 AND revision=@p1 AND digest=@p2",p.PlanId,p.Revision,digest)!=null);
    }
    public void ArchivePlan(string id,bool archive) => Write(d=>d.Exec("UPDATE plans SET archived=@p1 WHERE id=@p0",id,archive));
    internal const string ScheduleSql="""
        SELECT s.*,p.archived FROM schedule s JOIN plans p ON p.id=s.plan_id AND p.current_revision=s.revision
        WHERE p.archived=0 AND NOT EXISTS (SELECT 1 FROM workouts w JOIN schedule parent ON parent.id=w.schedule_id
        WHERE parent.plan_id=s.plan_id AND parent.external_id=s.external_id) ORDER BY s.day,s.rowid
        """;
    public List<Row> Schedule() => Read(d=>d.Rows(ScheduleSql));
    public void Reschedule(string id,string newDay)
    {
        Format.IsoDay(newDay);
        var s=Schedule().Single(x=>x.Str("id")==id);
        var plan=JsonSerializer.Deserialize<Plan>(Plans().Single(x=>x.Str("id")==s.Str("plan_id")).Str("data"),Format.Json)!;
        var days=plan.Workouts.Select(w=>w.WorkoutId==s.Str("external_id")?w with{Date=newDay}:w).ToArray();
        var updated=plan with{Revision=plan.Revision+1,Workouts=days,Period=new(
            new[]{plan.Period.Start,newDay}.Min(StringComparer.Ordinal)!,new[]{plan.Period.End,newDay}.Max(StringComparer.Ordinal)!)};
        AcceptPlan(JsonSerializer.Serialize(updated,Format.Json));
    }
}
