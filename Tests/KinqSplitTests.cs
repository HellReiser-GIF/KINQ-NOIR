using ZapretManager.Services;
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
}
