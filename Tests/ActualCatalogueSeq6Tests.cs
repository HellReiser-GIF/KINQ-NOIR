using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;

public sealed class ActualCatalogueSeq6Tests
{
    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,file));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static string Pin => KinqStrategyCatalog.TrustedSpkiBase64;
    private const string EnvelopeHash="23bbab88e179756ccc25b08fa807e829a5b2ab2a3779f75fe1c67f419c820133";
    private const string PayloadHash="39369d2805412f18041258e611f5a8e2385a4de22fa180c55c5857c7d61ece60";

    [Theory]
    [InlineData("1.3.3")][InlineData("1.3.4")][InlineData("1.3.5")][InlineData("1.3.6")]
    [InlineData("1.3.7")][InlineData("1.3.8")][InlineData("1.3.9")][InlineData("1.4.0")]
    public void ActualSignedSeq6PreservesTrustedRecipesAndSupportsPreviousAndNewClients(string version)
    {
        var old=Read("strategy-catalog-seq5.json");
        var next=Read("strategy-catalog-seq6.json");
        Assert.Equal(5822,next.Length);
        Assert.Equal(EnvelopeHash,Hash(next));
        Assert.Equal("e0a20fb42257bf6583f46c3a7479199b5ec5c3d4373784a1c291125ff27eb22e",Hash(old));
        Assert.Equal("206c55adcb341440ac2de7272a3b0a5f8fbeb41e4783620bb779e5421f6f4908",Hash(Convert.FromBase64String(Pin)));
        using var outer=JsonDocument.Parse(next);
        var data=Convert.FromBase64String(outer.RootElement.GetProperty("payload").GetString()!);
        Assert.Equal(3773,data.Length);
        Assert.Equal(PayloadHash,Hash(data));
        Assert.Equal(PayloadHash,outer.RootElement.GetProperty("sha256").GetString());
        using var inner=JsonDocument.Parse(data);
        Assert.Equal(6,inner.RootElement.GetProperty("sequence").GetInt32());
        Assert.Equal("1.3.3",inner.RootElement.GetProperty("minApp").GetString());
        Assert.Equal("1.4.0",inner.RootElement.GetProperty("maxApp").GetString());
        Assert.Equal("2.0.0",inner.RootElement.GetProperty("engine").GetString());
        var previous=KinqStrategyCatalog.Verify(old,Pin,4,"1.3.9");
        var actual=KinqStrategyCatalog.Verify(next,Pin,5,version);
        Assert.Equal(6,actual.Sequence);
        Assert.Equal(32,actual.Recipes.Length);
        Assert.Equal(previous.Recipes,actual.Recipes);
    }

    [Fact]
    public void ActualSeq6RejectsUnsupportedClientsReplayAndTampering()
    {
        var next=Read("strategy-catalog-seq6.json");
        foreach(var version in new[]{"1.3.2","1.4.1","2.0.0"})
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next,Pin,5,version));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next,Pin,6,"1.3.9"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next,Pin,6,"1.4.0"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog-seq5.json"),Pin,6,"1.3.9"));
        using var outer=JsonDocument.Parse(next); var e=outer.RootElement;
        var p=e.GetProperty("payload").GetString()!;
        var sig=Convert.FromBase64String(e.GetProperty("signature").GetString()!);
        Assert.Equal(512,sig.Length);
        sig[0]^=1;
        var badSig=JsonSerializer.SerializeToUtf8Bytes(new{payload=p,sha256=PayloadHash,signature=Convert.ToBase64String(sig)});
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(badSig,Pin,5,"1.4.0"));
        var data=Convert.FromBase64String(p);data[0]^=1;
        var badPayload=JsonSerializer.SerializeToUtf8Bytes(new{payload=Convert.ToBase64String(data),sha256=Hash(data),signature=e.GetProperty("signature").GetString()!});
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(badPayload,Pin,5,"1.4.0"));
        var badHash=JsonSerializer.SerializeToUtf8Bytes(new{payload=p,sha256=new string('a',64),signature=e.GetProperty("signature").GetString()!});
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(badHash,Pin,5,"1.4.0"));
    }

    [Fact]
    public void SavedMonotonicFloorSixRetainsDisabledStateAndRejectsPriorCatalogue()
    {
        var next=Read("strategy-catalog-seq6.json");
        var statePath=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            KinqStrategyCatalog.Save(statePath,new(6,false,Convert.ToBase64String(next),Array.Empty<string>()));
            var state=KinqStrategyCatalog.Load(statePath,Pin)!;
            Assert.Equal(6,state.Floor);
            Assert.False(state.Enabled);
            Assert.Equal(next,Convert.FromBase64String(state.Envelope));
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog-seq5.json"),Pin,state.Floor,"1.3.9"));
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next,Pin,state.Floor,"1.4.0"));
        } finally {File.Delete(statePath);}
    }
}
