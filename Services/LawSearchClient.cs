using System.Xml;
using System.Xml.Linq;

namespace ScreenWatchAI.Services;
public static class LawSearchClient
{
    public record Entry(string Name,string Mst,string EffectiveDate,string Status);
    public static Entry[] Parse(string xml)
    {
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2_000_000});
        var doc=XDocument.Load(reader);
        if(doc.Root?.Name.LocalName!="LawSearch")throw new InvalidOperationException("법제처 응답 확인 실패 · OC, 공인 IP 및 이용 권한을 확인하세요.");
        string V(XElement e,string name)=>e.Elements().FirstOrDefault(x=>x.Name.LocalName==name)?.Value.Trim()??"";
        var total=V(doc.Root,"totalCnt");
        if(!int.TryParse(total,out var n)||n<0)throw new InvalidOperationException("법제처 검색 응답 확인 실패");
        var rows=doc.Root.Elements().Where(e=>e.Name.LocalName=="law")
            .Select(e=>new Entry(V(e,"법령명한글"),V(e,"법령일련번호"),V(e,"시행일자"),V(e,"현행연혁코드")))
            .Where(e=>e.Name.Length>0&&System.Text.RegularExpressions.Regex.IsMatch(e.Mst,@"^\d{1,12}$")).Take(20).ToArray();
        if(n>0&&rows.Length==0)throw new InvalidOperationException("법령 목록 형식을 확인할 수 없습니다.");
        return rows;
    }
    public static async Task<Entry[]> Search(string oc,string query,CancellationToken ct)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(20)};
        var url="https://www.law.go.kr/DRF/lawSearch.do?target=law&type=XML&display=20&search=1&OC="+Uri.EscapeDataString(oc)+"&query="+Uri.EscapeDataString(query);
        try{
            using var response=await http.GetAsync(url,ct);response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(ct));
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(InvalidOperationException){throw;}
        catch{throw new InvalidOperationException("법제처 연결 또는 응답 실패 · OC 및 등록 공인 IP를 확인하세요.");}
    }
}
