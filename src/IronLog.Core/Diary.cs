using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using SheetRow = DocumentFormat.OpenXml.Spreadsheet.Row;
using Microsoft.VisualBasic.FileIO;

namespace IronLog.Core;

public sealed class SourceLine
{
    public int Line { get; init; }
    public string DateCell { get; set; } = "";
    public string Exercise { get; set; } = "";
    public string Result { get; set; } = "";
    public string Note { get; set; } = "";
    public string SideCell { get; init; } = "";
    public int? MergedExerciseRow { get; set; }
    public bool Include { get; set; } = true;
    public string Original { get; set; } = "";
    public string Review { get; set; } = "";
}
public sealed record DiaryFile(string Name, byte[] Bytes, string Digest, List<SourceLine> Rows);
public sealed record DiaryEntry(SourceLine Source,string Name,double? Weight,int? Reps,int? Count,
    int? Minutes,string Status);
public sealed class DiaryBlock
{
    public string? Day {get;init;}
    public string Note {get;init;}="";
    public required string Slot {get;init;}
    public int Line {get;init;}
    public List<DiaryEntry> Entries {get;}=[];
    public string Digest => Format.Hash(JsonSerializer.Serialize(new {Day,Note,entries=Entries.Select(e=>new {e.Name,
        e.Source.Result,e.Source.Note,e.Source.SideCell})},Format.Json));
}
public sealed record ImportResult(int Added,int Matched,int Conflicts,int Sets,bool SameFile);
public static class Diary
{
    public const string SheetName="Дневник тренировок";
    static readonly Regex NumberResult=new(@"^\s*(?<w>\d+(?:[.,]\d+)?|[-—?])\s*[xх×*]\s*(?<r>\d+|[-—?])\s*[xх×*]\s*(?<s>\d+|[-—?])\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Weightless=new(@"^\s*(\d+)\s*[xх×*]\s*(\d+)\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Cycling=new(@"^велосипед\s*\((\d+)\s*мин\.?\)$",RegexOptions.IgnoreCase);
    public static DiaryFile Load(string path)
    {
        if (new FileInfo(path).Length>64L*1024*1024) throw new InvalidDataException("Предел размера дневника — 64 МБ.");
        var bytes=File.ReadAllBytes(path);
        using var stream=new MemoryStream(bytes,false);
        List<SourceLine> rows=Path.GetExtension(path).ToLowerInvariant() switch
        { ".xlsx"=>Xlsx(stream), ".csv" or ".tsv"=>Csv(stream), _=>throw new InvalidDataException("Выберите XLSX, CSV или TSV.") };
        if (rows.Count==0) throw new InvalidDataException("В дневнике не найдены строки A–D.");
        Mark(rows);
        return new(Path.GetFileName(path),bytes,Format.Hash(bytes),rows);
    }
    public static DiaryFile SelectedSheetCopy(DiaryFile source)
    {
        // A personal starter profile can carry only the approved sheet, including original row positions.
        // Archiving an XLSX selected in the import dialog still retains that entire original file.
        var buffer=new StringBuilder();
        int next=1;var byLine=source.Rows.ToDictionary(r=>r.Line);
        foreach(var row in source.Rows)
        {
            while(next<row.Line){buffer.AppendLine();next++;}
            var side=row.SideCell;
            string prefix="G"+row.Line+" = ";
            if(side.StartsWith(prefix,StringComparison.Ordinal))side=side[prefix.Length..];
            var name=row.Exercise.Length==0 && row.MergedExerciseRow is int anchor?byLine[anchor].Exercise:row.Exercise;
            buffer.AppendLine(string.Join(';',new[]{row.DateCell,name,row.Result,row.Note,"","",side}.Select(Format.Csv)));
            next++;
        }
        var bytes=Encoding.UTF8.GetBytes(buffer.ToString());
        return new(SheetName+".csv",bytes,Format.Hash(bytes),source.Rows);
    }
    static void Add(List<SourceLine> rows,int n,string a,string b,string c,string d,string side="")
    {
        if (new[]{a,b,c,d,side}.All(string.IsNullOrWhiteSpace)) return;
        if (rows.Count>=100000) throw new InvalidDataException("Предел одного импорта — 100 000 строк.");
        var row=new SourceLine{Line=n,DateCell=a.Trim(),Exercise=b.Trim(),Result=c.Trim(),Note=d.Trim(),SideCell=side};
        row.Original=JsonSerializer.Serialize(new {date=a,exercise=b,result=c,note=d,side},Format.Json);
        rows.Add(row);
    }
    static List<SourceLine> Xlsx(MemoryStream stream)
    {
        using (var zip=new ZipArchive(stream,ZipArchiveMode.Read,true))
        {
            if (zip.Entries.Count>12000 || zip.Entries.Sum(e=>e.Length)>256L*1024*1024)
                throw new InvalidDataException("Книга превышает предел распаковки.");
        }
        stream.Position=0;
        using var file=SpreadsheetDocument.Open(stream,false,new OpenSettings{AutoSave=false,MaxCharactersInPart=64_000_000});
        var book=file.WorkbookPart??throw new InvalidDataException("Книга Excel повреждена.");
        var sheet=book.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault(s=>Format.Norm(s.Name?.Value??"")==Format.Norm(SheetName))
            ?? throw new InvalidDataException("В книге отсутствует лист «Дневник тренировок».");
        var part=book.GetPartById(sheet.Id!.Value!) as WorksheetPart??throw new InvalidDataException("Недоступен лист дневника.");
        var strings=book.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(s=>s.InnerText).ToArray()??[];
        bool use1904=book.Workbook.WorkbookProperties?.Date1904?.Value==true;
        var rows=new List<SourceLine>();
        using var reader=OpenXmlReader.Create(part);
        var merged=new List<(int Start,int End)>();
        int line=0;
        while(reader.Read())
        {
            if(reader.IsStartElement && reader.ElementType==typeof(MergeCell))
            {
                var range=((MergeCell)reader.LoadCurrentElement()!).Reference?.Value??"";
                var m=Regex.Match(range,@"^B(\d+):B(\d+)$",RegexOptions.CultureInvariant);
                if(m.Success && int.TryParse(m.Groups[1].Value,out int start) && int.TryParse(m.Groups[2].Value,out int end))merged.Add((start,end));
                continue;
            }
            if(!reader.IsStartElement || reader.ElementType!=typeof(SheetRow))continue;
            var row=(SheetRow)reader.LoadCurrentElement()!;line=(int)(row.RowIndex?.Value??(uint)(line+1));
            var cells=new string[7];Array.Fill(cells,"");int lastCol=0;
            foreach(var cell in row.Elements<Cell>())
            {
                var reference=cell.CellReference?.Value;int col=0;
                if(reference!=null) foreach(char c in reference.TakeWhile(char.IsAsciiLetter)) col=col*26+char.ToUpperInvariant(c)-'A'+1;
                lastCol=col==0?lastCol+1:col;
                if(lastCol is <1 or >7)continue;
                var raw=cell.CellValue?.InnerText??"";var type=cell.DataType?.Value;
                if(type==CellValues.SharedString && int.TryParse(raw,out int index) && index>=0 && index<strings.Length)raw=strings[index];
                else if(type==CellValues.InlineString)raw=cell.InlineString?.InnerText??"";
                else if(type==CellValues.Date && DateTime.TryParse(raw,Format.Inv,DateTimeStyles.RoundtripKind,out var date))
                    raw=date.ToString("yyyy-MM-dd",Format.Inv);
                else if(lastCol==1 && (type==null || type==CellValues.Number) && double.TryParse(raw,NumberStyles.Float,Format.Inv,out var serial) && serial is >=1 and <=120000)
                    raw=DateTime.FromOADate(serial+(use1904?1462:serial<60?1:0)).ToString("yyyy-MM-dd",Format.Inv);
                cells[lastCol-1]=raw;
            }
            // Q–R contain a programme legend. A solitary value in G is retained for review.
            var side=cells[6];
            Add(rows,line,cells[0],cells[1],cells[2],cells[3],side.Length==0?"":"G"+line+" = "+side);
        }
        var ranges=merged.OrderBy(r=>r.Start).ToArray();int region=0;
        var existing=rows.Select(r=>r.Line).ToHashSet();
        foreach(var row in rows)
        {
            while(region<ranges.Length && ranges[region].End<row.Line)region++;
            if(region<ranges.Length && ranges[region].Start<row.Line && row.Line<=ranges[region].End && existing.Contains(ranges[region].Start))
                row.MergedExerciseRow=ranges[region].Start;
        }
        return rows;
    }
    static List<SourceLine> Csv(Stream data)
    {
        using var sample=new StreamReader(data,new UTF8Encoding(false,true),detectEncodingFromByteOrderMarks:true,leaveOpen:true);
        var first=sample.ReadLine()??""; string sep=first.Contains('\t')?"\t":first.Contains(';')?";":",";
        data.Position=0;
        using var reader=new TextFieldParser(data,new UTF8Encoding(false,true),true,true);
        reader.TextFieldType=FieldType.Delimited; reader.SetDelimiters(sep); reader.HasFieldsEnclosedInQuotes=true;
        var rows=new List<SourceLine>();
        while(!reader.EndOfData)
        {
            var n=checked((int)reader.LineNumber); var a=reader.ReadFields()??[];
            string C(int col)=>a.ElementAtOrDefault(col)??"";
            Add(rows,n,C(0),C(1),C(2),C(3),string.IsNullOrWhiteSpace(C(6))?"":"G"+n+" = "+C(6));
        }
        return rows;
    }
    static bool Header(SourceLine row)
    {
        string b=Format.Norm(row.Exercise), c=Format.Norm(row.Result);
        return (b is "упражнение" or "exercise") || (b.Length==0 && c.StartsWith("вес") && c.Contains("подход"));
    }
    static string? Day(string s)
    {
        string[] formats=["yyyy-MM-dd","d.M.yyyy","d/M/yyyy","d-M-yyyy","d.M.yy","yyyy-MM-dd HH:mm:ss"];
        return DateTime.TryParseExact(s,formats,Format.Inv,DateTimeStyles.AllowWhiteSpaces,out var day)
            ? day.ToString("yyyy-MM-dd",Format.Inv) : null;
    }
    static bool Body(string s)=>Format.Norm(s) is "пресс без блинов" or "обратные скручивания на пресс" or "обратные скручивания" or "скручивания на полу" or "отжимания от пола";
    public static List<DiaryBlock> Parse(IEnumerable<SourceLine> rows)
    {
        var groups=new List<DiaryBlock>();var ordinals=new Dictionary<string,int>();
        var byLine=rows.ToDictionary(r=>r.Line);
        DiaryBlock? block=null;string exercise="";long totalSets=0;
        foreach(var row in rows.Where(r=>r.Include))
        {
            if (Header(row)) continue;
            if (block==null || row.DateCell.Length!=0)
            {
                var day=Day(row.DateCell.Trim());string dayKey=day??"undated";
                ordinals.TryGetValue(dayKey,out var index);ordinals[dayKey]=++index;
                block=new(){Day=day,Note=day==null?row.DateCell:"",Slot=dayKey+"/"+index,Line=row.Line};
                groups.Add(block);exercise="";
            }
            if (row.Exercise.Trim().Length!=0) exercise=row.Exercise.Trim();
            else if(row.MergedExerciseRow is int anchor && byLine.TryGetValue(anchor,out var parent))exercise=parent.Exercise.Trim();
            if (row.Exercise.Length==0 && row.Result.Length==0 && row.Note.Length==0 && row.SideCell.Length==0) continue;
            var raw=row.Result.Trim();var m=NumberResult.Match(raw);double? weight=null;int? reps=null,count=null,mins=null;
            string status="",name=exercise;
            if (m.Success)
            {
                weight=double.TryParse(m.Groups["w"].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,Format.Inv,out var w)?w:null;
                reps=int.TryParse(m.Groups["r"].Value,out var r)?r:null;
                count=int.TryParse(m.Groups["s"].Value,out var s)?s:null;
                if (weight==null || reps==null || count==null) status="Неполный результат";
            }
            else if (Weightless.Match(raw) is {Success:true} two && Body(exercise)
                     && int.TryParse(two.Groups[1].Value,out var r) && int.TryParse(two.Groups[2].Value,out var s))
            {reps=r;count=s;}
            else if(Cycling.Match(exercise) is {Success:true} bike && int.TryParse(bike.Groups[1].Value,out var minutes))
            {mins=minutes;name="Велосипед";status=raw.Length==0?"Продолжительность":"Продолжительность и заметка";}
            else status=raw is "" or "-" or "—"?"Результат не указан":"Текст или неоднозначный результат";
            if (weight>2000 || reps>10000 || count is <=0 or >100)
            { weight=null;reps=null;count=null;status="Значение вне диапазона"; }
            if (exercise==""){name="";status=count.HasValue?"Упражнение не указано":"Запись о тренировке";}
            else if(Format.Norm(exercise).StartsWith("была тренировка"))
            {name="";status="Запись о тренировке";}
            totalSets+=count??0;
            if (totalSets>300000) throw new InvalidDataException("Превышено 300 000 подходов за один импорт.");
            block.Entries.Add(new(row,name,weight,reps,count,mins,status));
        }
        return groups;
    }
    public static void Mark(List<SourceLine> rows)
    {
        foreach(var r in rows) r.Review=Header(r)?"Заголовок":"";
        foreach(var b in Parse(rows))
        {
            if(b.Day==null) { var start=rows.Find(r=>r.Line==b.Line); if(start!=null) start.Review="Дата неизвестна"; }
            foreach(var e in b.Entries)
                e.Source.Review=string.Join(" · ",new[]{b.Day==null?"Дата неизвестна":"",e.Status,e.Source.SideCell}.Where(x=>x.Length>0));
        }
    }
}

public sealed partial class Store
{
    public ImportResult ImportDiary(DiaryFile file)
    {
        var blocks=Diary.Parse(file.Rows);
        if(blocks.Count==0) throw new InvalidDataException("Выберите хотя бы одну запись для импорта.");
        return Write(db=>
        {
            if(db.Scalar("SELECT id FROM sources WHERE id=@p0",file.Digest)!=null) return new ImportResult(0,0,0,0,true);
            db.Exec("INSERT INTO sources VALUES(@p0,@p1,@p2,@p3)",file.Digest,file.Name,Format.Utc(),file.Bytes);
            int added=0,same=0,conflicts=0,setCount=0;
            var known=new Dictionary<string,Row>();var links=new Dictionary<int,string>();
            foreach(var group in blocks)
            {
                var digest=group.Digest;
                var prior=db.Rows("SELECT id,source_digest FROM workouts WHERE source_slot=@p0",group.Slot).FirstOrDefault();
                if(prior!=null)
                {
                    if(prior.Str("source_digest")==digest) same++; else conflicts++;
                    continue;
                }
                var wid=Format.Id();
                db.Exec("INSERT INTO workouts(id,day,title,state,notes,source_id,source_slot,source_digest) VALUES(@p0,@p1,@p2,'history',@p3,@p4,@p5,@p6)",
                    wid,group.Day,"Тренировка из дневника",group.Note,file.Digest,group.Slot,digest);
                links[group.Line]=wid; int pos=0;
                foreach(var e in group.Entries)
                {
                    links[e.Source.Line]=wid;Row? ex=null;
                    if(e.Name.Length!=0 && !known.TryGetValue(Format.Norm(e.Name),out ex))
                    {ex=Catalog.Resolve(db,e.Name);known[Format.Norm(e.Name)]=ex;}
                    var iid=Format.Id();
                    var notes=string.Join("\n",new[]{e.Source.Note,e.Source.SideCell}.Where(v=>v.Length>0));
                    db.Exec("INSERT INTO items(id,workout_id,pos,exercise_id,label,notes,raw_result,source_line,duration_min) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                        iid,wid,++pos,ex?.Str("id"),e.Name.Length==0?e.Source.Exercise:e.Name,notes,e.Source.Result,e.Source.Line,e.Minutes);
                    for(int i=1;i<=e.Count.GetValueOrDefault();i++)
                    {
                        InsertSet(db,iid,i,e.Weight,e.Reps,null,false,ex?.Str("basis")??"unknown",(int?)ex?.Num("implements"),ex?.Str("rep_basis")??"unknown",classified:false);setCount++;
                    }
                }
                added++;
            }
            foreach(var row in file.Rows)
                db.Exec("INSERT INTO import_lines VALUES(@p0,@p1,@p2,@p3)",file.Digest,row.Line,links.GetValueOrDefault(row.Line),row.Original);
            return new ImportResult(added,same,conflicts,setCount,false);
        });
    }
}
