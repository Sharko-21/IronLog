using System.Data;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace IronLog.Core;

public static class Format
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Utc() => DateTimeOffset.UtcNow.ToString("O", Inv);
    public static string Today => DateTime.Today.ToString("yyyy-MM-dd", Inv);
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    public static string Norm(string text) => string.Join(' ', text.Trim().ToLowerInvariant().Replace('ё','е')
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    public static string Asset(string name)
    {
        using var stream = typeof(Format).Assembly.GetManifestResourceStream("IronLog.Core.Assets." + name)
            ?? throw new InvalidOperationException("Ресурс не найден. " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    public static string IsoDay(string value)
    {
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", Inv, DateTimeStyles.None, out _))
            throw new InvalidDataException("Проверьте дату. Ожидается ГГГГ-ММ-ДД.");
        return value;
    }
    public static string Csv(string? value) => "\"" + (value ?? "").Replace("\"","\"\"") + "\"";
}

public sealed class Row : Dictionary<string, object?>
{
    public string Str(string field) => TryGetValue(field, out var value) ? Convert.ToString(value, Format.Inv) ?? "" : "";
    public double? Num(string field) => TryGetValue(field, out var v) && v != null ? Convert.ToDouble(v, Format.Inv) : null;
    public int Int(string field) => (int)(Num(field) ?? 0);
}

internal sealed class Db : IDisposable
{
    internal SqliteConnection Connection { get; }
    internal SqliteTransaction? Transaction { get; private set; }

    internal Db(string path, bool readOnly = false)
    {
        Connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true, Pooling = false, DefaultTimeout = 12
        }.ToString());
        Connection.Open();
        Exec("PRAGMA trusted_schema=OFF");
    }
    public void Begin(bool read = false) => Transaction = Connection.BeginTransaction(deferred: read);
    public void Commit() { Transaction!.Commit(); Transaction.Dispose(); Transaction = null; }
    SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = Connection.CreateCommand(); cmd.Transaction = Transaction; cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p" + i, args[i] ?? DBNull.Value);
        return cmd;
    }
    public int Exec(string sql, params object?[] args) { using var cmd = Command(sql,args); return cmd.ExecuteNonQuery(); }
    public object? Scalar(string sql, params object?[] args)
    {
        using var cmd = Command(sql,args); var v = cmd.ExecuteScalar(); return v == DBNull.Value ? null : v;
    }
    public IEnumerable<Row> Scan(string sql, params object?[] args)
    {
        using var cmd = Command(sql,args); using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var row = new Row();
            for (int i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            yield return row;
        }
    }
    public List<Row> Rows(string sql, params object?[] args)=>Scan(sql,args).ToList();
    public void Dispose() { Transaction?.Dispose(); Connection.Dispose(); }
}

public sealed partial class Store
{
    internal const int SchemaVersion=5;
    public string Root { get; }
    public string DatabasePath => Path.Combine(Root, "ironlog.sqlite");
    public Store(string root)
    {
        Root = Path.GetFullPath(root); Directory.CreateDirectory(Root);
        using var db = Open();
        var version = Convert.ToInt32(db.Scalar("PRAGMA user_version"));
        if (version > SchemaVersion) throw new InvalidDataException("Эта база создана более новой версией IronLog.");
        if(version>0 && Convert.ToInt32(db.Scalar("PRAGMA application_id"))!=1229737031)
            throw new InvalidDataException("В папке обнаружена база другого приложения.");
        if(version==0 && Convert.ToInt32(db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='table'"))!=0)
            throw new InvalidDataException("В папке обнаружена посторонняя база. Выберите другую папку данных.");
        db.Exec("PRAGMA journal_mode=WAL");
        if(version>0 && version<SchemaVersion)
        {
            Backup(Path.Combine(Root,"backups",$"before-v{version}-to-v{SchemaVersion}-{Format.Id()}.ironlog.zip"));
        }
        if(version<SchemaVersion)
        {
            db.Begin();
            version=Convert.ToInt32(db.Scalar("PRAGMA user_version"));
            if(version==0){db.Exec(Format.Asset("schema.sql"));Catalog.Seed(db);version=1;}
            if(version==1){db.Exec("""
                CREATE INDEX IF NOT EXISTS items_exercise ON items(exercise_id,workout_id);
                CREATE INDEX IF NOT EXISTS schedule_identity ON schedule(plan_id,external_id);
                PRAGMA user_version=2;
                """);version=2;}
            if(version==2)
            {
                db.Exec("ALTER TABLE sets ADD COLUMN classified INTEGER NOT NULL DEFAULT 1 CHECK(classified IN(0,1))");
                db.Exec("UPDATE sets SET classified=0 WHERE warmup=0 AND item_id IN (SELECT id FROM items WHERE source_line IS NOT NULL)");
                var unnamed=db.Rows("""
                    SELECT i.id,i.raw_result FROM items i WHERE i.exercise_id IS NULL AND i.label=''
                    AND i.source_line IS NOT NULL AND i.raw_result<>'' AND NOT EXISTS(SELECT 1 FROM sets s WHERE s.item_id=i.id)
                    """);
                foreach(var r in unnamed)
                {
                    var parsed=Diary.Parse([new SourceLine{Line=1,Result=r.Str("raw_result")}]).SelectMany(g=>g.Entries).FirstOrDefault();
                    if(parsed?.Count is not int count)continue;
                    for(int i=1;i<=count;i++)InsertSet(db,r.Str("id"),i,parsed.Weight,parsed.Reps,null,false,"unknown",null,"unknown",classified:false);
                }
                db.Exec("PRAGMA user_version=3");version=3;
            }
            if(version==3)
            {
                db.Exec("""
                    ALTER TABLE workouts ADD COLUMN paused_at TEXT;
                    ALTER TABLE workouts ADD COLUMN paused_ticks INTEGER NOT NULL DEFAULT 0 CHECK(paused_ticks>=0);
                    PRAGMA user_version=4;
                    """);version=4;
            }
            if(version==4)
            {
                db.Exec("""
                    ALTER TABLE workouts ADD COLUMN hidden INTEGER NOT NULL DEFAULT 0 CHECK(hidden IN (0,1));
                    PRAGMA user_version=5;
                    """);
            }
            db.Commit();
        }
        Catalog.EnsureArtwork(db);
    }
    internal Db Open() => new(DatabasePath);
    internal T Read<T>(Func<Db,T> action)
    {
        using var db = Open(); db.Begin(read:true); var result = action(db); db.Commit(); return result;
    }
    internal T Write<T>(Func<Db,T> action)
    {
        using var db = Open(); db.Begin(); var result = action(db); db.Commit(); return result;
    }
    public List<Row> Workouts() => Read(d => d.Rows("""
        SELECT w.*, (SELECT count(*) FROM sets s JOIN items i ON i.id=s.item_id WHERE i.workout_id=w.id) AS set_count,
          (SELECT count(*) FROM items i WHERE i.workout_id=w.id AND i.exercise_id IS NOT NULL) AS item_count,
          (SELECT group_concat(name, ' · ') FROM (
            SELECT COALESCE(NULLIF(i.label,''), e.name) AS name FROM items i LEFT JOIN exercises e ON e.id=i.exercise_id
            WHERE i.workout_id=w.id GROUP BY COALESCE(NULLIF(i.label,''), e.name) ORDER BY MIN(i.pos)
          )) AS movements
        FROM workouts w ORDER BY w.day IS NULL, w.day DESC, w.rowid DESC
        """));
    public List<Row> Items(string workout) => Read(d => d.Rows("""
        SELECT i.*,e.name AS exercise_name FROM items i LEFT JOIN exercises e ON e.id=i.exercise_id
        WHERE workout_id=@p0 ORDER BY pos
        """,workout));
    public List<Row> Sets(string item) => Read(d => d.Rows("SELECT * FROM sets WHERE item_id=@p0 ORDER BY pos",item));
    public List<Row> Exercises(bool archived = false) => Read(d => d.Rows(
        "SELECT * FROM exercises WHERE @p0=1 OR archived=0 ORDER BY name",archived));
    public string Setting(string key, string fallback="") => Read(d => d.Scalar(
        "SELECT value FROM settings WHERE key=@p0",key) as string ?? fallback);
    public void SetSetting(string key,string value)=>SetSettings(new Dictionary<string,string>{{key,value}});
    public void SetSettings(Dictionary<string,string> values)=>Write(d=>
    {
        foreach(var (key,value) in values)d.Exec("INSERT INTO settings VALUES(@p0,@p1) ON CONFLICT(key) DO UPDATE SET value=excluded.value",key,value);
        return true;
    });
    public void SetWorkoutHidden(string id,bool hidden)=>Write(d=>
    {
        if(d.Exec("UPDATE workouts SET hidden=@p1 WHERE id=@p0 AND state<>'active'",id,hidden)==0)
            throw new InvalidOperationException("Скрыть или восстановить можно только прошедшее занятие.");
        return true;
    });
    public void EditWorkout(string id, string? day, string title, string notes)
    {
        if (!string.IsNullOrWhiteSpace(day)) Format.IsoDay(day);
        if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("Введите название тренировки.");
        Write(d=>d.Exec("UPDATE workouts SET day=@p1,title=@p2,notes=@p3 WHERE id=@p0",id,
            string.IsNullOrWhiteSpace(day)?null:day,title.Trim(),notes));
    }
}
