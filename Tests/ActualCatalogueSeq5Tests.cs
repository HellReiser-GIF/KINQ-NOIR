using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;

public sealed class ActualCatalogueSeq5Tests {
    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,file));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private const string NewHash = "e0a20fb42257bf6583f46c3a7479199b5ec5c3d4373784a1c291125ff27eb22e";
    private static string Pin => KinqStrategyCatalog.TrustedSpkiBase64;
    [Theory]
    [InlineData("1.3.3")][InlineData("1.3.4")][InlineData("1.3.5")][InlineData("1.3.6")]
    [InlineData("1.3.7")][InlineData("1.3.8")][InlineData("1.3.9")]
    public void ActualSignedSeq5CompatibleAndSameRecipes(string version) {
        var old = Read("strategy-catalog-seq4.json");
        var next = Read("strategy-catalog-seq5.json");
        Assert.Equal("f3e37866b124afbc43110dff9f8cc735815f2847eb22b81f1c73b0b6aa9d43ac", Hash(old));
        Assert.Equal(NewHash, Hash(next));
        var prev = KinqStrategyCatalog.Verify(old, Pin, 3, "1.3.8");
        var actual = KinqStrategyCatalog.Verify(next, Pin, 4, version);
        Assert.Equal(5, actual.Sequence); Assert.Equal(32, actual.Recipes.Length);
        Assert.Equal(prev.Recipes, actual.Recipes);
    }
    [Fact] public void RejectsReplayUnsupportedVersionAndTampering() {
        var next = Read("strategy-catalog-seq5.json");
        foreach (var version in new[]{"1.3.2","1.3.10","1.4.0"})
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next, Pin, 4, version));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(next, Pin, 5, "1.3.9"));
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog-seq4.json"), Pin, 5, "1.3.8"));
        using var doc=JsonDocument.Parse(next);var e=doc.RootElement;
        var sig=Convert.FromBase64String(e.GetProperty("signature").GetString()!);sig[0]^=1;
        var tampered=JsonSerializer.SerializeToUtf8Bytes(new{payload=e.GetProperty("payload").GetString(),sha256=e.GetProperty("sha256").GetString(),signature=Convert.ToBase64String(sig)});
        Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(tampered,Pin,4,"1.3.9"));
    }
    [Fact] public void SavedFloorFiveSurvivesDisabledState() {
        var next = Read("strategy-catalog-seq5.json");
        var file = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            KinqStrategyCatalog.Save(file,new(5,false,Convert.ToBase64String(next),Array.Empty<string>()));
            var restored=KinqStrategyCatalog.Load(file,Pin)!;
            Assert.Equal(5,restored.Floor);Assert.False(restored.Enabled);
            Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog-seq4.json"),Pin,restored.Floor,"1.3.8"));
        } finally {File.Delete(file);}
    }
}
