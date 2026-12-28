using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;
namespace ZapretManager.Tests;

public sealed class KinqSignedInitialCatalogueTests
{
    [Fact]
    public void ApprovedSequenceThreeVerifiesAgainstPinnedProductionPublicKey()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"strategy-catalog.json"));
        Assert.Equal("acec25b2bd403efb1a931606b9ebe3a758f254ac5037fa83b448c10c1c63bfba",Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        var candidate=KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,2,"1.3.5");
        Assert.Equal(3,candidate.Sequence);
        Assert.Equal(32,candidate.Recipes.Length);
        Assert.Equal(32,candidate.Recipes.Distinct().Count());
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="youtube"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="discord"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.TcpOnly));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,3,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.2"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.6"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.7"));
        Assert.Equal(3,KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,2,"1.3.3").Sequence);
        Assert.Equal(3,KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,2,"1.3.4").Sequence);
        var path=Path.Combine(Path.GetTempPath(),"noir-signed-fixture-"+Guid.NewGuid()+".json");
        try {
            var state=new KinqStrategyCatalog.Saved(3,true,Convert.ToBase64String(bytes),Array.Empty<string>());
            KinqStrategyCatalog.Save(path,state);
            Assert.Equal(3,KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!.Floor);
            KinqStrategyCatalog.Save(path,state with {Enabled=false});
            var restored=KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!;
            Assert.False(restored.Enabled);
            Assert.Equal(3,restored.Floor);
        } finally { File.Delete(path); }
    }

    [Fact]
    public void TamperedSignatureRemainsRejectedByProductionKeyEvenAtSupportedVersion()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"strategy-catalog.json"));
        using var doc = JsonDocument.Parse(bytes);
        var original=doc.RootElement;
        var signature=Convert.FromBase64String(original.GetProperty("signature").GetString()!);
        signature[0] ^= 1;
        var tampered = JsonSerializer.SerializeToUtf8Bytes(new {
            payload=original.GetProperty("payload").GetString(),
            sha256=original.GetProperty("sha256").GetString(),
            signature=Convert.ToBase64String(signature)
        });
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(tampered,
            KinqStrategyCatalog.TrustedSpkiBase64,2,"1.3.5"));
    }
}