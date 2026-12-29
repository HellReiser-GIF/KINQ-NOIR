using ZapretManager.Services;
using ZapretManager.Desktop;
using ZapretManager.Models;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqSplitTests
{
    [Fact]
    public void NormalizesExactHostnamesAndIdnWithoutWildcard()
    {
        Assert.Equal(new[] { "example.com", "xn--e1afmkfd.xn--p1ai" },
            KinqSplitProfileBuilder.NormalizeDomains("# comment\nExample.COM\nпример.рф\nexample.com", "test"));
    }

    [Theory]
    [InlineData("*.example.com")]
    [InlineData("https://example.com")]
    [InlineData("example.com/abc")]
    [InlineData("example.com:443")]
    [InlineData("example.com.")]
    [InlineData("a..com")]
    [InlineData("foo&bar.com")]
    [InlineData("1.2.3.4")]
    [InlineData("ru")]
    [InlineData("co.uk")]
    [InlineData("com.ru")]
    public void RejectsBroadOrMalformedDomain(string invalid)
    {
        Assert.Throws<ArgumentException>(() => KinqSplitProfileBuilder.NormalizeDomains(invalid, "test"));
    }

    [Fact]
    public void RejectsUnknownSourceBeforeReading()
    {
        Assert.Throws<InvalidOperationException>(() =>
            KinqSplitProfileBuilder.ReadVerifiedSource(new ConfigProfile("unknown", "unknown.bat")));
    }

    [Fact]
    public void RefusesModifiedKnownSource()
    {
        var root = Path.Combine(Path.GetTempPath(), "kinq-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "general.bat");
            File.WriteAllText(path, "@echo off\nrem not the official profile");
            Assert.Throws<InvalidOperationException>(() =>
                KinqSplitProfileBuilder.ReadVerifiedSource(new ConfigProfile("general", path)));
        }
        finally { Directory.Delete(root, true); } // fresh test-owned directory only
    }

    [Fact]
    public void RecognizesOnlyGeneratedPrefixForRuntimeValidation()
    {
        Assert.True(KinqSplitProfileBuilder.IsGenerated("kinq-split-0123456789abcdef0123.bat"));
        Assert.False(KinqSplitProfileBuilder.IsGenerated("general (ALT3).bat"));
    }

    [Fact]
    public void IndividualServiceTargetsAreCoveredByDefaultDomainPack()
    {
        var install = new ZapretInstallation
        {
            RootPath = ".", BinPath = ".", ListsPath = ".", UtilsPath = ".",
            ServiceBatPath = "service.bat", Version = "2.0.0",
            Engine = new ZapretEngine("winws2.exe", "lua", true, true), Profiles = []
        };
        var service = new ConnectivityTestService();
        var youtube = service.LoadTargets(install, DesktopSession.YouTubeTargetGroupText);
        var discord = service.LoadTargets(install, DesktopSession.DiscordTargetGroupText);
        var allow = KinqSplitProfileBuilder.NormalizeDomains(KinqSplitProfileBuilder.DefaultAllow, "test");
        var exclude = KinqSplitProfileBuilder.NormalizeDomains(KinqSplitProfileBuilder.DefaultExclude, "test");
        static bool Matches(string host, IEnumerable<string> domains) =>
            domains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(9, youtube.Count(t => !t.IsDiagnosticOnly));
        Assert.True(youtube.Count > 30);
        Assert.Equal(10, discord.Count(t => !t.IsDiagnosticOnly));
        Assert.True(discord.Count > 20);
        Assert.All(youtube.Concat(discord).Where(t => !t.IsDiagnosticOnly), target =>
        {
            Assert.True(Matches(target.PingHost, allow), target.PingHost);
            Assert.False(Matches(target.PingHost, exclude), target.PingHost);
        });
        Assert.Contains(youtube, target => target.PingHost == "redirector.googlevideo.com");
        Assert.Contains(discord, target => target.PingHost == "gateway.discord.gg");
        Assert.DoesNotContain(youtube, target => target.PingHost.Contains("discord", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(discord, target => target.PingHost.Contains("youtube", StringComparison.OrdinalIgnoreCase));
        Assert.False(Matches("example.org", allow));
        Assert.False(Matches("gosuslugi.ru", allow));
        Assert.True(Matches("www.gosuslugi.ru", exclude));
    }
}
