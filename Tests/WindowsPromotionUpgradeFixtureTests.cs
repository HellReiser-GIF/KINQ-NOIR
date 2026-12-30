using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZapretManager.Services;

namespace ZapretManager.Tests;

// Runs only when the isolated packaging smoke invokes the exact old and new artifacts.
public sealed class PromotionPackageFactAttribute : FactAttribute
{
    public PromotionPackageFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("QA_PROMOTION_UPGRADE") != "1")
            Skip = "Actual old/new package upgrade is exercised by the isolated packaging smoke job.";
    }
}

public sealed class WindowsPromotionUpgradeFixtureTests
{
    private static string Required(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Missing required isolated fixture {name}.");
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static Dictionary<string,string> Snapshot(string root) => Directory.GetFiles(root,"*",SearchOption.AllDirectories)
        .ToDictionary(file=>Path.GetRelativePath(root,file),Hash,StringComparer.OrdinalIgnoreCase);

    [PromotionPackageFact]
    public void ActualStable139ToCandidate140StagesUnderSeparateVerifiedFolder()
    {
        var oldArchive=Required("QA_PROMOTION_OLD_ARCHIVE");
        var oldRoot=Required("QA_PROMOTION_OLD_ROOT");
        var newArchive=Required("QA_PROMOTION_NEW_ARCHIVE");
        var stageRoot=Required("QA_PROMOTION_STAGE_ROOT");
        var evidence=Required("QA_PROMOTION_EVIDENCE");
        Assert.Equal("bf8e956f1778aabe35da1186d28c069618a12cf965ff1e0b41e29c9da9cd6305",Hash(oldArchive));
        Assert.Equal("1.3.9.0",FileVersionInfo.GetVersionInfo(Path.Combine(oldRoot,"ZapretManager.exe")).FileVersion);
        var oldFiles=Snapshot(oldRoot);
        Assert.True(oldFiles.Count>72);
        Assert.False(Directory.Exists(stageRoot));
        var file=new FileInfo(newArchive);
        var sha=Hash(file.FullName);
        Assert.Equal(Required("QA_EXPECTED_SHA"),sha);
        var fileName="KINQ-NOIR-Windows-1.4.0-PUBLIC.zip";
        var tag="windows-v1.4.0";
        string Url(string name) => $"https://github.com/{KinqWindowsUpdate.Repository}/releases/download/{tag}/{name}";
        // Locally generated fixture catalog in memory only, never the public catalog.
        var catalog=JsonSerializer.Serialize(new[]{new{tag_name=tag,draft=false,prerelease=false,published_at="2027-01-01T00:00:00Z",assets=new[]{
            new {name=fileName,size=file.Length,state="uploaded",digest="sha256:"+sha,browser_download_url=Url(fileName)},
            new {name="SHA256SUMS.txt",size=100L,state="uploaded",digest="sha256:"+new string('a',64),browser_download_url=Url("SHA256SUMS.txt")}
        }}});
        var candidate=KinqWindowsUpdate.SelectStableCatalog(catalog,"1.3.9");
        Assert.NotNull(candidate);
        Assert.Equal("1.4.0",candidate.Version);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(catalog,"1.4.0"));
        var stage=new KinqWindowsUpdate.Staged(candidate,file.FullName,sha);
        var exe=KinqWindowsUpdate.PrepareInstallation(stage,stageRoot,CancellationToken.None);
        Assert.False(Path.GetFullPath(exe).StartsWith(Path.GetFullPath(oldRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
        Assert.Equal("1.4.0.0",FileVersionInfo.GetVersionInfo(exe).FileVersion);
        Assert.Equal("1.4.0",PortableExecutableValidator.ReadProductOrFileVersion(exe));
        using(var locked=KinqWindowsUpdate.LockAndVerifyLaunchTarget(stage,exe))
            Assert.Equal(0x4d,locked.ReadByte());
        var oldAfter=Snapshot(oldRoot);
        Assert.Equal(oldFiles.Count,oldAfter.Count);
        foreach(var pair in oldFiles) Assert.Equal(pair.Value,oldAfter[pair.Key]);
        File.WriteAllText(evidence,JsonSerializer.Serialize(new { oldVersion="1.3.9",newVersion="1.4.0",oldHash=Hash(oldArchive),newHash=sha,
            oldFilesPreserved=oldFiles.Count,newExe=exe,verifiedLaunchTarget=true,separateInstall=true,syntheticCatalogOnly=true }));
    }
}
