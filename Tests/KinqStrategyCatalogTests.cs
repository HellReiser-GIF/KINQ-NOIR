using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;
namespace ZapretManager.Tests;

public sealed class KinqStrategyCatalogTests
{
    private static readonly string Hash = KinqSplitVerifiedRelease.Profiles.First().Value.ToLowerInvariant();
    private const string RecipeScope="youtube";
    private static string Recipe(string scope=RecipeScope,string transport="tcp",string? source=null) =>
        $$"""{"source":"{{source??Hash}}","scope":"{{scope}}","transport":"{{transport}}"}""";
    private static string Payload(int sequence=2,string? entries=null,string platform="windows",string engine="2.0.0") =>
        $$"""{"schema":1,"sequence":{{sequence}},"platform":"{{platform}}","engine":"{{engine}}","minApp":"1.3.3","maxApp":"1.3.9","entries":[{{entries??Recipe()}}]}""";
    private static byte[] Sign(RSA key,string body,bool badHash=false,bool badSignature=false)
    {
        var bytes=Encoding.UTF8.GetBytes(body);
        var signature=key.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        if(badSignature)signature[0]^=1;
        return JsonSerializer.SerializeToUtf8Bytes(new {
            payload=Convert.ToBase64String(bytes),
            sha256=badHash?new string('0',64):Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            signature=Convert.ToBase64String(signature)});
    }
    [Fact]
    public void TypedRecipeAndSignedAtomicFallbackPreserveFloor()
    {
        using var key=RSA.Create(3072);
        var pub=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var candidate=KinqStrategyCatalog.Verify(Sign(key,Payload()),pub,1,"1.3.3");
        Assert.Equal(2,candidate.Sequence);
        Assert.True(candidate.Recipes.Single().TcpOnly);
        Assert.Equal("youtube",candidate.Recipes.Single().Scope);
        Assert.Contains("googlevideo.com",KinqStrategyCatalog.Scope(candidate.Recipes.Single()));
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            var state=new KinqStrategyCatalog.Saved(2,true,Convert.ToBase64String(candidate.Envelope),Array.Empty<string>());
            KinqStrategyCatalog.Save(path,state);
            Assert.Equal(state.Floor,KinqStrategyCatalog.Load(path,pub)!.Floor);
            KinqStrategyCatalog.Save(path,state with {Enabled=false});
            var restored=KinqStrategyCatalog.Load(path,pub)!;
            Assert.False(restored.Enabled); Assert.Equal(2,restored.Floor);
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(key,Payload()),pub,restored.Floor,"1.3.3"));
        } finally {File.Delete(path);}
    }
    [Fact]
    public void SignatureAndHashRequired()
    {
        using var key=RSA.Create(3072);using var wrong=RSA.Create(3072);
        var pub=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(key,Payload(),badHash:true),pub,0,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(key,Payload(),badSignature:true),pub,0,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(wrong,Payload()),pub,0,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(new byte[KinqStrategyCatalog.MaximumBytes+1],pub,0,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(key,Payload()),"",0,"1.3.3"));
    }
    [Fact]
    public void RejectsSchemasVersionsDuplicatesAndUnsafeRecipesEvenWhenSigned()
    {
        using var key=RSA.Create(3072);
        var pub=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        foreach(var payload in new[] {
            Payload(platform:"android"),Payload(engine:"2.0.1"),Payload(entries:Recipe("all")),
            Payload(entries:Recipe(transport:"udp")),Payload(entries:Recipe(source:new string('f',64))),
            Payload(entries:Recipe()+","+Recipe()),Payload(entries:Recipe().Replace("}",",\"bat\":\"cmd.exe\"}")),
            Payload().Replace("\"schema\":1","\"schema\":1,\"schema\":1"),
            Payload(entries:string.Join(",",Enumerable.Repeat(Recipe(),33))),
            Payload().Replace("1.3.3","1.4.0")
        })Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Sign(key,payload),pub,0,"1.3.3"));
    }
    [Fact]
    public async Task PinnedCatalogueKeyAndBoundedResponse()
    {
        Assert.True(KinqStrategyCatalog.Available);
        var keyBytes=Convert.FromBase64String(KinqStrategyCatalog.TrustedSpkiBase64);
        Assert.Equal("206c55adcb341440ac2de7272a3b0a5f8fbeb41e4783620bb779e5421f6f4908",Convert.ToHexString(SHA256.HashData(keyBytes)).ToLowerInvariant());
        using var trusted=RSA.Create();
        trusted.ImportSubjectPublicKeyInfo(keyBytes,out int read);
        Assert.Equal(keyBytes.Length,read);
        Assert.Equal(4096,trusted.KeySize);
        using var failed=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>KinqStrategyCatalog.ReadResponseAsync(failed,CancellationToken.None));
        using var ok=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {Content=new System.Net.Http.ByteArrayContent(new byte[1])};
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>KinqStrategyCatalog.ReadResponseAsync(ok,cancel.Token));
        using var large=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {Content=new System.Net.Http.ByteArrayContent(new byte[KinqStrategyCatalog.MaximumBytes+1])};
        await Assert.ThrowsAsync<InvalidDataException>(()=>KinqStrategyCatalog.ReadResponseAsync(large,CancellationToken.None));
    }
}
