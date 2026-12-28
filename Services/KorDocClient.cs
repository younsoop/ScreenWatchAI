using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ScreenWatchAI.Services;
public static class KorDocClient
{
    public const string Version="4.25.86";
    static string Package=>Path.Combine(Store.Root,"KorDoc","node_modules","kordoc");
    static string? Entry()
    {
        try{
            using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(Package,"package.json")));
            var root=doc.RootElement;
            if(root.GetProperty("name").GetString()!="kordoc"||root.GetProperty("version").GetString()!=Version)return null;
            var bin=root.GetProperty("bin");var relative=bin.ValueKind==JsonValueKind.String?bin.GetString():bin.GetProperty("kordoc").GetString();
            if(string.IsNullOrWhiteSpace(relative))return null;
            var full=Path.GetFullPath(Path.Combine(Package,relative));
            if(!full.StartsWith(Path.GetFullPath(Package)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(full))return null;
            return full;
        }catch{return null;}
    }
    public static bool Available=>Entry()!=null;
    static async Task Run(string entry,string[] args,string cwd,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var start=new ProcessStartInfo("node.exe"){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add(entry);foreach(var arg in args)start.ArgumentList.Add(arg);
        using var proc=new Process{StartInfo=start};
        try{
            if(!proc.Start())throw new InvalidOperationException("KorDoc 실행 실패");
            var output=proc.StandardOutput.ReadToEndAsync(deadline.Token);
            var error=proc.StandardError.ReadToEndAsync(deadline.Token);
            await proc.WaitForExitAsync(deadline.Token);await output;await error;
            if(proc.ExitCode!=0)throw new InvalidOperationException("KorDoc 생성 또는 검증 실패 (코드 "+proc.ExitCode+")");
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(OperationCanceledException){throw new InvalidOperationException("KorDoc 처리 시간 초과");}
        catch(System.ComponentModel.Win32Exception){throw new InvalidOperationException("Node.js 20 이상 설치 및 PATH를 확인하세요.");}
        finally{try{if(!proc.HasExited)proc.Kill(true);}catch{}}
    }
    public static async Task Generate(string text,string destination,CancellationToken ct)
    {
        var entry=Entry()??throw new InvalidOperationException("KorDoc "+Version+" 설치 필요");
        if(File.Exists(destination))throw new InvalidOperationException("기존 파일은 덮어쓰지 않습니다.");
        var dir=Path.Combine(Store.Root,"KorDocTemp",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            // No automatic installs or remote checks; only local generate/validate commands.
            var input=Path.Combine(dir,"draft.md");var output=Path.Combine(dir,"report.hwpx");
            // Render user/AI text as text, not external image or HTML resource references.
            // Escape Markdown link/image brackets and HTML delimiters before generation.
            var safe=System.Text.RegularExpressions.Regex.Replace(text,@"[\\\[\]<>]",m=>"\\"+m.Value);
            await File.WriteAllTextAsync(input,safe,new UTF8Encoding(false),ct);
            await Run(entry,["generate",input,"--preset","보고서","-o",output],dir,ct);
            if(!File.Exists(output)||new FileInfo(output).Length==0)throw new InvalidOperationException("KorDoc 결과 파일 없음");
            await Run(entry,["validate",output],dir,ct);
            ct.ThrowIfCancellationRequested();File.Copy(output,destination,false);
        }finally{try{Directory.Delete(dir,true);}catch{}}
    }
}
