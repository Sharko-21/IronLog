using System.Text.Json;
namespace IronLog.Core;

public sealed partial class Store
{
    public string? Active() => Read(d=>d.Scalar("SELECT id FROM workouts WHERE state='active'") as string);
    public string Start(string? schedule=null,string title="Свободная тренировка") => Write(d=>
    {
        if(d.Scalar("SELECT id FROM workouts WHERE state='active'")!=null) throw new InvalidOperationException("Сначала завершите открытую тренировку.");
        Assignment? assignment=null;
        if(schedule!=null)
        {
            var row=d.Rows(ScheduleSql).SingleOrDefault(x=>x.Str("id")==schedule)
                ??throw new InvalidDataException("Назначение уже выполнено, перенесено или архивировано.");
            assignment=JsonSerializer.Deserialize<Assignment>(row.Str("data"),Format.Json);
        }
        var id=Format.Id();d.Exec("INSERT INTO workouts(id,day,title,state,schedule_id,started,notes) VALUES(@p0,@p1,@p2,'active',@p3,@p4,@p5)",
            id,Format.Today,assignment?.Title??title,schedule,Format.Utc(),assignment?.Notes??"");
        if(assignment!=null) foreach(var e in assignment.Exercises) AddItem(d,id,e.ExerciseId,e);
        return id;
    });
    static Row ActiveWorkout(Db d,string id) =>
        d.Rows("SELECT paused_at,rest_until FROM workouts WHERE id=@p0 AND state='active'",id).SingleOrDefault()
        ??throw new InvalidOperationException("Это занятие уже закрыто.");

    static void ResumeWorkout(Db d,string id,Row workout,DateTimeOffset now)
    {
        if(workout["paused_at"] is not string value)return;
        var pausedAt=DateTimeOffset.Parse(value,Format.Inv);
        var duration=TimeSpan.FromTicks(Math.Max(0,(now-pausedAt).Ticks));
        string? restUntil=null;
        if(DateTimeOffset.TryParse(workout.Str("rest_until"),out var end)&&end>pausedAt)
            restUntil=(end+duration).ToString("O");
        d.Exec("UPDATE workouts SET paused_at=NULL,paused_ticks=paused_ticks+@p1,rest_until=@p2 WHERE id=@p0",id,duration.Ticks,restUntil);
    }

    public void SetWorkoutPaused(string id,bool paused)=>Write(d=>
    {
        var workout=ActiveWorkout(d,id);
        var now=DateTimeOffset.UtcNow;
        if(paused)d.Exec("UPDATE workouts SET paused_at=@p1 WHERE id=@p0 AND paused_at IS NULL",id,now.ToString("O"));
        else ResumeWorkout(d,id,workout,now);
        return true;
    });

    public void CancelWorkout(string id)=>Write(d=>
    {
        if(d.Exec("DELETE FROM workouts WHERE id=@p0 AND state='active'",id)==0)
            throw new InvalidOperationException("Это занятие уже закрыто.");
        return true;
    });

    public void MoveWorkoutItem(string workout,string item,string anchor,bool after)=>Write(d=>
    {
        ActiveWorkout(d,workout);
        var order=d.Rows("SELECT id FROM items WHERE workout_id=@p0 ORDER BY pos",workout).Select(r=>r.Str("id")).ToList();
        if(!order.Contains(item)||!order.Contains(anchor))throw new InvalidDataException("Выберите упражнения из текущего занятия.");
        if(item==anchor)return false;
        int previous=order.IndexOf(item);
        order.RemoveAt(previous);
        int next=order.IndexOf(anchor)+(after?1:0);
        if(next==previous)return false;
        order.Insert(next,item);
        // Temporary positions free the unique (workout_id,pos) slots within this transaction.
        d.Exec("UPDATE items SET pos=-pos WHERE workout_id=@p0",workout);
        for(int i=0;i<order.Count;i++)d.Exec("UPDATE items SET pos=@p1 WHERE id=@p0",order[i],i+1);
        return true;
    });

    static string AddItem(Db d,string workout,string exercise,Target? target=null)
    {
        var name=d.Scalar("SELECT name FROM exercises WHERE id=@p0 AND archived=0",exercise) as string
            ??throw new InvalidDataException("Упражнение недоступно.");
        var id=Format.Id();
        d.Exec("""
            INSERT INTO items(id,workout_id,pos,exercise_id,label,target)
            SELECT @p0,@p1,COALESCE(MAX(pos),0)+1,@p2,@p3,@p4 FROM items WHERE workout_id=@p1
            """,id,workout,exercise,name,target==null?null:JsonSerializer.Serialize(target,Format.Json));
        return id;
    }
    public string AddItem(string workout,string exercise)=>Write(d=>AddItem(d,workout,exercise));
    public void SetSkipped(string item,bool skip)=>Write(d=>d.Exec("UPDATE items SET skipped=@p1 WHERE id=@p0",item,skip));
    public string ReplaceItem(string item,string exercise)=>Write(d=>
    {
        var old=d.Rows("SELECT * FROM items WHERE id=@p0",item).Single();
        d.Exec("UPDATE items SET skipped=1 WHERE id=@p0",item);
        Target? t=old["target"] is string json?JsonSerializer.Deserialize<Target>(json,Format.Json):null;
        return AddItem(d,old.Str("workout_id"),exercise,t is null?null:t with{ExerciseId=exercise,WeightKg=null,WeightBasis="unknown",Implements=null,RepBasis="unknown"});
    });
    internal static string InsertSet(Db d,string item,int pos,double? weight,int? reps,double? rir,bool warmup,string basis,int? implements,string repBasis,bool classified=true)
    {
        var id=Format.Id();d.Exec("INSERT INTO sets(id,item_id,pos,weight,reps,rir,warmup,basis,implements,rep_basis,classified) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10)",
            id,item,pos,weight,reps,rir,warmup,basis,implements,repBasis,classified);return id;
    }
    static void CheckSet(double? kg,int? reps,double? rir)
    {
        if(kg is <0 or >2000 || reps is <0 or >10000 || rir is <0 or >10 || (kg.HasValue&&!double.IsFinite(kg.Value)) || (rir.HasValue&&!double.IsFinite(rir.Value)))
            throw new InvalidDataException("Проверьте вес (0–2000 кг), повторы (0–10000) и RIR (0–10).");
        if(kg==null && reps==null) throw new InvalidDataException("Укажите фактический вес или количество повторов.");
    }
    public string LogSet(string item,double? kg,int? reps,double? rir,bool warmup=false,int? rest=null)
    {
        CheckSet(kg,reps,rir);
        return Write(d=>
        {
            var r=d.Rows("""
                SELECT i.*,e.basis,e.implements,e.rep_basis,w.state,w.paused_at FROM items i JOIN exercises e ON e.id=i.exercise_id
                JOIN workouts w ON w.id=i.workout_id WHERE i.id=@p0
                """,item).Single();
            if(r["paused_at"]!=null)throw new InvalidOperationException("Продолжите тренировку, чтобы записать подход.");
            Target? t=r["target"] is string json?JsonSerializer.Deserialize<Target>(json,Format.Json):null;
            var basis=t!=null && t.WeightBasis!="unknown"?t.WeightBasis:r.Str("basis");
            var rb=t!=null && t.RepBasis!="unknown"?t.RepBasis:r.Str("rep_basis");
            int pos=Convert.ToInt32(d.Scalar("SELECT COALESCE(MAX(pos),0)+1 FROM sets WHERE item_id=@p0",item));
            string id=InsertSet(d,item,pos,kg,reps,rir,warmup,basis,t?.Implements??(int?)r.Num("implements"),rb);
            d.Exec("UPDATE items SET skipped=0 WHERE id=@p0",item);
            if(r.Str("state")=="active")
            {
                int seconds=Math.Clamp(rest??t?.RestSeconds??90,0,3600);
                d.Exec("UPDATE workouts SET rest_until=@p1 WHERE id=@p0",r.Str("workout_id"),seconds==0?null:DateTimeOffset.UtcNow.AddSeconds(seconds).ToString("O"));
            }
            return id;
        });
    }
    public void EditSet(string id,double? kg,int? reps,double? rir,bool warmup,bool classified=true)
    {
        CheckSet(kg,reps,rir);Write(d=>d.Exec("UPDATE sets SET weight=@p1,reps=@p2,rir=@p3,warmup=@p4,classified=@p5 WHERE id=@p0",id,kg,reps,rir,warmup,classified));
    }
    public void DeleteSet(string id)=>Write(d=>d.Exec("DELETE FROM sets WHERE id=@p0",id));
    public void EditItem(string id,string? exercise,string label,string notes)=>Write(d=>
    {
        var old=d.Rows("SELECT exercise_id FROM items WHERE id=@p0",id).Single();
        if(exercise!=null && old.Str("exercise_id")!=exercise)
        {
            var e=d.Rows("SELECT * FROM exercises WHERE id=@p0",exercise).Single();
            d.Exec("UPDATE sets SET basis=@p1,implements=@p2,rep_basis=@p3 WHERE item_id=@p0",id,e.Str("basis"),e["implements"],e.Str("rep_basis"));
        }
        return d.Exec("UPDATE items SET exercise_id=@p1,label=@p2,notes=@p3 WHERE id=@p0",id,exercise,label,notes);
    });
    public void Finish(string id,string feeling,int? difficulty,string notes)
    {
        if(difficulty is <1 or >10) throw new InvalidDataException("Сложность задаётся от 1 до 10.");
        Write(d=>
        {
            var workout=ActiveWorkout(d,id);
            var now=DateTimeOffset.UtcNow;
            ResumeWorkout(d,id,workout,now);
            return d.Exec("UPDATE workouts SET state='done',finished=@p1,rest_until=NULL,feeling=@p2,difficulty=@p3,notes=@p4 WHERE id=@p0",
                id,now.ToString("O"),feeling,difficulty,notes);
        });
    }
    public List<Row> Previous(string exercise,string except)=>Read(d=>d.Rows("""
        SELECT w.day,s.weight,s.reps,s.rir FROM sets s JOIN items i ON i.id=s.item_id JOIN workouts w ON w.id=i.workout_id
        WHERE i.exercise_id=@p0 AND w.id<>@p1 AND w.state<>'active' AND s.warmup=0 AND w.day IS NOT NULL
        ORDER BY w.day DESC,w.rowid DESC,i.pos DESC,s.pos DESC LIMIT 5
        """,exercise,except));
}
