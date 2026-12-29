using System.Text.Json;

namespace ScreenWatchAI.Services;

// Fixed stage/outcome codes only. No exception message, file name, model, image, prompt or result.
public static class AnalysisDiagnostics
{
    public static void Write(string root,string stage,string outcome,long elapsedMs)
    {
        try{
            if(stage is not ("capture" or "catalog" or "analysis" or "format" or "done")||
               outcome is not ("start" or "ok" or "review" or "failed" or "timeout" or "cancelled" or "retry"))return;
            Directory.CreateDirectory(root);
            var file=Path.Combine(root,"analysis-diagnostics.jsonl");
            if(File.Exists(file)&&new FileInfo(file).Length>256*1024)File.Delete(file);
            File.AppendAllText(file,JsonSerializer.Serialize(new{utc=DateTime.UtcNow,stage,outcome,elapsedMs})+Environment.NewLine);
        }catch{} // diagnostics must never block analysis
    }
}
