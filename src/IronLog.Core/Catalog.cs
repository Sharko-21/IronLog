using System.Globalization;
namespace IronLog.Core;

public sealed record ExerciseInfo(string Id, string Name, string En, string Muscle, string Secondary, string Equipment,
    string Basis, int? Implements, string RepBasis, string Technique, string Mistakes, string Alternatives, string Aliases="");

public static class Catalog
{
    internal static void EnsureArtwork(Db db)
    {
        const string key="artwork_everkinetic_446bb9a";
        if(db.Scalar("SELECT value FROM settings WHERE key=@p0",key)!=null)return;
        var assembly=typeof(Catalog).Assembly;
        db.Begin();
        foreach(var line in Format.Asset("artwork.tsv").Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=line.Trim().Split('\t');
            for(int frame=1;frame<=3;frame++)
            {
                using var input=assembly.GetManifestResourceStream($"IronLog.Core.Assets.Artwork.{pair[0]}_{frame}.png");
                if(input==null)continue;
                using var data=new MemoryStream();input.CopyTo(data);
                var link=$"https://github.com/everkinetic/data/blob/446bb9a3d0c3beb6b84f7c9d77dfc8af707a2ab6/src/images-web/{pair[1]}-{frame}.png";
                db.Exec("INSERT OR IGNORE INTO media VALUES(@p0,@p1,NULL,@p2,'.png',@p3,@p4)",
                    $"ever_{pair[0]}_{frame}",pair[0],$"Положение {frame}",$"Everkinetic · CC BY-SA 4.0 · {link}",data.ToArray());
            }
        }
        db.Exec("INSERT OR IGNORE INTO settings VALUES(@p0,'1')",key);db.Commit();
    }
    internal static void Seed(Db db)
    {
        foreach (var line in Format.Asset("catalog.tsv").Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var a=line.TrimEnd('\r').Split('\t');
            Save(db,new(a[0],a[1],a[2],a[3],a[4],a[5],a[6],int.TryParse(a[7],out var n)?n:null,
                a[8],a[9],a[10],a[11],a.ElementAtOrDefault(12)??""));
        }
    }
    internal static void Save(Db db, ExerciseInfo e)
    {
        if (string.IsNullOrWhiteSpace(e.Name)) throw new InvalidDataException("Введите название упражнения.");
        if (e.Basis is not ("unknown" or "per_implement" or "single_implement" or "external_total" or "bodyweight")
            || e.RepBasis is not ("unknown" or "together" or "per_side" or "total")
            || e.Implements is not (null or 1 or 2)) throw new InvalidDataException("Проверьте тип учёта нагрузки.");
        db.Exec("""
            INSERT INTO exercises(id,name,en,muscle,secondary,equipment,basis,implements,rep_basis,technique,mistakes,alternatives)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,en=excluded.en,muscle=excluded.muscle,secondary=excluded.secondary,
            equipment=excluded.equipment,basis=excluded.basis,implements=excluded.implements,rep_basis=excluded.rep_basis,
            technique=excluded.technique,mistakes=excluded.mistakes,alternatives=excluded.alternatives
            """,e.Id,e.Name.Trim(),e.En,e.Muscle,e.Secondary,e.Equipment,e.Basis,e.Implements,e.RepBasis,e.Technique,e.Mistakes,e.Alternatives);
        db.Exec("DELETE FROM aliases WHERE exercise_id=@p0",e.Id);
        foreach (var alias in e.Aliases.Split('|',StringSplitOptions.RemoveEmptyEntries).Prepend(e.Name).Append(e.En).Where(x=>!string.IsNullOrWhiteSpace(x)))
        {
            var key=Format.Norm(alias);
            var prior=db.Scalar("SELECT exercise_id FROM aliases WHERE name_key=@p0",key) as string;
            if (prior!=null && prior!=e.Id) throw new InvalidDataException("Название уже относится к другому упражнению. " + alias);
            db.Exec("INSERT OR IGNORE INTO aliases VALUES(@p0,@p1,@p2)",key,e.Id,alias.Trim());
        }
    }
    internal static Row Resolve(Db db,string name)
    {
        var key=Format.Norm(name);
        var found=db.Rows("SELECT e.* FROM exercises e JOIN aliases a ON a.exercise_id=e.id WHERE a.name_key=@p0",key).FirstOrDefault();
        if (found!=null) return found;
        string id="custom_"+Format.Hash(key)[..24];
        Save(db,new(id,name,"","","","","unknown",null,"unknown","","","",""));
        return db.Rows("SELECT * FROM exercises WHERE id=@p0",id)[0];
    }
}
public sealed partial class Store
{
    public void SaveExercise(ExerciseInfo info) => Write(d=>{Catalog.Save(d,info);return true;});
    public string Aliases(string id) => Read(d=>string.Join('|',d.Rows("SELECT original FROM aliases WHERE exercise_id=@p0 ORDER BY original",id).Select(x=>x.Str("original"))));
    public void ArchiveExercise(string id,bool archive) => Write(d=>d.Exec("UPDATE exercises SET archived=@p1 WHERE id=@p0",id,archive));
}
