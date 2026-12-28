using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenWatchAI.Services;

// Only public release metadata and official release assets are requested. No user data is sent.
public sealed class UpdateClient : IDisposable
{
    public const string Repository = "younsoop/ScreenWatchAI";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
    const long MaxInstallerBytes = 500L * 1024 * 1024;
    readonly HttpClient http;
    public static Version CurrentVersion
    {
        get {
            var v=typeof(UpdateClient).Assembly.GetName().Version ?? new Version(0,0,0);
            return new Version(v.Major,v.Minor,Math.Max(v.Build,0));
        }
    }
    public sealed record Release(Version Version,string Tag,string InstallerName,long Size,string ChecksumName);
    public UpdateClient(HttpMessageHandler? handler=null)
    {
        http=new HttpClient(handler ?? new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false},true);
        http.Timeout=TimeSpan.FromMinutes(5);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenWatchAI/"+CurrentVersion);
    }
    public async Task<Release?> CheckAsync(CancellationToken ct)
    {
        using var response=await http.GetAsync(Latest,HttpCompletionOption.ResponseHeadersRead,ct);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        return ParseRelease(await ReadText(response,2*1024*1024,ct),CurrentVersion);
    }
    public static Release? ParseRelease(string json,Version current)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())return null;
        string tag=root.GetProperty("tag_name").GetString()??"";
        if(!Regex.IsMatch(tag,@"^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$") ||
           !Version.TryParse(tag[1..],out var version))throw new InvalidOperationException("릴리스 버전 형식이 올바르지 않습니다.");
        var installed=new Version(current.Major,current.Minor,Math.Max(0,current.Build));
        if(version<=installed)return null;
        string setup="ScreenWatchAI_"+tag+"_Setup.exe";
        string checksum=setup+".sha256";
        long size=0;int installers=0,hashes=0;
        foreach(var asset in root.GetProperty("assets").EnumerateArray()){
            var name=asset.GetProperty("name").GetString();
            if(name!=setup&&name!=checksum)continue;
            if(asset.GetProperty("state").GetString()!="uploaded")continue;
            // Never trust a URL supplied by external metadata; derive it from this fixed repository.
            if(asset.GetProperty("browser_download_url").GetString()!=AssetUri(tag,name!).AbsoluteUri)
                throw new InvalidOperationException("릴리스 파일 주소를 확인할 수 없습니다.");
            if(name==setup){installers++;size=asset.GetProperty("size").GetInt64();}
            else hashes++;
        }
        if(installers!=1||hashes!=1||size<1||size>MaxInstallerBytes)
            throw new InvalidOperationException("검증 가능한 설치파일 또는 SHA-256 파일이 없습니다.");
        return new(version,tag,setup,size,checksum);
    }
    static Uri AssetUri(string tag,string name)=>new(ReleasesPage+"/download/"+tag+"/"+name);
    static bool AllowedAssetUri(Uri uri)=>uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo.Length==0 &&
        (uri.Host=="github.com"||uri.Host=="release-assets.githubusercontent.com"||uri.Host=="objects.githubusercontent.com"||uri.Host=="github-releases.githubusercontent.com");
    async Task<HttpResponseMessage> GetAsset(Uri uri,CancellationToken ct)
    {
        for(int i=0;i<5;i++){
            if(!AllowedAssetUri(uri))throw new InvalidOperationException("허용되지 않은 업데이트 다운로드 주소입니다.");
            var result=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)result.StatusCode is 301 or 302 or 303 or 307 or 308){
                var target=result.Headers.Location;result.Dispose();
                if(target==null)throw new InvalidOperationException("다운로드 주소가 없습니다.");
                uri=target.IsAbsoluteUri?target:new Uri(uri,target);
                continue;
            }
            try{result.EnsureSuccessStatusCode();return result;}catch{result.Dispose();throw;}
        }
        throw new InvalidOperationException("다운로드 리디렉션 한도 초과");
    }
    static async Task<string> ReadText(HttpResponseMessage response,int limit,CancellationToken ct)
    {
        if(response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("릴리스 정보 크기 초과");
        await using var src=await response.Content.ReadAsStreamAsync(ct);
        using var dst=new MemoryStream();
        var buf=new byte[8192];
        int count;
        while((count=await src.ReadAsync(buf.AsMemory(),ct))>0){
            if(dst.Length+count>limit)throw new InvalidOperationException("릴리스 정보 크기 초과");
            dst.Write(buf,0,count);
        }
        return Encoding.UTF8.GetString(dst.ToArray()).TrimStart('\uFEFF');
    }
    public static string ParseChecksum(string content,string name)
    {
        var m=Regex.Match(content.Trim(),@"\A([a-fA-F0-9]{64})[ \t]+\*?"+Regex.Escape(name)+@"\z");
        if(!m.Success)throw new InvalidOperationException("SHA-256 검증 정보가 올바르지 않습니다.");
        return m.Groups[1].Value.ToUpperInvariant();
    }
    public static bool VerifyFile(string path,string expected)=>string.Equals(Store.HashFile(path),expected,StringComparison.OrdinalIgnoreCase);
    public async Task<string> DownloadAsync(Release release,CancellationToken ct,Action<int> progress)
    {
        // No caller-provided path or URL is accepted.
        if(release.Tag!="v"+release.Version || release.InstallerName!="ScreenWatchAI_"+release.Tag+"_Setup.exe" ||
           release.ChecksumName!=release.InstallerName+".sha256" || release.Size<1 || release.Size>MaxInstallerBytes)
            throw new InvalidOperationException("설치파일 정보 오류");
        using var checksumResponse=await GetAsset(AssetUri(release.Tag,release.ChecksumName),ct);
        var hash=ParseChecksum(await ReadText(checksumResponse,4096,ct),release.InstallerName);
        string folder=Path.Combine(Store.Root,"Updates",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,release.InstallerName);
        try{
            using(var response=await GetAsset(AssetUri(release.Tag,release.InstallerName),ct)){
                if(response.Content.Headers.ContentLength is long len && len!=release.Size)
                    throw new InvalidOperationException("설치파일 크기가 일치하지 않습니다.");
                await using var src=await response.Content.ReadAsStreamAsync(ct);
                await using var dst=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                var buffer=new byte[65536];long total=0;int n,last=-1;
                while((n=await src.ReadAsync(buffer.AsMemory(),ct))>0){
                    total+=n;if(total>release.Size)throw new InvalidOperationException("설치파일 크기 초과");
                    await dst.WriteAsync(buffer.AsMemory(0,n),ct);
                    int percent=(int)(total*100/release.Size);
                    if(percent!=last){last=percent;progress(percent);}
                }
                if(total!=release.Size)throw new InvalidOperationException("설치파일 다운로드가 완료되지 않았습니다.");
            }
            ct.ThrowIfCancellationRequested();
            if(!await Task.Run(()=>VerifyFile(file,hash),ct))throw new InvalidOperationException("설치파일 SHA-256 불일치 · 실행하지 않습니다.");
            ct.ThrowIfCancellationRequested();
            return file;
        }catch{try{Directory.Delete(folder,true);}catch{}throw;}
    }
    public void Dispose()=>http.Dispose();
}
