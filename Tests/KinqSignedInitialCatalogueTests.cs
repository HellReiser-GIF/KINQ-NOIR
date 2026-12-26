using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;
namespace ZapretManager.Tests;

public sealed class KinqSignedInitialCatalogueTests
{
    [Fact]
    public void ApprovedSequenceTwoVerifiesAgainstPinnedProductionPublicKey()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"strategy-catalog.json"));
        Assert.Equal("c71d18b766fa1b4bbfd83b8b62016d91ac02a4ed57d6ee1fe8e678ee73c0091f",Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        var candidate=KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,1,"1.3.4");
        Assert.Equal(2,candidate.Sequence);
        Assert.Equal(32,candidate.Recipes.Length);
        Assert.Equal(32,candidate.Recipes.Distinct().Count());
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="youtube"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="discord"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.TcpOnly));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,2,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.2"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.5"));
        Assert.Equal(2,KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,1,"1.3.3").Sequence);
        var path=Path.Combine(Path.GetTempPath(),"noir-signed-fixture-"+Guid.NewGuid()+".json");
        try {
            var state=new KinqStrategyCatalog.Saved(2,true,Convert.ToBase64String(bytes),Array.Empty<string>());
            KinqStrategyCatalog.Save(path,state);
            Assert.Equal(2,KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!.Floor);
            KinqStrategyCatalog.Save(path,state with {Enabled=false});
            var restored=KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!;
            Assert.False(restored.Enabled);
            Assert.Equal(2,restored.Floor);
        } finally { File.Delete(path); }
    }
}