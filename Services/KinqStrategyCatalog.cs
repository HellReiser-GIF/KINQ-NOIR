using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZapretManager.Services;

// Data only: the signed source digest is looked up in the bundled trust list.
// A scope and transport are enums. The existing offline, verified Smart Split compiler
// creates the BAT locally; catalog JSON never contains executable text, paths or hosts.
internal static class KinqStrategyCatalog
{
    internal const string Url = "https://raw.githubusercontent.com/HellReiser-GIF/KINQ-NOIR/main/updates/strategy-catalog.json";
    // Owner-approved separate RSA-4096 catalogue key; public SPKI SHA-256: 206c55adcb341440ac2de7272a3b0a5f8fbeb41e4783620bb779e5421f6f4908
    // CI must never replace it with a test key; never import a key from the network or catalog itself.
    internal const string TrustedSpkiBase64 = "MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA1sP2H5ypR0aIRvdEPHgDBlhRAE9a8afU7oUXgciWFbFaO7fIxwBfx/qWAfiqgIFYeQmDS3UjOuPQFfwRiam8cewtKM+9AEJUBP94jCFPTjCL+hsmybiV9pEvIvagNWJwKBZuSJUmUefz/DHiSqS4HAkDRkMZlcF3WgKsalEXsS0TFjsIeJqP3TRlzGCtkd6Ri01U/7mnJNH9wHjbUEgB/OF74APhrcatBoq2kUq/b7zGL3r+G0Hj0t68EWq/i0ZvYvrHaShLUP7OEbVMn0Uk4ynggnHeLSZy2l0mZP83ETrYdSiwKMmgkQTPyTvbZOXGnpW6m3Bx/spxdbxTvWoGpaO9zjB/mztRsotBfHCs52qeJEpM4G9RBG6C+CEgsJ0RuH+i5k4zgtCcqBDT/dylgPo3jecpUhx6dxBiX5acrOxI79Rf/9U+SVp8WMzQPV/pR885EzGxu55ViIy4aaIqoEnrKTP+brtgzfKqvrTbGRgryQWeVeox8taPlAJb4yFmXF+5euHfBeCb9Jy+ayNyVfc0VPCUFdGu9J5koAobfTnkXUkxtxi4uTGRfPpZA4IqbNVdUC+XQTi3hsLdosYAJqqbqWnwU5xXOkOEPfRQQ/qje+12UsfaAGtZ80CRuS5kp4sDqGqu6nHiUtTCQFIyWLroGb2YJxLiI3leb1tBLCUCAwEAAQ==";
    internal const int MaximumBytes = 65536;
    internal const int MaximumEntries = 32;
    internal const string EngineVersion = "2.0.0";
    internal sealed record Recipe(string Source, string Scope, bool TcpOnly);
    internal sealed record Verified(int Sequence, Recipe[] Recipes, byte[] Envelope);
    internal sealed record Saved(int Floor, bool Enabled, string Envelope, string[] Managed);
    internal static bool Available => TrustedSpkiBase64.Length != 0;

    private static InvalidDataException Bad() => new("Недействительный или несовместимый подписанный каталог стратегий.");
    private static JsonElement Object(JsonElement e, params string[] exact)
    {
        if(e.ValueKind != JsonValueKind.Object) throw Bad();
        var props = e.EnumerateObject().Select(x => x.Name).ToArray();
        if(props.Length != exact.Length || props.Distinct(StringComparer.Ordinal).Count() != props.Length ||
            !props.ToHashSet(StringComparer.Ordinal).SetEquals(exact)) throw Bad();
        return e;
    }
    private static string String(JsonElement e, string key) =>
        e.GetProperty(key).ValueKind == JsonValueKind.String ? e.GetProperty(key).GetString()! : throw Bad();
    private static int Int(JsonElement e, string key) =>
        e.GetProperty(key).ValueKind == JsonValueKind.Number && e.GetProperty(key).TryGetInt32(out int n) ? n : throw Bad();
    private static Version Semantic(string s) => Regex.IsMatch(s, @"\A(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\z") && Version.TryParse(s,out var v) ? v : throw Bad();
    private static byte[] Base64(string s,int max)
    {
        var b=Convert.FromBase64String(s);
        if(b.Length==0 || b.Length>max || Convert.ToBase64String(b)!=s) throw Bad();
        return b;
    }
    internal static Verified Verify(byte[] envelope, string spki, int floor, string? clientVersion)
    {
        if(envelope.Length is < 1 or > MaximumBytes || string.IsNullOrEmpty(spki)) throw Bad();
        using var outer=JsonDocument.Parse(envelope,new JsonDocumentOptions{MaxDepth=8});
        var obj=Object(outer.RootElement,"payload","sha256","signature");
        var payload=Base64(String(obj,"payload"),MaximumBytes/2);
        var sha=String(obj,"sha256");
        if(!Regex.IsMatch(sha,@"\A[a-f0-9]{64}\z") ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(sha),SHA256.HashData(payload))) throw Bad();
        using var rsa=RSA.Create();
        var key=Base64(spki,4096); rsa.ImportSubjectPublicKeyInfo(key,out int read);
        if(read!=key.Length || rsa.KeySize<3072 || rsa.KeySize>4096 ||
            !rsa.VerifyData(payload,Base64(String(obj,"signature"),512),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1)) throw Bad();
        using var doc=JsonDocument.Parse(payload,new JsonDocumentOptions{MaxDepth=8});
        var root=Object(doc.RootElement,"schema","sequence","platform","engine","minApp","maxApp","entries");
        var sequence=Int(root,"sequence");
        if(Int(root,"schema")!=1 || sequence<1 || sequence>999999999 || sequence<=floor ||
            String(root,"platform")!="windows" || String(root,"engine")!=EngineVersion) throw Bad();
        var min=Semantic(String(root,"minApp")); var max=Semantic(String(root,"maxApp"));
        if(min>max)throw Bad();
        if(clientVersion is not null)
        {
            var app=Semantic(clientVersion);
            if(app<min || app>max)throw Bad();
        }
        var entries=root.GetProperty("entries");
        if(entries.ValueKind!=JsonValueKind.Array || entries.GetArrayLength() is <1 or >MaximumEntries) throw Bad();
        var recipes=new List<Recipe>(); var unique=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in entries.EnumerateArray())
        {
            var e=Object(entry,"source","scope","transport");
            var digest=String(e,"source"); var scope=String(e,"scope"); var transport=String(e,"transport");
            if(!Regex.IsMatch(digest,@"\A[a-f0-9]{64}\z") || scope is not ("youtube" or "discord") ||
                transport is not ("tcp" or "dual") || !unique.Add($"{digest}/{scope}/{transport}")) throw Bad();
            var source=KinqSplitVerifiedRelease.Profiles.SingleOrDefault(p=>p.Value.Equals(digest,StringComparison.OrdinalIgnoreCase)).Key;
            if(source is null) throw Bad();
            recipes.Add(new Recipe(source,scope,transport=="tcp"));
        }
        return new Verified(sequence,recipes.ToArray(),envelope.ToArray());
    }
    internal static string Scope(Recipe r) => r.Scope=="youtube"
        ? "youtube.com\nyoutu.be\ngooglevideo.com\nytimg.com"
        : "discord.com\ndiscord.gg\ndiscordapp.com\ndiscordapp.net";
    internal static Saved? Load(string path,string spki)
    {
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>MaximumBytes*2)throw Bad();
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var state=Object(doc.RootElement,"Floor","Enabled","Envelope","Managed");
        var floor=Int(state,"Floor");
        var enabled=state.GetProperty("Enabled").GetBoolean();
        var env=String(state,"Envelope");
        if(floor<1 || Verify(Base64(env,MaximumBytes),spki,floor-1,null).Sequence!=floor)throw Bad();
        var managed=state.GetProperty("Managed");
        if(managed.ValueKind!=JsonValueKind.Array || managed.GetArrayLength()>200)throw Bad();
        var ids=managed.EnumerateArray().Select(e=>e.ValueKind==JsonValueKind.String?e.GetString()!:throw Bad()).ToArray();
        if(ids.Any(id=>!Regex.IsMatch(id,@"\Akinq-split-[a-f0-9]{20}\.bat\z")) || ids.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=ids.Length)throw Bad();
        return new Saved(floor,enabled,env,ids);
    }
    internal static void Save(string path,Saved saved) => AtomicFile.Write(path,JsonSerializer.SerializeToUtf8Bytes(saved));
    internal static async Task<byte[]> FetchAsync(CancellationToken token)
    {
        if(!Available)throw new InvalidOperationException("Каталог ещё не опубликован: ожидается отдельный доверенный ключ.");
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
        client.Timeout=TimeSpan.FromSeconds(15);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request=new HttpRequestMessage(HttpMethod.Get,Url);
        request.Headers.UserAgent.ParseAdd("KINQ-NOIR-strategies");
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
        return await ReadResponseAsync(response,timeout.Token);
    }
    internal static async Task<byte[]> ReadResponseAsync(HttpResponseMessage response,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(response.StatusCode!=HttpStatusCode.OK)throw new InvalidOperationException("Подписанный каталог недоступен. Текущие стратегии сохранены.");
        if(response.Content.Headers.ContentLength>MaximumBytes)throw Bad();
        using var stream=await response.Content.ReadAsStreamAsync(token);
        using var bytes=new MemoryStream(); var buffer=new byte[4096];
        int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),token))!=0)
        {
            if(bytes.Length+n>MaximumBytes)throw Bad(); bytes.Write(buffer,0,n);
        }
        token.ThrowIfCancellationRequested(); return bytes.ToArray();
    }
}
