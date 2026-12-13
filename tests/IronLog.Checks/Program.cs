using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using IronLog.Core;
using Microsoft.Data.Sqlite;

if(args.Length==3 && args[0]=="--backup-profile")
{
    var profile=new Store(args[1]);profile.Backup(args[2]);
    var verifyDir=Path.Combine(Path.GetTempPath(),"ironlog-restore-check-"+Format.Id());
    try
    {
        var copy=Store.Restore(args[2],verifyDir);
        if(copy.Workouts().Count!=profile.Workouts().Count||copy.Exercises(true).Count!=profile.Exercises(true).Count)
            throw new InvalidDataException("Состав восстановленной копии не совпал.");
        Console.WriteLine("Восстановлено тренировок: "+copy.Workouts().Count+".");
    }
    finally{if(Directory.Exists(verifyDir))Directory.Delete(verifyDir,true);}
    return 0;
}
if(args.Length==2 && args[0]=="--ui-fixture")
{
    if(Directory.Exists(args[1])&&Directory.EnumerateFileSystemEntries(args[1]).Any())throw new IOException("Нужна новая папка для UI-проверки.");
    var demo=new Store(args[1]);var p=Store.Example();demo.AcceptPlan(JsonSerializer.Serialize(p,Format.Json));
    var workout=demo.Start(demo.Schedule().Single().Str("id"));demo.LogSet(demo.Items(workout).Single().Str("id"),10,8,2);
    return 0;
}
if(args.Length==3 && args[0]=="--prepare-profile")
{
    string root=Path.GetFullPath(args[2]);
    if(Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        throw new IOException("Для подготовки личного дневника нужна новая или пустая папка.");
    var file=Diary.SelectedSheetCopy(Diary.Load(args[1]));
    var profile=new Store(root);
    var loaded=profile.ImportDiary(file);
    Console.WriteLine($"Личный дневник: {loaded.Added} тренировок, {loaded.Sets} подходов. В архиве сохранён только лист дневника.");
    return 0;
}
string scratch=Path.Combine(Path.GetTempPath(),"ironlog-check-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("OK "+name);}
void Reject(Action act,string name){try{act();}catch(Exception){Check(true,name);return;}throw new Exception(name);}
string Dir(string part)=>Path.Combine(scratch,part);
try
{
    WorkoutControlChecks.Run(Dir("controls"),Check,Reject);
    var store=new Store(Dir("base"));Check(store.Exercises().Count==66,"Встроенный каталог");
    Check(store.Media("dumbbell_flat_bench_press").Count==2&&store.MediaBytes(store.Media("dumbbell_flat_bench_press")[0].Str("id")).AsSpan().StartsWith(new byte[]{137,80,78,71}),"Лицензированные иллюстрации открываются локально");
    string csv=Dir("diary.csv");
    File.WriteAllText(csv,"Дата;Упражнение;Вес х Повторы х Подходы;Комментарий\n29.11.2020;Жим гантелей лежа;11,5 X 8 X 3;первая запись\n;;12 × 6 х 1;\n29.11.2020;Пресс без блинов;20 X 2;\nБез даты;;;\n;Тяга без результата;;\n",new UTF8Encoding(true));
    var draft=Diary.Load(csv);var groups=Diary.Parse(draft.Rows);
    Check(groups.Count==3 && groups[2].Day==null,"Границы блоков, совпадающие даты и неизвестная дата");
    Check(groups[0].Entries[1].Name=="Жим гантелей лежа","Наследование имени внутри тренировки");
    var imported=store.ImportDiary(draft);Check(imported.Added==3&&imported.Sets==6,"Транзакционный импорт строк и подходов");
    Check(store.ImportDiary(draft).SameFile,"Повтор того же файла");
    string xlsx=Dir("test.xlsx");
    using(var book=new XLWorkbook())
    {
        book.AddWorksheet("Личное").Cell("A1").Value="EXCLUDED_OTHER_SHEET";
        var s=book.AddWorksheet(Diary.SheetName);
        s.Cell("B1").Value="Упражнение";s.Cell("A2").Value=new DateTime(2020,11,29);
        s.Cell("B2").Value="Жим гантелей лежа";s.Cell("C2").Value="11,5 X 8 X 3";s.Cell("D2").Value="первая запись";
        s.Range("A2:A3").Merge();s.Range("B2:B3").Merge();s.Cell("C3").Value="12 × 6 х 1";
        book.SaveAs(xlsx);
    }
    var x=store.ImportDiary(Diary.Load(xlsx));Check(x.Added==0&&x.Matched==1,"Совпадение XLSX и CSV, объединённые ячейки");
    var onlySheet=Diary.SelectedSheetCopy(Diary.Load(xlsx));
    string personalCsv=Dir("selected.csv");File.WriteAllBytes(personalCsv,onlySheet.Bytes);
    Check(!Encoding.UTF8.GetString(onlySheet.Bytes).Contains("EXCLUDED_OTHER_SHEET")&&Diary.Parse(Diary.Load(personalCsv).Rows).Single().Entries.Count==2,"Перенос выбранного листа без содержимого других вкладок");
    var unknown=store.Items(store.Workouts().Single(r=>r["day"]==null).Str("id")).Single();
    Check(store.Sets(unknown.Str("id")).Count==0,"Неизвестный результат не создаёт подход");
    var isolated=new Store(Dir("unnamed"));
    string unnamedCsv=Dir("unnamed.csv");File.WriteAllText(unnamedCsv,"Дата;Упражнение;Результат\n2025-05-06;Становая тяга;31.5 X 8 X 2\n2025-05-07;;31.5 X 10 X 1\n");
    isolated.ImportDiary(Diary.Load(unnamedCsv));var missingId=isolated.Items(isolated.Workouts().First().Str("id")).Single();
    Check(missingId["exercise_id"]==null && isolated.Sets(missingId.Str("id")).Single().Num("weight")==31.5 && isolated.Sets(missingId.Str("id")).Single().Int("classified")==0,"Строка новой даты с подходом и неизвестным упражнением");
    string day=Format.Today;
    var plan=Store.Example(day);string raw=JsonSerializer.Serialize(plan,Format.Json);
    var preview=store.PreviewPlan(raw);Check(preview.NewDays==1,"Валидация JSON Schema и предварительный просмотр плана");
    Check(store.PreviewPlan(Format.Asset("example-plan.json")).Plan.Workouts.Length==1,"Пример плана для внешнего ИИ");
    Reject(()=>store.PreviewPlan(raw.Replace("dumbbell_flat_bench_press","no_such_exercise")),"Неизвестный ID отклоняется");
    Reject(()=>store.PreviewPlan(raw.Replace("\"schema_version\": 1","\"schema_version\": 2")),"Неподдерживаемая версия отклоняется");
    Reject(()=>store.PreviewPlan(raw.Replace("\"sets\": 2","\"sets\": 0")),"Нулевая цель упражнений отклоняется");
    store.AcceptPlan(raw);Reject(()=>store.AcceptPlan(raw),"Повторная редакция отклоняется");
    string wid=store.Start(store.Schedule().Single().Str("id"));var item=store.Items(wid).Single().Str("id");
    store.LogSet(item,5,10,null,true);store.LogSet(item,14,9,2);
    var resumed=new Store(store.Root);Check(resumed.Active()==wid && resumed.Sets(item).Count==2,"Восстановление активного занятия");
    resumed.Finish(wid,"Хорошо",6,"личная заметка");Check(resumed.Active()==null,"Завершение занятия");
    var p2=plan with{Revision=2,Workouts=[plan.Workouts[0] with{Title="Новая редакция"}]};
    resumed.AcceptPlan(JsonSerializer.Serialize(p2,Format.Json));
    Check(resumed.Sets(item).Single(r=>r.Int("warmup")==0).Num("weight")==14&&resumed.Schedule().Count==0,"Факт и выполненное назначение после смены редакции");
    Check(Metrics.Volume(10,8,"per_implement",2,"together")==160 && Metrics.Volume(10,8,"single_implement",1,"per_side")==160 &&
        Metrics.Volume(null,8,"single_implement",1,"per_side")==null && Metrics.Volume(0,8,"external_total",1,"total")==0,"Формулы тоннажа, нулевой и отсутствующий вес");
    Check(Metrics.Estimate(10,12)==null && Metrics.Estimate(10,1)==10,"Диапазон расчётного 1ПМ");
    var stats=resumed.Analyze(new(day,day,"dumbbell_flat_bench_press",AtWeight:14));
    var actual=stats.Days.Single();
    Check(actual.Sessions==1&&actual.Sets==1&&actual.Volume==252&&actual.Rir==2&&actual.MaxWeight==14&&actual.MaxReps==9&&actual.Target==2&&actual.Records==1,"Частота, рабочие подходы, RIR, вес, повторы, план, рекорд");
    Check(Math.Abs(actual.Estimate!.Value-18.2)<0.00001 && stats.Muscles.Single(m=>m.Muscle=="Грудь").Direct==1,"Расчётный 1ПМ и прямые подходы");
    Check(Metrics.Week("2026-12-01")=="2026-11-30","Граница календарной недели");
    resumed.SaveMeasure(null,day,"Вес тела",80,"приватно");
    resumed.SetSetting("goals","личная цель");
    var ws=Dir("AI");string snapshot=resumed.ExportWorkspace(ws,new());
    var history=File.ReadAllText(Path.Combine(ws,"context","workout_history.json"));
    Check(!history.Contains("личная заметка")&&!history.Contains("EXCLUDED_OTHER_SHEET")&&!File.ReadAllText(Path.Combine(ws,"context","profile.json")).Contains("личная цель"),"Снимок без приватных заметок и чужих листов");
    Check(JsonDocument.Parse(File.ReadAllText(Path.Combine(ws,"context","body_metrics.json"))).RootElement.GetArrayLength()==0,"Параметры тела по умолчанию скрыты");
    var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(ws,"context","manifest.json"))).RootElement;
    Check(snapshot==manifest.GetProperty("snapshot_id").GetString() && manifest.GetProperty("sha256").EnumerateObject().All(h=>Format.Hash(File.ReadAllBytes(Path.Combine(ws,h.Name)))==h.Value.GetString()),"Манифест согласованного снимка");
    resumed.ExportWorkspace(ws,new(day,day,true,true,true));
    Check(JsonDocument.Parse(File.ReadAllText(Path.Combine(ws,"context","workout_history.json"))).RootElement.GetArrayLength()==1,"Выбранный период экспорта");
    string backup=Dir("all.ironlog.zip");resumed.Backup(backup);var restored=Store.Restore(backup,Dir("fresh"));
    Check(restored.Workouts().Count==4&&restored.Sets(item).Count==2&&restored.Measurements().Count==1&&restored.Plans().Count==1,"Полное восстановление в чистую папку");
    Check(restored.Media("push_up").Count==2&&restored.MediaBytes(restored.Media("push_up")[0].Str("id")).SequenceEqual(resumed.MediaBytes(resumed.Media("push_up")[0].Str("id"))),"Медиа в полной копии");
    Reject(()=>Store.Restore(backup,resumed.Root),"Защита существующей базы");
    string invalid=Dir("unexpected.zip");File.Copy(backup,invalid);using(var z=ZipFile.Open(invalid,ZipArchiveMode.Update)){z.CreateEntry("extra.txt");}
    Reject(()=>Store.Restore(invalid,Dir("rejected")),"Неизвестные элементы архива отклоняются");
    string damaged=Dir("damaged.zip");File.Copy(backup,damaged);
    using(var z=ZipFile.Open(damaged,ZipArchiveMode.Update))
    {
        var m=z.GetEntry("manifest.json")!;BackupManifest manifestCopy;
        using(var input=m.Open())manifestCopy=JsonSerializer.Deserialize<BackupManifest>(input,Format.Json)!;
        m.Delete();using var output=z.CreateEntry("manifest.json").Open();JsonSerializer.Serialize(output,manifestCopy with{Sha256=new string('0',64)},Format.Json);
    }
    Reject(()=>Store.Restore(damaged,Dir("damaged-result")),"Повреждённая контрольная сумма отклоняется");
    Check(!File.Exists(Path.Combine(Dir("damaged-result"),"ironlog.sqlite")),"Сбой проверки не оставляет установленную базу");
    var concurrent=new Store(Dir("concurrent"));var calls=Enumerable.Range(0,2).Select(_=>Task.Run(()=>concurrent.ImportDiary(draft))).ToArray();
    Task.WaitAll(calls);Check(calls.Sum(t=>t.Result.Added)==3 && calls.Count(t=>t.Result.SameFile)==1,"Одновременный повторный импорт");
    using(var conn=new SqliteConnection("Data Source="+concurrent.DatabasePath+";Pooling=False"))
    {conn.Open();using var cmd=conn.CreateCommand();cmd.CommandText="ALTER TABLE sets DROP COLUMN classified; ALTER TABLE workouts DROP COLUMN paused_at; ALTER TABLE workouts DROP COLUMN paused_ticks; ALTER TABLE workouts DROP COLUMN hidden; PRAGMA user_version=1";cmd.ExecuteNonQuery();}
    var migrated=new Store(concurrent.Root);
    var snapshots = migrated.TrainingSnapshots();
    byte[] Unpack(string name)
    {
        using var input = new MemoryStream(snapshots[name]);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
    Check(Unpack("workout_history.json.gz").SequenceEqual(snapshots["workout_history.json"]),
        "Сжатая история совпадает с JSON");
    using var extended = JsonDocument.Parse(Unpack("training_backup.json.gz"));
    var root = extended.RootElement;
    Check(root.GetProperty("workouts").GetArrayLength()==3 && root.GetProperty("sets").GetArrayLength()==6 &&
        root.GetProperty("import_lines").GetArrayLength()>0 && root.GetProperty("sets")[0].GetProperty("rir").ValueKind==JsonValueKind.Null &&
        !root.TryGetProperty("media",out _) && !root.TryGetProperty("settings",out _) &&
        !root.GetProperty("sources")[0].TryGetProperty("original",out _), "Снимок старой базы без медиа, книг и настроек");
    Check(migrated.TrainingSnapshots().All(pair=>pair.Value.SequenceEqual(snapshots[pair.Key])),
        "Повторная выгрузка без изменений");
    Check(GitHubBackup.Load(migrated)==null, "Отправка выключена для профиля без настройки");
    Check(migrated.Workouts().Count==3&&Directory.GetFiles(Path.Combine(migrated.Root,"backups"),"before-v1-to-v5-*.ironlog.zip").Length==1,"Резервная копия до миграции");
    var json=Dir("all.json");var outCsv=Dir("all.csv");restored.ExportJson(json);restored.ExportCsv(outCsv);
    Check(JsonDocument.Parse(File.ReadAllText(json)).RootElement.GetProperty("sources")[0].GetProperty("original").GetBytesFromBase64().Length>0&&File.ReadAllLines(outCsv).Length>6,"Полный JSON с оригиналом и CSV результатов");
    if(args.Length==2 && args[0]=="--xlsx")
    {
        var real=Diary.Load(args[1]);var blocks=Diary.Parse(real.Rows);var personal=new Store(Dir("actual"));var result=personal.ImportDiary(real);
        Check(result.Added==blocks.Count && result.Sets==blocks.Sum(b=>b.Entries.Sum(e=>e.Count??0)),"Проверка количества записей настоящего XLSX");
        Check(personal.ImportDiary(real).SameFile && personal.Workouts().Count==result.Added,"Повтор настоящего XLSX");
        Console.WriteLine($"SOURCE {real.Rows.Count} строк; {result.Added} тренировок; {result.Sets} подходов; {blocks.Count(b=>b.Day==null)} без даты; {blocks.SelectMany(b=>b.Entries).Count(e=>e.Count==null)} строк без числа подходов");
    }
    Console.WriteLine($"PASSED {checks}");return 0;
}
catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
finally{if(Directory.Exists(scratch))Directory.Delete(scratch,true);}
