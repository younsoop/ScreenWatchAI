using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScreenWatchAI.AI;

namespace ScreenWatchAI.Services;
public record TemplateItem(string Id, string Name, string Path, string Hash, string Keywords)
{
    public string? DirectText { get; init; }
    public string DirectGuide { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDirect => DirectText is not null;
}
public record HistoryItem(DateTime At, string Task, string Provider, string? TemplateId);
public sealed class Settings
{
    public string Model { get; set; } = "";
    public string Provider { get; set; } = "auto";
    public int RoutingVersion { get; set; }
    public string GeminiModel { get; set; } = "gemini-3.1-flash-lite";
    public string Hotkey { get; set; } = "Ctrl+Shift+S";
    public string Selection { get; set; } = "recommend";
    public bool StartInTray { get; set; } = true;
    public bool CheckUpdatesOnStart { get; set; } = true;
    public bool Topmost { get; set; }
    public bool PositionLocked { get; set; }
    public int OpacityPercent { get; set; } = 100;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public string LastView { get; set; } = "mini";
    public string LastTask { get; set; } = "정리";
    public string LastTemplateId { get; set; } = "";
    public bool AutoAnalysis { get; set; } = true;
    public int CaptureAutomationVersion { get; set; }
    public int AnalysisTimeoutSeconds { get; set; } = 180;
    public bool AutoCloudFree { get; set; }
    public bool GeminiPaid { get; set; }
    public bool ChatGptPaid { get; set; }
    public bool ClaudePaid { get; set; }
    public string ChatGptModel { get; set; } = "gpt-5.4-mini";
    public string ClaudeModel { get; set; } = "claude-haiku-4-5-20251001";
    // Legacy single guide is retained for migration and backward compatibility.
    public string Guide { get; set; } = AnalysisGuides.Defaults()["정리"];
    public Dictionary<string,string>? TaskGuides { get; set; }
    public string GuideFor(string task)=>AnalysisGuides.Get(TaskGuides,task);
    public List<TemplateItem> Templates { get; set; } = [];
    public List<HistoryItem> History { get; set; } = [];
}
public sealed class Store
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenWatchAI");
    private readonly string config = Path.Combine(Root, "settings.json");
    private readonly string key = Path.Combine(Root, "gemini.dpapi");
    public Settings Data { get; }
    public Store()
    {
        Directory.CreateDirectory(Root);
        try { Data = File.Exists(config) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(config)) ?? new() : new(); }
        catch { Data = new(); }
        if(Data.TaskGuides==null){
            Data.TaskGuides=AnalysisGuides.Migrate(Data.Guide);
            try{Save();}catch{}
        }else Data.TaskGuides=AnalysisGuides.Normalize(Data.TaskGuides);
        // Migrate old per-provider preferences once to the requested automatic order.
        if(Data.RoutingVersion<1 || !AnalysisRouter.ValidMode(Data.Provider)){Data.Provider="auto";Data.RoutingVersion=1;try{Save();}catch{}}
        if(Data.CaptureAutomationVersion<1){Data.AutoAnalysis=true;Data.CaptureAutomationVersion=1;try{Save();}catch{}}
        Data.AnalysisTimeoutSeconds=AnalysisRouter.NormalizeTimeout(Data.AnalysisTimeoutSeconds);
    }
    public void Save()
    {
        var tmp = config+".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, config, true);
    }
    private string LawKeyPath => Path.Combine(Root,"law-oc.dpapi");
    public bool HasLawKey => File.Exists(LawKeyPath);
    public void SaveLawKey(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>200)throw new InvalidOperationException("법제처 OC 인증값을 확인하세요.");
        var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()),null,DataProtectionScope.CurrentUser);
        File.WriteAllBytes(LawKeyPath+".tmp",encrypted);File.Move(LawKeyPath+".tmp",LawKeyPath,true);
    }
    public string LoadLawKey()
    {
        if(!HasLawKey)return "";
        try{
            var plain=ProtectedData.Unprotect(File.ReadAllBytes(LawKeyPath),null,DataProtectionScope.CurrentUser);
            try{return Encoding.UTF8.GetString(plain);}finally{CryptographicOperations.ZeroMemory(plain);}
        }catch{throw new InvalidOperationException("법제처 OC 복호화 실패. 다시 등록하세요.");}
    }
    public void DeleteLawKey()=>File.Delete(LawKeyPath);
    public bool HasKey => File.Exists(key);
    public void SaveKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("API 키를 입력하세요.");
        var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(key+".tmp", encrypted); File.Move(key+".tmp", key, true);
    }
    public string LoadKey()
    {
        if(!HasKey)return "";
        try{
            var plain=ProtectedData.Unprotect(File.ReadAllBytes(key),null,DataProtectionScope.CurrentUser);
            try{return Encoding.UTF8.GetString(plain);}finally{CryptographicOperations.ZeroMemory(plain);}
        }catch{throw new InvalidOperationException("Gemini API 키 복호화 실패. 환경설정에서 다시 등록하세요.");}
    }
    public void DeleteKey() => File.Delete(key);
    string ExternalKeyPath(string provider)=>Path.Combine(Root,provider switch{"chatgpt"=>"openai.dpapi","claude"=>"claude.dpapi",_=>throw new InvalidOperationException("지원하지 않는 AI 키")});
    public bool HasExternalKey(string provider)=>File.Exists(ExternalKeyPath(provider));
    public void SaveExternalKey(string provider,string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>4096||value.Any(char.IsControl))throw new InvalidOperationException("API 키를 확인하세요.");
        var path=ExternalKeyPath(provider);
        var bytes=Encoding.UTF8.GetBytes(value.Trim());
        try{File.WriteAllBytes(path+".tmp",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));File.Move(path+".tmp",path,true);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    public string LoadExternalKey(string provider)
    {
        if(!HasExternalKey(provider))return "";
        try{var plain=ProtectedData.Unprotect(File.ReadAllBytes(ExternalKeyPath(provider)),null,DataProtectionScope.CurrentUser);
            try{return Encoding.UTF8.GetString(plain);}finally{CryptographicOperations.ZeroMemory(plain);}
        }catch{throw new InvalidOperationException("AI API 키 복호화 실패 · 다시 등록하세요.");}
    }
    public void DeleteExternalKey(string provider)=>File.Delete(ExternalKeyPath(provider));
    public void Log(string task, string provider, string? templateId)
    {
        // Personal data, screenshots, prompts and generated contents are never persisted.
        Data.History.Insert(0, new(DateTime.Now, task, provider, templateId));
        if (Data.History.Count > 100) Data.History.RemoveRange(100, Data.History.Count-100);
        Save();
    }
    public static string HashFile(string path) { using var f = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(f)); }
}
