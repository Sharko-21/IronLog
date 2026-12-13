using System.Text.Json;
using IronLog.Core;
using Microsoft.Data.Sqlite;

static class WorkoutControlChecks
{
    internal static void Run(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        var store=new Store(root);
        var plan=Store.Example();
        store.AcceptPlan(JsonSerializer.Serialize(plan,Format.Json));
        string scheduled=store.Schedule().Single().Str("id");
        string history=store.Start();
        string historicalItem=store.AddItem(history,"push_up");
        string historicalSet=store.LogSet(historicalItem,0,10,2);
        store.Finish(history,"",null,"");
        string wid=store.Start(scheduled);
        string first=store.Items(wid).Single().Str("id");
        string middle=store.AddItem(wid,"push_up");
        string last=store.AddItem(wid,"dead_bug");
        string set=store.LogSet(first,19,7,2,rest:180);
        store.SetSkipped(last,true);
        Row Workout()=>store.Workouts().Single(w=>w.Str("id")==wid);
        string[] Order()=>store.Items(wid).Select(i=>i.Str("id")).ToArray();
        void FixtureSql(string sql,params string[] values)
        {
            using var db=new SqliteConnection("Data Source="+store.DatabasePath+";Pooling=False");
            db.Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText=sql;
            for(int i=0;i<values.Length;i++)cmd.Parameters.AddWithValue("@p"+i,values[i]);
            cmd.ExecuteNonQuery();
        }

        FixtureSql("ALTER TABLE workouts DROP COLUMN hidden; PRAGMA user_version=4");
        store=new Store(root);
        check(store.Workouts().All(w=>w.Int("hidden")==0)&&Directory.GetFiles(Path.Combine(root,"backups"),"before-v4-to-v5-*.ironlog.zip").Length==1,
            "После миграции версии 4 все прежние тренировки видны");
        reject(()=>store.SetWorkoutHidden(wid,true),"Открытое занятие нельзя скрыть");
        store.SetWorkoutHidden(history,true);
        store=new Store(root);
        check(store.Workouts().Single(w=>w.Str("id")==history).Int("hidden")==1&&store.Sets(historicalItem).Single().Str("id")==historicalSet&&
            store.Analyze(new()).Days.Sum(d=>d.Sessions)==1,"Скрытие сохраняется после перезапуска, подходы и статистика сохранены");
        store.SetWorkoutHidden(history,false);
        check(store.Workouts().Single(w=>w.Str("id")==history).Int("hidden")==0,"Восстановление возвращает запись в журнал");
        string started=Workout().Str("started"),restEnd=Workout().Str("rest_until");
        string originalTarget=store.Items(wid)[0].Str("target");
        FixtureSql("ALTER TABLE workouts DROP COLUMN paused_at; ALTER TABLE workouts DROP COLUMN paused_ticks; ALTER TABLE workouts DROP COLUMN hidden; PRAGMA user_version=3");
        store=new Store(root);
        var row=Workout();
        check(Directory.GetFiles(Path.Combine(root,"backups"),"before-v3-to-v5-*.ironlog.zip").Length==1&&
            row["paused_at"]==null&&Convert.ToInt64(row["paused_ticks"])==0&&row.Str("started")==started&&row.Str("rest_until")==restEnd&&
            store.Active()==wid&&row.Str("schedule_id")==scheduled&&store.Sets(first).Single().Str("id")==set,"Переход с версии 3 сохраняет открытое занятие, таймеры и подходы");
        store.MoveWorkoutItem(wid,last,first,false);
        store.MoveWorkoutItem(wid,first,middle,true);
        store.MoveWorkoutItem(wid,first,middle,true);
        store=new Store(root);
        check(Order().SequenceEqual([last,middle,first])&&store.Items(wid)[0].Int("skipped")==1&&
            store.Items(wid)[2].Str("target")==originalTarget&&store.Sets(first).Single().Str("id")==set,"Перенос вверх и вниз сохраняет порядок, пропуск, план и факты после перезапуска");
        reject(()=>store.MoveWorkoutItem(wid,first,historicalItem,true),"Нельзя перенести упражнение в другое занятие");
        check(Order().SequenceEqual([last,middle,first]),"Отклонённый перенос сохраняет порядок");

        store.SetWorkoutPaused(wid,true);
        string originalPause=Workout().Str("paused_at");
        store.SetWorkoutPaused(wid,true);
        store=new Store(root);
        check(originalPause.Length>0&&Workout().Str("paused_at")==originalPause,"Пауза сохраняется после повторного нажатия и открытия базы");
        reject(()=>store.LogSet(first,19,7,2),"На паузе запись нового подхода отключена");
        var pauseAt=DateTimeOffset.UtcNow.AddMinutes(-11);
        FixtureSql("UPDATE workouts SET started=@p1,paused_at=@p2,rest_until=@p3 WHERE id=@p0",wid,pauseAt.AddMinutes(-7).ToString("O"),pauseAt.ToString("O"),pauseAt.AddSeconds(42).ToString("O"));
        store.SetWorkoutPaused(wid,false);
        var resumed=Workout();
        var paused=TimeSpan.FromTicks(Convert.ToInt64(resumed["paused_ticks"]));
        var resumeTime=pauseAt+paused;
        check(resumed["paused_at"]==null&&paused>=TimeSpan.FromMinutes(11)&&
            resumeTime-DateTimeOffset.Parse(resumed.Str("started"))-paused==TimeSpan.FromMinutes(7)&&
            DateTimeOffset.Parse(resumed.Str("rest_until"))-resumeTime==TimeSpan.FromSeconds(42),
            "Продолжение исключает время паузы и восстанавливает остаток отдыха");
        store.SetWorkoutPaused(wid,false);
        check(Workout().Str("paused_ticks")==resumed.Str("paused_ticks")&&Workout().Str("rest_until")==resumed.Str("rest_until"),"Повторное продолжение не сдвигает таймеры");
        store.SetWorkoutPaused(wid,true);
        var revision=plan with{Revision=2,Workouts=[plan.Workouts[0] with{Title="Обновлённое назначение"}]};
        store.AcceptPlan(JsonSerializer.Serialize(revision,Format.Json));
        store.CancelWorkout(wid);
        check(store.Active()==null&&store.Items(wid).Count==0&&store.Sets(first).Count==0&&
            store.Schedule().Single().Str("title")=="Обновлённое назначение"&&store.Sets(historicalItem).Single().Str("id")==historicalSet,
            "Сброс с паузы возвращает актуальное назначение, удаляет его факты и сохраняет историю");
        wid=store.Start(store.Schedule().Single().Str("id"));
        check(store.Items(wid).Single().Str("target")==originalTarget&&Workout().Int("set_count")==0,"Возвращённую тренировку можно начать с первого подхода");
        store.SetWorkoutPaused(wid,true);
        store.Finish(wid,"",null,"");
        check(Workout().Str("state")=="done"&&Workout()["paused_at"]==null&&Workout()["rest_until"]==null&&store.Schedule().Count==0,"Завершение с паузы закрывает тренировку");
        reject(()=>store.CancelWorkout(wid),"Сброс недоступен для завершённых тренировок");
        string free=store.Start();
        store.CancelWorkout(free);
        check(store.Active()==null&&store.Schedule().Count==0&&store.Workouts().Count==2,"Сброс свободного занятия сохраняет расписание и историю");
    }
}
