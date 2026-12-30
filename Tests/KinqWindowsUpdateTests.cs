using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using Xunit;
using ZapretManager.Services;
using ZapretManager.Desktop;

namespace ZapretManager.Tests;

public sealed class KinqWindowsUpdateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "noir-update-test-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }
    private static readonly string Hash = new('a',64);

    private static object Release(string tag, bool pre, bool draft = false, string? maliciousUrl = null, bool digest = true, string? file = null)
    {
        var version = tag.Replace("windows-v", "").Split('-')[0];
        var name = file ?? $"KINQ-NOIR-Windows-{version}-PUBLIC.zip";
        return new { tag_name = tag, prerelease = pre, draft, assets = new[] {
            new { name, size=20, digest=digest ? "sha256:"+Hash : null,
                browser_download_url = maliciousUrl ?? $"https://github.com/{KinqWindowsUpdate.Repository}/releases/download/{tag}/{name}" }
        }};
    }

    [Fact]
    public void CatalogUsesHighestOfficialWindowsVersionWithoutDowngrade()
    {
        var releases = JsonSerializer.Serialize(new[]{Release("windows-v1.2.0-rc.2", true), Release("windows-v1.9.0", false, draft:true),
            Release("v99.0.0",false), Release("windows-v1.3.0",false),
            Release("windows-v1.10.0",false, maliciousUrl:"https://evil.example/x"),
            Release("windows-v1.11.0",false,digest:false), Release("windows-v1.12.0",false,file:"malware.zip")});
        Assert.Equal("1.3.0", KinqWindowsUpdate.SelectCandidate(releases, "1.2.0-rc.1")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectCandidate(releases, "1.3.0"));
    }

    [Fact]
    public void StableChannelDoesNotInstallReleaseCandidates()
    {
        var releases = JsonSerializer.Serialize(new[]{Release("windows-v1.3.0-rc.1",true)});
        Assert.Null(KinqWindowsUpdate.SelectCandidate(releases, "1.2.0"));
        Assert.Equal("1.3.0-rc.1", KinqWindowsUpdate.SelectCandidate(releases, "1.2.0-rc.1")?.Version);
    }

    [Fact]
    public void StableReleaseReplacesSameNumericReleaseCandidate()
    {
        var releases = JsonSerializer.Serialize(new[]{Release("windows-v1.2.0",false),Release("windows-v1.2.0-rc.2",true)});
        Assert.Equal("1.2.0", KinqWindowsUpdate.SelectCandidate(releases, "1.2.0-rc.1")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectCandidate(releases, "1.2.0"));
    }

    private static string StableCatalog(string tag = "windows-v1.3.0", string? url = null, string? digest = null,
        bool draft = false, bool pre = false, bool duplicate = false, string? published = "2026-12-26T00:00:00Z")
    {
        var name = "KINQ-NOIR-Windows-" + tag["windows-v".Length..].Split('-')[0] + "-PUBLIC.zip";
        object Asset(string n, long size, string? sha, string? download = null) => new {
            name = n, size, state = "uploaded", digest = sha ?? "sha256:" + Hash,
            browser_download_url = download ?? $"https://github.com/{KinqWindowsUpdate.Repository}/releases/download/{tag}/{n}"
        };
        var release = new { tag_name = tag, draft, prerelease = pre, published_at = published,
            assets = new[] { Asset(name, 100, digest, url), Asset("SHA256SUMS.txt", 100, null) } };
        return JsonSerializer.Serialize(duplicate ? new[] { release, release } : new[] { release });
    }

    [Fact]
    public void StaticCatalogDistinguishesVerifiedEmptyAndUpToDateFromAvailable()
    {
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog("[]", "1.3.2"));
        Assert.Equal("1.4.0", KinqWindowsUpdate.CurrentVersion);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.9"), KinqWindowsUpdate.CurrentVersion));
        Assert.Equal("1.4.0", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.4.0"), "1.3.9")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.4.0"), "1.4.0"));
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.8"), KinqWindowsUpdate.CurrentVersion));
        Assert.Equal("1.3.9", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.9"), "1.3.8")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.5"), KinqWindowsUpdate.CurrentVersion));
        Assert.Equal(KinqWindowsUpdate.CurrentVersion, DesktopSession.GetManagerDisplayVersion());
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.4"), "1.3.5"));
        Assert.Equal("1.3.5", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.5"), "1.3.4")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.2.0"), "1.3.2"));
        Assert.Equal("1.3.0", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(), "1.2.0")?.Version);
        Assert.Equal("1.3.2", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.2"), "1.2.1")?.Version);
        Assert.Equal("1.3.2", KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.2"), "1.3.1")?.Version);
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(tag: "windows-v1.3.2"), "1.3.2"));
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(), "1.3.0"));
        Assert.Null(KinqWindowsUpdate.SelectStableCatalog(StableCatalog(), "1.4.0"));
        Assert.Equal("https://raw.githubusercontent.com/HellReiser-GIF/KINQ-NOIR/main/updates/stable-releases.json", KinqWindowsUpdate.StableCatalogUrl);
    }

    [Fact]
    public void StaticCatalogErrorsNeverMasqueradeAsUpToDate()
    {
        Assert.ThrowsAny<JsonException>(() => KinqWindowsUpdate.SelectStableCatalog("not json", "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog("{}", "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(url: "https://evil.example/upgrade.zip"), "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(digest: "sha256:123"), "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(draft: true), "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(pre: true), "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(duplicate: true), "1.2.0"));
        Assert.Throws<InvalidDataException>(() => KinqWindowsUpdate.SelectStableCatalog(StableCatalog(published: null), "1.2.0"));
    }
    [Theory]
    [InlineData("windows-v1.02.0")]
    [InlineData("windows-v1.2.0-beta.1")]
    [InlineData("v1.2.0")]
    [InlineData("windows-v1.2.0-rc.0")]
    public void InvalidTagRejected(string tag) => Assert.Null(KinqWindowsUpdate.ParseTag(tag));

    [Fact]
    public void ChecksumRequiresExactUniqueAssetName()
    {
        Assert.Equal(Hash,KinqWindowsUpdate.ParseChecksum($"{Hash}  update.zip\r\n","update.zip"));
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.ParseChecksum($"{Hash}  myupdate.zip","update.zip"));
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.ParseChecksum($"{Hash}  update.zip\n{Hash}  update.zip","update.zip"));
    }

    private static Stream Zip(params string[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var e in entries)
            {
                var item = zip.CreateEntry(e);
                using var output = item.Open(); output.WriteByte(0x20);
            }
        }
        stream.Position = 0;
        return stream;
    }

    [Theory]
    [InlineData("../bad")]
    [InlineData("bundle/../bad")]
    [InlineData("bundle/bad:stream")]
    [InlineData("bundle/CON.txt")]
    [InlineData("bundle/C:\\bad")]
    [InlineData("/bundle/bad")]
    public void UnsafeZipPathsAreRejected(string malicious)
    {
        Directory.CreateDirectory(_root);
        using var stream=Zip(malicious);
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.ExtractSafe(stream,_root,CancellationToken.None));
    }

    [Fact]
    public void ZipWithAllExpectedFilesExtractsToSeparateFolder()
    {
        Directory.CreateDirectory(_root);
        using var stream=Zip("bundle/ZapretManager.exe","bundle/service.bat","bundle/bin/winws2.exe",
            "bundle/bin/WinDivert.dll","bundle/bin/WinDivert64.sys","bundle/LICENSE","bundle/THIRD-PARTY-NOTICES.md");
        Assert.Equal(Path.Combine(_root,"bundle"),KinqWindowsUpdate.ExtractSafe(stream,_root,CancellationToken.None));
    }

    [Fact]
    public void DuplicateCaseInsensitiveEntryRejected()
    {
        Directory.CreateDirectory(_root);
        using var stream=Zip("bundle/x.txt","bundle/X.txt");
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.ExtractSafe(stream,_root,CancellationToken.None));
    }

    [Fact]
    public void LaunchDigestMatchesExactArchiveMemberAndRejectsTamper()
    {
        Directory.CreateDirectory(_root);
        var zip = Path.Combine(_root, "archive.zip");
        using (var stream = Zip("bundle/ZapretManager.exe"))
        using (var output = File.Create(zip)) stream.CopyTo(output);
        var exe = Path.Combine(_root, "ZapretManager.exe");
        File.WriteAllBytes(exe, [0x20]);
        var fileDigest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))).ToLowerInvariant();
        var candidate = new KinqWindowsUpdate.Candidate("windows-v1.3.0","1.3.0","test.zip",new FileInfo(zip).Length,
            new Uri("https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.3.0/test.zip"),fileDigest,null);
        var stage = new KinqWindowsUpdate.Staged(candidate,zip,fileDigest);
        using (var locked = KinqWindowsUpdate.LockAndVerifyLaunchTarget(stage,exe))
            Assert.Equal(0x20,locked.ReadByte());
        File.WriteAllBytes(exe,[0x21]);
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.LockAndVerifyLaunchTarget(stage,exe));
        File.WriteAllBytes(exe,[0x20]);
        using (var output = File.AppendText(zip)) output.Write("changed");
        Assert.Throws<InvalidDataException>(()=>KinqWindowsUpdate.LockAndVerifyLaunchTarget(stage,exe));
    }

    [Fact]
    public void WindowsCanLaunchVerifiedReadLockedExecutable()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_root);
        var systemCmd = Path.Combine(Environment.SystemDirectory,"cmd.exe");
        var exe = Path.Combine(_root, "ZapretManager.exe");
        File.Copy(systemCmd,exe);
        var zip = Path.Combine(_root,"launch.zip");
        using (var stream = File.Create(zip))
        using (var archive = new ZipArchive(stream,ZipArchiveMode.Create))
            archive.CreateEntryFromFile(exe,"bundle/ZapretManager.exe");
        var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))).ToLowerInvariant();
        var candidate = new KinqWindowsUpdate.Candidate("windows-v1.3.0","1.3.0","test.zip",new FileInfo(zip).Length,
            new Uri("https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.3.0/test.zip"),digest,null);
        using var locked = KinqWindowsUpdate.LockAndVerifyLaunchTarget(new KinqWindowsUpdate.Staged(candidate,zip,digest),exe);
        var psi = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true };
        psi.ArgumentList.Add("/d"); psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("exit"); psi.ArgumentList.Add("0");
        using var process = Process.Start(psi);
        Assert.NotNull(process);
        Assert.True(process.WaitForExit(10000));
        Assert.Equal(0,process.ExitCode);
    }

    [Fact]
    public async Task ConfirmedInstallWaitsForSettingsFlushAndNeverStartsOnCancel()
    {
        Directory.CreateDirectory(_root);
        var session = new DesktopSession(new AppSettingsService(_root), isolated:true);
        var candidate = KinqWindowsUpdate.SelectCandidate(JsonSerializer.Serialize(new[]{Release("windows-v1.3.0",false)}),"1.2.0-rc.1")!;
        var archive = Path.Combine(_root,"download.zip"); File.WriteAllText(archive,"dummy");
        bool prepared=false, started=false, shutdown=false;
        session.KinqReleaseCheckOverride = _ => Task.FromResult<KinqWindowsUpdate.Candidate?>(candidate);
        session.KinqReleaseDownloadOverride = (_,_,_,_) => Task.FromResult(new KinqWindowsUpdate.Staged(candidate,archive,Hash));
        session.KinqInstallPrepareOverride = (_,_,_) => { prepared=true; return "test.exe"; };
        session.KinqStartOverride = _ => started=true;
        session.ShutdownRequested += ()=>shutdown=true;
        session.PrepareForShutdownAsync = (_,_) => Task.FromResult(false);
        var result = await session.ExecuteAsync("kinqCheckUpdate", JsonSerializer.SerializeToElement(new {}),CancellationToken.None);
        Assert.NotNull(result);
        foreach (bool confirmed in new[]{false,true})
            await Assert.ThrowsAsync<OperationCanceledException>(()=>session.ExecuteAsync("kinqInstallUpdate",
                JsonSerializer.SerializeToElement(new { confirmed }),CancellationToken.None));
        Assert.False(prepared); Assert.False(started); Assert.False(shutdown);
        Assert.True(File.Exists(archive));
        Assert.Equal(new[]{KinqActionEvent.INSTALL_CANCELLED,KinqActionEvent.INSTALL_CANCELLED,KinqActionEvent.UPDATE_VERIFIED},
            new KinqActionJournal(_root).Read());
    }

    [Fact]
    public async Task UpdateHistoryRecordsActualOutcomesWithoutRawErrorsAndRequiresClearConfirmation()
    {
        Directory.CreateDirectory(_root);
        var session = new DesktopSession(new AppSettingsService(_root), isolated:true);
        var empty = JsonSerializer.SerializeToElement(new {});
        session.KinqReleaseCheckOverride = _ => Task.FromResult<KinqWindowsUpdate.Candidate?>(null);
        await session.ExecuteAsync("kinqCheckUpdate", empty, CancellationToken.None);
        session.KinqReleaseCheckOverride = _ => throw new InvalidDataException("PRIVATE_FIXTURE_SECRET");
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ExecuteAsync("kinqCheckUpdate", empty, CancellationToken.None));
        session.KinqReleaseCheckOverride = _ => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => session.ExecuteAsync("kinqCheckUpdate", empty, CancellationToken.None));
        Assert.Equal(new[]{"CHECK_CANCELLED","CHECK_FAILED","UPDATE_CURRENT"},
            Assert.IsType<string[]>(await session.ExecuteAsync("kinqActionHistoryGet", empty, CancellationToken.None)));
        Assert.DoesNotContain("PRIVATE_FIXTURE_SECRET", File.ReadAllText(Path.Combine(_root,"noir-action-journal-v1.txt")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => session.ExecuteAsync("kinqActionHistoryClear",
            JsonSerializer.SerializeToElement(new { confirmed=false }), CancellationToken.None));
        Assert.Equal(3,new KinqActionJournal(_root).Read().Length);
        await session.ExecuteAsync("kinqActionHistoryClear", JsonSerializer.SerializeToElement(new { confirmed=true }), CancellationToken.None);
        Assert.Empty(new KinqActionJournal(_root).Read());
    }

    [Fact]
    public async Task InstallLaunchesVerifiedSeparateExecutableOnlyAfterApproval()
    {
        Directory.CreateDirectory(_root);
        var session = new DesktopSession(new AppSettingsService(_root), isolated:true);
        var candidate = KinqWindowsUpdate.SelectCandidate(JsonSerializer.Serialize(new[]{Release("windows-v1.3.0",false)}),"1.2.0-rc.1")!;
        var archive = Path.Combine(_root,"download.zip"); File.WriteAllText(archive,"dummy");
        var installed = Path.Combine(_root,"KinqVersions","new","ZapretManager.exe");
        var order = new List<string>();
        ProcessStartInfo? launched=null;
        session.KinqReleaseCheckOverride = _ => Task.FromResult<KinqWindowsUpdate.Candidate?>(candidate);
        session.KinqReleaseDownloadOverride = (_,_,_,_) => Task.FromResult(new KinqWindowsUpdate.Staged(candidate,archive,Hash));
        session.PrepareForShutdownAsync = (_,_) => { order.Add("flush"); return Task.FromResult(true); };
        session.KinqInstallPrepareOverride = (_,_,_) => { order.Add("verified"); return installed; };
        session.KinqStartOverride = psi => {order.Add("launch"); launched=psi;};
        session.ShutdownRequested += ()=>order.Add("shutdown");
        await session.ExecuteAsync("kinqCheckUpdate",JsonSerializer.SerializeToElement(new {}),CancellationToken.None);
        await session.ExecuteAsync("kinqInstallUpdate",JsonSerializer.SerializeToElement(new { confirmed=true }),CancellationToken.None);
        Assert.Equal(new[]{"flush","verified","launch","shutdown"}, order);
        Assert.Equal(installed,launched!.FileName);
        Assert.False(launched.UseShellExecute);
        Assert.Contains(launched.ArgumentList,a=>a.StartsWith("--kinq-wait-for-pid="));
        Assert.Contains("--settings-directory="+_root, launched.ArgumentList);
        Assert.False(File.Exists(archive));
        Assert.Equal(new[]{KinqActionEvent.LAUNCH_REQUESTED,KinqActionEvent.UPDATE_VERIFIED},new KinqActionJournal(_root).Read());
    }
}
