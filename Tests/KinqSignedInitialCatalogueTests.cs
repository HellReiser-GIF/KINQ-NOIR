using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;
namespace ZapretManager.Tests;

public sealed class KinqSignedInitialCatalogueTests
{
    [Fact]
    public void ApprovedSequenceOneVerifiesAgainstPinnedProductionPublicKey()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"strategy-catalog.json"));
        Assert.Equal("31f4a26a50c123bba1413d7c04a00c1f11fcb745f4bb38dbf4c664cb18099b30",Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        var candidate=KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.3");
        Assert.Equal(1,candidate.Sequence);
        Assert.Equal(32,candidate.Recipes.Length);
        Assert.Equal(32,candidate.Recipes.Distinct().Count());
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="youtube"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.Scope=="discord"));
        Assert.Equal(16,candidate.Recipes.Count(r=>r.TcpOnly));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,1,"1.3.3"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.2"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(bytes,KinqStrategyCatalog.TrustedSpkiBase64,0,"1.3.4"));
        var path=Path.Combine(Path.GetTempPath(),"noir-signed-fixture-"+Guid.NewGuid()+".json");
        try {
            var state=new KinqStrategyCatalog.Saved(1,true,Convert.ToBase64String(bytes),Array.Empty<string>());
            KinqStrategyCatalog.Save(path,state);
            Assert.Equal(1,KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!.Floor);
            KinqStrategyCatalog.Save(path,state with {Enabled=false});
            var restored=KinqStrategyCatalog.Load(path,KinqStrategyCatalog.TrustedSpkiBase64)!;
            Assert.False(restored.Enabled);
            Assert.Equal(1,restored.Floor);
        } finally { File.Delete(path); }
    }
}