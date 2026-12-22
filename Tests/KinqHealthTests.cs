using System.Net;
using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqHealthTests
{
    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData(" https://EXAMPLE.COM/ ", "example.com")]
    [InlineData("пример.рф", "xn--e1afmkfd.xn--p1ai")]
    public void NormalizesPublicDomain(string value, string expected) => Assert.Equal(expected, KinqHealthProbe.NormalizeDomain(value));

    [Theory]
    [InlineData("https://user@example.com/")]
    [InlineData("https://example.com:443/")]
    [InlineData("https://example.com/path")]
    [InlineData("localhost")]
    [InlineData("foo.local")]
    [InlineData("127.0.0.1")]
    [InlineData("2130706433")]
    [InlineData("a..com")]
    [InlineData("foo%40example.com")]
    [InlineData("example.com#fragment")]
    public void RejectsUnsupportedTargets(string value) => Assert.Throws<ArgumentException>(() => KinqHealthProbe.NormalizeDomain(value));

    [Theory]
    [InlineData("10.1.1.1")]
    [InlineData("127.0.0.1")]
    [InlineData("100.64.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.18.1.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.2")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("2002:7f00:1::1")]
    [InlineData("2001:db8::1")]
    public void RejectsNonPublicAddresses(string value) => Assert.False(KinqHealthProbe.IsPublicAddress(IPAddress.Parse(value)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void AcceptsPublicAddresses(string value) => Assert.True(KinqHealthProbe.IsPublicAddress(IPAddress.Parse(value)));

    [Fact]
    public void OnlyBroadTransportFailureAllowsRollback()
    {
        var baseline = new[] { "a.com", "b.com" };
        KinqHealthResult fail(string d) => new(d, "timeout", null, 7000,"timeout");
        Assert.True(KinqHealthProbe.ControlsFailed(baseline, new[] { fail("a.com"), fail("b.com") }));
        Assert.False(KinqHealthProbe.ControlsFailed(baseline, new[] { fail("a.com"), new KinqHealthResult("b.com", "http-error", 503, 60, "HTTP") }));
        Assert.False(KinqHealthProbe.ControlsFailed(baseline, new[] { fail("a.com"), new KinqHealthResult("b.com", "restricted", null, 60,"restricted") }));
        Assert.False(KinqHealthProbe.ControlsFailed(baseline, new[] { fail("a.com") }));
        Assert.False(KinqHealthProbe.ControlsFailed(new[] { "a.com" }, new[] { fail("a.com") }));
    }
}
