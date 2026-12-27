using System.Text.Json;
using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqServiceDiagnosticHistoryTests
{
    private static KinqDiagnosticContext Context(char key, string label = "Профиль") => new("manual", new string(key, 64), label, new string('c',64));
    private static KinqServiceDiagnosticReport Report(string service = "youtube", bool failed = false, bool rejected = false) =>
        new(service, DateTimeOffset.UtcNow, KinqServiceDiagnostics.Endpoints(service).Select((e,i) =>
            new KinqServiceDiagnosticRow(e.Id, "untrusted-label", "https://private.example/path?secret=token", failed && i == 0 ? "timeout" :
                e.WebSocket ? rejected ? "ws-rejected" : "ws-ok" : "ok",
                failed && i == 0 ? null : e.WebSocket ? rejected ? 403 : 101 : 204, 5,
                "raw 192.168.10.1 secret path C:\\Users\\private token=abc")).ToArray());

    [Fact]
    public async Task RetryOnlyNonrespondingFixedTargetsWithoutRepeatingResponsesOrRestrictions()
    {
        var full = Report("discord", failed:true, rejected:true);
        var rows = full.Rows.ToArray();
        rows[1] = rows[1] with { Status = "restricted", HttpStatus = null };
        rows[4] = rows[4] with { Status = "tls-error", HttpStatus = null };
        rows[5] = rows[5] with { Status = "http-error", HttpStatus = 404 };
        var called = new List<string>();
        var retry = await KinqServiceDiagnostics.RetryAsync(full with { Rows = rows }, (endpoint,_) =>
        {
            lock (called) called.Add(endpoint.Id);
            return Task.FromResult(new KinqHealthResult(endpoint.Domain,"ok",204,2,"test"));
        },CancellationToken.None);
        Assert.Equal(new[]{rows[0].Id,rows[4].Id}.Order(),called.Order());
        Assert.Equal(new[]{rows[0].Id,rows[4].Id},retry.Rows.Select(x=>x.Id));
        Assert.Equal(13, full.Rows.Length);
        Assert.Equal("timeout", full.Rows[0].Status);
    }

    [Fact]
    public async Task RetryRejectsUnknownIdOrEmptyAndCancelledWithoutTraffic()
    {
        var full = Report();
        var calls = 0;
        Task<KinqHealthResult> Check(KinqServiceEndpoint e,CancellationToken _) {calls++;return Task.FromResult(new KinqHealthResult(e.Domain,"ok",204,2,"test"));}
        await Assert.ThrowsAsync<InvalidOperationException>(() => KinqServiceDiagnostics.RetryAsync(full,Check,CancellationToken.None));
        var broken = full with { Rows = [full.Rows[0] with { Id = "different", Status = "timeout", HttpStatus = null }] };
        await Assert.ThrowsAsync<ArgumentException>(() => KinqServiceDiagnostics.RetryAsync(broken,Check,CancellationToken.None));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => KinqServiceDiagnostics.RetryAsync(Report(failed:true),Check,cts.Token));
        Assert.Equal(0,calls);
    }

    [Fact]
    public void PersistenceRetainsCompleteAndSuccessfulSnapshotsAndKeepsRetrySeparate()
    {
        var dir = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(dir,"diagnostics.json");
            var store = new KinqServiceDiagnosticHistory(file);
            var success = new KinqDiagnosticSnapshot(Report(),Context('a'),false,"A");
            store.Append(success,CancellationToken.None);
            var failed = new KinqDiagnosticSnapshot(Report(failed:true),Context('a'),false,"A");
            store.Append(failed,CancellationToken.None);
            var retry = new KinqDiagnosticSnapshot(failed.Report with { Rows=[success.Report.Rows[0]] },Context('a'),true,"A");
            store.Append(retry,CancellationToken.None);
            var state = new KinqServiceDiagnosticHistory(file).Load();
            Assert.Single(state.Latest);
            Assert.True(state.Latest[0].IsRetry);
            Assert.Single(state.Latest[0].Report.Rows);
            Assert.Equal(15,state.LastFull[0].Report.Rows.Length);
            Assert.Equal("timeout",state.LastFull[0].Report.Rows[0].Status);
            Assert.Equal(success.Report.CheckedAt,state.LastSuccess[0].Report.CheckedAt);
            Assert.All(state.LastSuccess[0].Report.Rows,r=>Assert.NotNull(r.HttpStatus));
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            Assert.Throws<OperationCanceledException>(()=>store.Append(new(Report(),Context('b'),false,"B"),cancel.Token));
            Assert.Single(store.Load().Latest);
            File.WriteAllText(file,"{ invalid json");
            Assert.Empty(store.Load().Latest);
        }
        finally { if(Directory.Exists(dir)) Directory.Delete(dir,true); }
    }

    [Fact]
    public void FullTransportSuccessRequiresWssUpgradeAndAllHttpResponses()
    {
        Assert.True(KinqServiceDiagnosticHistory.FullTransportSuccess(KinqServiceDiagnosticHistory.Normalize(new(Report("discord"),Context('a'),false,"A"))));
        Assert.False(KinqServiceDiagnosticHistory.FullTransportSuccess(KinqServiceDiagnosticHistory.Normalize(new(Report("discord",rejected:true),Context('a'),false,"A"))));
        Assert.False(KinqServiceDiagnosticHistory.FullTransportSuccess(KinqServiceDiagnosticHistory.Normalize(new(Report(failed:true),Context('a'),false,"A"))));
    }

    [Fact]
    public void ComparisonRefusesSameOrUnconfirmedProfileAndPartialRuns()
    {
        var a = new KinqDiagnosticSnapshot(Report(),Context('a'),false,"A");
        var b = new KinqDiagnosticSnapshot(Report(failed:true),Context('b'),false,"B");
        Assert.True(KinqServiceDiagnosticHistory.Comparable(a,b));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { Context=a.Context }));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { Context=KinqDiagnosticContext.Unknown }));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { IsRetry=true }));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { Context=b.Context with { Mode="service" } }));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { Context=b.Context with { InstallationKey=new string('d',64) } }));
        Assert.True(a.Context.SameAs(a.Context));
        Assert.False(a.Context.SameAs(b.Context));
        Assert.False(KinqServiceDiagnosticHistory.Comparable(a,b with { Report=Report("discord") }));
    }

    [Fact]
    public void RedactedExportDoesNotIncludeRawStringsOrProfileIdentityOrTimestamp()
    {
        var report=Report();
        var snapshot=new KinqDiagnosticSnapshot(report,Context('a',"secret-profile-token"),false,"A");
        var text=KinqServiceDiagnosticHistory.RedactedExport(snapshot);
        Assert.Contains("youtube-site: ok; HTTP 204",text);
        Assert.Contains("не доказывают работу видео",text);
        foreach(var forbidden in new[]{"192.168.10.1","secret-profile-token","private.example","token=abc","C:\\Users","untrusted-label",new string('a',64),new string('c',64),report.CheckedAt.Year.ToString()})
            Assert.DoesNotContain(forbidden,text);
        Assert.DoesNotContain("https://",text);
        var tampered=snapshot with { Report=report with {Rows=[report.Rows[0] with {Id="private-token"}]}, IsRetry=true };
        Assert.Throws<InvalidDataException>(()=>KinqServiceDiagnosticHistory.RedactedExport(tampered));
    }
}
