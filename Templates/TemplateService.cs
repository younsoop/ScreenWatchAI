using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ScreenWatchAI.Services;
namespace ScreenWatchAI.Templates;
public static partial class TemplateService
{
    [GeneratedRegex(@"(?<!\{)(?:\{\{(?<field>[\p{L}\p{N}_ .()-]{1,80})\}\}|\{(?<field>[\p{L}\p{N}_ .()-]{1,80})\})(?!\})")]
    internal static partial Regex Tokens();
    public static readonly string[] Supported = [".hwpx",".docx",".xlsx",".xlsm"];
    static bool Target(string name,string ext)=>ext switch {
        ".hwpx"=>Regex.IsMatch(name,@"^Contents/section\d+\.xml$"),
        ".docx"=>name=="word/document.xml",
        ".xlsx" or ".xlsm"=>name=="xl/sharedStrings.xml"||Regex.IsMatch(name,@"^xl/worksheets/sheet\d+\.xml$"),
        _=>false};
    static IEnumerable<XElement> TextElements(XDocument doc,string ext) => doc.Descendants().Where(e=>e.Name.LocalName=="t" && !e.HasElements &&
        (ext is not (".xlsx" or ".xlsm") || e.Ancestors().Any(a=>a.Name.LocalName is "si" or "is")));
    static XDocument Read(ZipArchiveEntry entry)
    {
        if(entry.Length>32*1024*1024)throw new InvalidOperationException("서식 XML이 너무 큽니다.");
        using var stream=entry.Open();using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32*1024*1024});
        return XDocument.Load(reader,LoadOptions.PreserveWhitespace);
    }
    public static string[] Scan(TemplateItem item)=>item.IsDirect?DirectTemplateService.Fields(item.DirectText!):Scan(item.Path);
    public static string[] Scan(string path)
    {
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(!Supported.Contains(ext))return [];
        using var zip=ZipFile.OpenRead(path);
        return zip.Entries.Where(e=>Target(e.FullName,ext)).SelectMany(e=>TextElements(Read(e),ext))
            .SelectMany(e=>Tokens().Matches(e.Value).Cast<Match>()).Select(m=>m.Groups["field"].Value).Distinct().ToArray();
    }
    public static void Fill(TemplateItem item,string destination,Dictionary<string,string> values)
    {
        if(item.IsDirect)throw new InvalidOperationException("직접 입력 서식은 결과 복사 또는 파일 저장을 이용하세요.");
        if(Store.HashFile(item.Path)!=item.Hash)throw new InvalidOperationException("원본 서식이 변경되었습니다. 다시 등록하세요.");
        if(string.Equals(Path.GetFullPath(item.Path),Path.GetFullPath(destination),StringComparison.OrdinalIgnoreCase)||
            Path.GetExtension(item.Path).ToLowerInvariant()!=Path.GetExtension(destination).ToLowerInvariant())
            throw new InvalidOperationException("원본을 덮어쓰거나 확장자를 변경할 수 없습니다.");
        var fields=Scan(item.Path);
        if(fields.Length==0||fields.Any(f=>!values.ContainsKey(f)))throw new InvalidOperationException("입력 항목이 없거나 일부 항목이 누락되었습니다.");
        var tmp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.Copy(item.Path,tmp);
            using(var zip=ZipFile.Open(tmp,ZipArchiveMode.Update)){
                var ext=Path.GetExtension(item.Path).ToLowerInvariant();
                foreach(var entry in zip.Entries.Where(e=>Target(e.FullName,ext)).ToArray()){
                    var doc=Read(entry);bool changed=false;
                    foreach(var t in TextElements(doc,ext)){
                        var before=t.Value;var after=Tokens().Replace(before,m=>values[m.Groups["field"].Value]);
                        if(before==after)continue;t.Value=after;changed=true;
                    }
                    if(!changed)continue;
                    var name=entry.FullName;entry.Delete();var updated=zip.CreateEntry(name);
                    using var stream=updated.Open();doc.Save(stream,SaveOptions.DisableFormatting);
                }
            }
            File.Move(tmp,destination,false);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static void NewDocx(string file,string text)
    {
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create)){
                void Add(string name,string content){using var w=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));w.Write(content);}
                Add("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
                Add("_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var body=new XElement(w+"body",text.Replace("\r","").Split('\n').Select(line=>new XElement(w+"p",new XElement(w+"r",new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),line)))));
                body.Add(new XElement(w+"sectPr",new XElement(w+"pgSz",new XAttribute(w+"w","11906"),new XAttribute(w+"h","16838")),new XElement(w+"pgMar",new XAttribute(w+"top","1134"),new XAttribute(w+"bottom","1134"),new XAttribute(w+"left","1134"),new XAttribute(w+"right","1134"))));
                Add("word/document.xml",new XDocument(new XElement(w+"document",body)).ToString(SaveOptions.DisableFormatting));
            }
            File.Move(temp,file,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
