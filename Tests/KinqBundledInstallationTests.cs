using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqBundledInstallationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "noir-first-run-" + Guid.NewGuid().ToString("N"));
    private readonly ZapretDiscoveryService _discovery = new();

    [Fact]
    public void MissingBundleAndRelativePathDoNotAttach()
    {
        Assert.Null(_discovery.DiscoverBundledOnFirstStart(_root, null));
        Assert.Null(_discovery.DiscoverBundledOnFirstStart("relative-folder", null));
    }

    [Fact]
    public void ARememberedPathNeverGetsOverridden()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "ZapretManager.exe"), "not an executable");
        File.WriteAllText(Path.Combine(_root, "service.bat"), "bad");
        Assert.Null(_discovery.DiscoverBundledOnFirstStart(_root, Path.Combine(_root, "previous")));
    }

    [Fact]
    public void DoesNotScanSiblingOrChildDirectories()
    {
        Directory.CreateDirectory(Path.Combine(_root, "other"));
        File.WriteAllText(Path.Combine(_root, "ZapretManager.exe"), "not an executable");
        File.WriteAllText(Path.Combine(_root, "other", "service.bat"), "bad");
        Assert.Null(_discovery.DiscoverBundledOnFirstStart(_root, null));
    }

    [Fact]
    public void IncompletePortableBundleIsReportedNotAttached()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "ZapretManager.exe"), "not an executable");
        File.WriteAllText(Path.Combine(_root, "service.bat"), "@echo off");
        Assert.Throws<InvalidOperationException>(() => _discovery.DiscoverBundledOnFirstStart(_root, null));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
