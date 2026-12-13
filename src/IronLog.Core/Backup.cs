using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
namespace IronLog.Core;

public sealed record BackupManifest(int Version,long Size,string Sha256,string Created);
public sealed partial class Store
{
    public static void AtomicFile(string path,Action<string> write,bool overwrite=true)
    {
        string full=Path.GetFullPath(path);Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string tmp=full+"."+Format.Id()+".partial";
        try {write(tmp);File.Move(tmp,full,overwrite);}
        finally {if(File.Exists(tmp)) File.Delete(tmp);}
    }
    public void SaveDatabase(string path)
    {
        if(StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path),DatabasePath))
            throw new InvalidDataException("Выберите другой путь для копии.");
        AtomicFile(path,tmp=>
        {
            using var source=Open();using var dest=new Db(tmp);
            source.Connection.BackupDatabase(dest.Connection);dest.Exec("PRAGMA journal_mode=DELETE");
            CheckDatabase(dest);
        });
    }
    static void CheckDatabase(Db db)
    {
        if(Convert.ToInt32(db.Scalar("PRAGMA application_id"))!=1229737031 || Convert.ToInt32(db.Scalar("PRAGMA user_version")) is <1 or >SchemaVersion ||
            db.Scalar("PRAGMA integrity_check") as string!="ok" || db.Rows("PRAGMA foreign_key_check").Count!=0 ||
            Convert.ToInt32(db.Scalar("SELECT count(*) FROM sqlite_master WHERE type IN ('trigger','view')"))!=0)
            throw new InvalidDataException("Версия или целостность базы не прошла проверку.");
        foreach(string table in TableNames) if(db.Scalar("SELECT name FROM sqlite_master WHERE type='table' AND name=@p0",table)==null)
            throw new InvalidDataException("В базе отсутствует таблица "+table);
    }
    static string HashFile(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();}
    public void Backup(string path)
    {
        string scratch=Path.Combine(Path.GetTempPath(),"ironlog-"+Format.Id()+".sqlite");
        try
        {
            SaveDatabase(scratch);
            var manifest=new BackupManifest(1,new FileInfo(scratch).Length,HashFile(scratch),Format.Utc());
            AtomicFile(path,tmp=>
            {
                using var zip=ZipFile.Open(tmp,ZipArchiveMode.Create);
                zip.CreateEntryFromFile(scratch,"ironlog.sqlite",CompressionLevel.Fastest);
                using var outManifest=zip.CreateEntry("manifest.json").Open();
                JsonSerializer.Serialize(outManifest,manifest,Format.Json);
            });
        }
        finally{if(File.Exists(scratch)) File.Delete(scratch);}
    }
    public void DailyBackup()
    {
        string path=Path.Combine(Root,"backups",Format.Today+".ironlog.zip");
        if(!File.Exists(path)) Backup(path);
    }
    public void RefreshDailyBackup()=>Backup(Path.Combine(Root,"backups",Format.Today+".ironlog.zip"));
    public static Store Restore(string archive,string emptyRoot)
    {
        emptyRoot=Path.GetFullPath(emptyRoot);
        if(Directory.Exists(emptyRoot) && Directory.EnumerateFileSystemEntries(emptyRoot).Any())
            throw new InvalidDataException("Для восстановления выберите пустую папку. Текущий дневник останется в своей папке.");
        using var zip=ZipFile.OpenRead(archive);
        var m=zip.GetEntry("manifest.json");var data=zip.GetEntry("ironlog.sqlite");
        if(zip.Entries.Count!=2 || m==null || data==null || m.Length>16384 || data.Length<512 || data.Length>4L*1024*1024*1024)
            throw new InvalidDataException("Неизвестный состав или размер архива.");
        using var manifestStream=m.Open();
        var manifest=JsonSerializer.Deserialize<BackupManifest>(manifestStream,Format.Json);
        if(manifest==null || manifest.Version!=1 || manifest.Size!=data.Length) throw new InvalidDataException("Некорректный манифест архива.");
        Directory.CreateDirectory(emptyRoot);
        AtomicFile(Path.Combine(emptyRoot,"ironlog.sqlite"),tmp=>
        {
            using(var src=data.Open()) using(var dst=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                byte[] buffer=new byte[81920];int n;long size=0;
                while((n=src.Read(buffer))>0){size+=n;if(size>manifest.Size)throw new InvalidDataException("Размер распаковки превышен.");dst.Write(buffer,0,n);}
                if(size!=manifest.Size)throw new InvalidDataException("Архив обрезан.");
            }
            if(!string.Equals(HashFile(tmp),manifest.Sha256,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Не совпала контрольная сумма базы.");
            using var db=new Db(tmp,true);CheckDatabase(db);
        },overwrite:false);
        return new Store(emptyRoot);
    }
}
