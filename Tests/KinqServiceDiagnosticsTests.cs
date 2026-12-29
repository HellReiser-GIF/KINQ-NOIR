using ZapretManager.Services;
using System.Net;
using System.Net.Http;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqServiceDiagnosticsTests
{
    [Theory]
    [InlineData("", 0, false)]
    [InlineData("000", 0, false)]
    [InlineData("999", 0, false)]
    [InlineData("200", 1, false)]
    [InlineData("204 0.1", 0, true)]
    [InlineData("403", 0, true)] // transport response, not application success
    public void CurlRequiresActualHttpResponse(string output, int exit, bool expected)
    {
        Assert.Equal(expected, ConnectivityTestService.TryParseCurlProbeOutput(output, exit, out _));
    }

    [Fact]
    public async Task ExpandedServiceProbesAreBounded()
    {
        var targets = KinqServiceDiagnostics.StrategyTargets("youtube");
        int concurrent = 0, peak = 0;
        var gate = new object();
        var result = await ConnectivityTestService.ProbeBoundedAsync(targets, async (t, ct) =>
        {
            lock (gate) { concurrent++; peak = Math.Max(peak, concurrent); }
            try { await Task.Delay(10, ct); return t.Name; }
            finally { lock (gate) { concurrent--; } }
        }, CancellationToken.None);
        Assert.Equal(targets.Select(t=>t.Name), result);
        Assert.InRange(peak,1,4);
        Assert.Contains(targets,t=>t.PingHost=="jnn-pa.googleapis.com" && t.IsDiagnosticOnly);
        Assert.Contains(targets,t=>t.PingHost=="rr1---sn-4axm-n8vs.googlevideo.com" && t.IsDiagnosticOnly);
        Assert.Contains(KinqServiceDiagnostics.StrategyTargets("discord"),t=>t.PingHost=="discordcdn.com" && t.IsDiagnosticOnly);
    }

    [Theory]
    [InlineData("youtube")]
    [InlineData("discord")]
    public async Task MapsSeparateFixedEndpointsWithoutPromotingHttpErrors(string service)
    {
        var endpoints = KinqServiceDiagnostics.Endpoints(service);
        Assert.Equal(service == "youtube" ? 15 : 13, endpoints.Count);
        Assert.Equal(endpoints.Count, endpoints.Select(x => x.Id).Distinct().Count());
        Assert.Equal(service == "youtube" ? 14 : 12, endpoints.Select(x => x.Domain).Distinct().Count());
        Assert.All(endpoints, e => {
            Assert.Equal(e.Domain, KinqHealthProbe.NormalizeDomain(e.Domain));
            Assert.StartsWith("/", e.Path);
            Assert.False(e.Path.StartsWith("//"));
        });
        var result = await KinqServiceDiagnostics.CheckAsync(service, (endpoint, _) =>
            Task.FromResult(new KinqHealthResult(endpoint.Domain, "http-error", 404, 5, "test")),
            CancellationToken.None);
        Assert.Equal(service, result.Service);
        Assert.Equal(endpoints.Select(x=>x.Id), result.Rows.Select(x=>x.Id));
        Assert.All(result.Rows, r => { Assert.Equal("http-error", r.Status); Assert.Equal(404, r.HttpStatus); });
    }

    [Fact]
    public void OnlyDiscordGatewayPerformsWebsocketUpgrade()
    {
        var endpoint = Assert.Single(KinqServiceDiagnostics.Endpoints("discord"), x => x.WebSocket);
        Assert.Equal("wss://gateway.discord.gg/?v=10&encoding=json", endpoint.Endpoint);
        Assert.DoesNotContain(KinqServiceDiagnostics.Endpoints("youtube"), x => x.WebSocket);
    }

    [Fact]
    public void UpgradeRequiresAllResponseHeadersAndExpectedChallenge()
    {
        const string expected = "s3pPLMBiTxaQ9kYGzzhZRbK+xOo=";
        using var response = new HttpResponseMessage(HttpStatusCode.SwitchingProtocols);
        response.Headers.TryAddWithoutValidation("Upgrade","websocket");
        response.Headers.TryAddWithoutValidation("Connection","Upgrade");
        response.Headers.TryAddWithoutValidation("Sec-WebSocket-Accept",expected);
        Assert.True(KinqHealthProbe.IsWebSocketUpgrade(response,expected));
        Assert.False(KinqHealthProbe.IsWebSocketUpgrade(response,"different"));
        response.StatusCode = HttpStatusCode.OK;
        Assert.False(KinqHealthProbe.IsWebSocketUpgrade(response,expected));
        response.StatusCode = HttpStatusCode.SwitchingProtocols;
        response.Headers.Remove("Connection");
        Assert.False(KinqHealthProbe.IsWebSocketUpgrade(response,expected));
    }

    [Fact]
    public async Task RejectsUnknownAndCancelledWithoutNetwork()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => KinqServiceDiagnostics.CheckAsync("unknown", CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var called = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => KinqServiceDiagnostics.CheckAsync("youtube", (e, t) =>
        {
            called = true;
            return Task.FromResult(new KinqHealthResult(e.Domain, "ok", 200, 1, "test"));
        }, cancellation.Token));
        Assert.False(called);
    }
}
