using ScreenWatchAI.Services;

namespace ScreenWatchAI.Templates;

public static class TemplateRegistration
{
    static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){".hwpx",".xlsx",".xlsm",".docx",".hwp",".xls",".pdf"};
    public sealed record Result(int Added,int Duplicate,int Invalid);
    // Both the native picker and WebView2 drop objects use the same local validation.
    public static Result Add(List<TemplateItem> items,IEnumerable<string> paths)
    {
        int added=0,duplicate=0,invalid=0;
        foreach(var raw in paths){
            try{
                if(string.IsNullOrWhiteSpace(raw)||!Path.IsPathFullyQualified(raw)){invalid++;continue;}
                string path=Path.GetFullPath(raw);
                if(!Extensions.Contains(Path.GetExtension(path))||!File.Exists(path)){invalid++;continue;}
                if(items.Any(t=>string.Equals(t.Path,path,StringComparison.OrdinalIgnoreCase))){duplicate++;continue;}
                items.Add(new(Guid.NewGuid().ToString("N"),Path.GetFileNameWithoutExtension(path),path,Store.HashFile(path),""));
                added++;
            }catch(Exception){invalid++;}
        }
        return new(added,duplicate,invalid);
    }
}
