using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqServiceDiagnosticTrendTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "noir-trend-" + Guid.NewGuid().ToString("N"));
    private string PathForStore => Path.Combine(_dir, "trend.json");
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static KinqDiagnosticSnapshot Snapshot(int index, string service = "youtube", string slot = "A") {
        var endpoints = KinqServiceDiagnostics.Endpoints(service);
        var rows = endpoints.Select((e,i) => new KinqServiceDiagnosticRow(e.Id, "Secret", "https://private.example/token=abc",
            i switch { 0=>"timeout", 1=>"restricted", 2=>"http-error", _=>e.WebSocket?"ws-rejected":"ok" },
            i switch { 0 or 1=>null, 2=>404, _=>e.WebSocket?403:204 }, i == 0 ? 7000 : i == 1 ? null : i * 10,
            "private path C:\\Users\\secret")).ToArray();
        // Discord's WSS endpoint is at row index 2: classify according to its declared protocol.
        for(int i=0;i<rows.Length;i++) if(endpoints[i].WebSocket && rows[i].HttpStatus.HasValue)
            rows[i]=rows[i] with { Status = "ws-rejected", HttpStatus = 403 };
        return new(new(service, new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero).AddMinutes(index), rows),
            KinqDiagnosticContext.Unknown, false, slot);
    }

    [Fact]
    public void CountsSkippedSeparatelyAndUsesOnlyTimedResponsesForMedian()
    {
        var p = KinqServiceDiagnosticTrend.Summarize(Snapshot(0));
        Assert.Equal(15,p.Targets);
        Assert.Equal(13,p.Responded);
        Assert.Equal(1,p.NoResponse);
        Assert.Equal(1,p.Skipped);
        Assert.Equal(1,p.HttpErrors);
        Assert.Equal(0,p.WebSocketRejected);
        Assert.Equal(13,p.TimedResponses);
        Assert.Equal(80.0,p.MedianResponseMs);
        var wss = KinqServiceDiagnosticTrend.Summarize(Snapshot(0,"discord"));
        Assert.Equal(1,wss.WebSocketRejected);
        Assert.Equal(wss.Targets-2,wss.Responded);
    }

    [Fact]
    public void AllSkippedAndFailedDoNotInventLatency()
    {
        var s=Snapshot(0);
        var skipped = s with { Report=s.Report with { Rows=s.Report.Rows.Select(r=>r with { Status="restricted", HttpStatus=null,ElapsedMs=null }).ToArray() } };
        var p=KinqServiceDiagnosticTrend.Summarize(skipped);
        Assert.Equal(15,p.Skipped);
        Assert.Equal(0,p.Responded);
        Assert.Equal(0,p.NoResponse);
        Assert.Null(p.MedianResponseMs);
        var failed=skipped with { Report=skipped.Report with { Rows=skipped.Report.Rows.Select(r=>r with { Status="timeout",ElapsedMs=7000 }).ToArray() } };
        p=KinqServiceDiagnosticTrend.Summarize(failed);
        Assert.Equal(15,p.NoResponse);
        Assert.Equal(0,p.Skipped);
        Assert.Null(p.MedianResponseMs);
    }

    [Fact]
    public void PersistentHistoryIsBoundedPerSlotExcludesRetriesAndOmitsPrivateStrings()
    {
        var trend = new KinqServiceDiagnosticTrend(PathForStore);
        Assert.Empty(trend.Load().Points);
        foreach (var service in new[]{"youtube","discord"})
            foreach(var slot in new[]{"A","B"})
                for(int i=0;i<12;i++)
                    Assert.True(trend.TryAppend(Snapshot(i,service,slot)));
        var retry = Snapshot(20) with { IsRetry=true };
        Assert.True(trend.TryAppend(retry));
        Assert.True(trend.TryAppend(Snapshot(11))); // identical timestamp in same service/slot
        var state = new KinqServiceDiagnosticTrend(PathForStore).Load();
        Assert.False(state.Unavailable);
        Assert.Equal(32,state.Points.Length);
        Assert.All(state.Points.GroupBy(p=>(p.Service,p.Slot)),g=>Assert.Equal(8,g.Count()));
        Assert.All(state.Points, p => Assert.InRange(p.CheckedAt.Minute,4,11));
        var json=File.ReadAllText(PathForStore);
        Assert.DoesNotContain("private",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profile",json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CorruptOrOversizedStoreReportedUnavailable()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathForStore,"{ invalid");
        var trend = new KinqServiceDiagnosticTrend(PathForStore);
        Assert.True(trend.Load().Unavailable);
        Assert.Empty(trend.Load().Points);
        File.WriteAllText(PathForStore,new string('x',33000));
        Assert.True(trend.Load().Unavailable);
        Assert.True(trend.TryAppend(Snapshot(0)));
        Assert.False(trend.Load().Unavailable);
        Assert.Single(trend.Load().Points);
    }
}
