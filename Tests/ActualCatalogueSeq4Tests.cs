using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;
public sealed class ActualCatalogueSeq4Tests {
 static byte[] Read(string n)=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,n));
 static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
 static string Pin=>KinqStrategyCatalog.TrustedSpkiBase64;
 [Theory][InlineData("1.3.3")][InlineData("1.3.4")][InlineData("1.3.5")][InlineData("1.3.6")][InlineData("1.3.7")][InlineData("1.3.8")]
 public void CompatibleVersions(string v) {
  byte[] old=Read("strategy-catalog.json"),next=Read("strategy-catalog-seq4.json");
  Assert.Equal("acec25b2bd403efb1a931606b9ebe3a758f254ac5037fa83b448c10c1c63bfba",Hash(old));
  Assert.Equal("f3e37866b124afbc43110dff9f8cc735815f2847eb22b81f1c73b0b6aa9d43ac",Hash(next));
  var before=KinqStrategyCatalog.Verify(old,Pin,2,"1.3.5");var after=KinqStrategyCatalog.Verify(next,Pin,3,v);
  Assert.Equal(4,after.Sequence);Assert.Equal(32,after.Recipes.Length);Assert.Equal(before.Recipes,after.Recipes);
 }
 [Fact] public void ReplayAndUnsupportedVersionRejected(){
  byte[] b=Read("strategy-catalog-seq4.json");Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(b,Pin,4,"1.3.8"));
  Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(b,Pin,3,"1.3.2"));
  Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(b,Pin,3,"1.3.9"));
  Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog.json"),Pin,2,"1.3.6"));
 }
 [Fact] public void TamperingRejected(){
  using var doc=JsonDocument.Parse(Read("strategy-catalog-seq4.json"));var e=doc.RootElement;
  var sig=Convert.FromBase64String(e.GetProperty("signature").GetString()!);sig[0]^=1;
  var b=JsonSerializer.SerializeToUtf8Bytes(new{payload=e.GetProperty("payload").GetString(),sha256=e.GetProperty("sha256").GetString(),signature=Convert.ToBase64String(sig)});
  Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(b,Pin,3,"1.3.8"));
 }
 [Fact] public void SavedFloorPreserved(){
  byte[] next=Read("strategy-catalog-seq4.json");var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
  try {KinqStrategyCatalog.Save(path,new(4,true,Convert.ToBase64String(next),Array.Empty<string>()));var saved=KinqStrategyCatalog.Load(path,Pin)!;Assert.Equal(4,saved.Floor);Assert.True(saved.Enabled);Assert.Throws<InvalidDataException>(()=>KinqStrategyCatalog.Verify(Read("strategy-catalog.json"),Pin,saved.Floor,"1.3.5"));}
  finally {File.Delete(path);}
 }
}