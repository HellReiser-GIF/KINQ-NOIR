using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZapretManager.Services;

// Local summaries of already completed manual checks. No target URLs, profile keys,
// user identity, raw errors or network configuration are persisted in this file.
internal sealed record KinqDiagnosticTrendPoint(string Service, string Slot, DateTimeOffset CheckedAt,
    int Targets, int Responded, int NoResponse, int Skipped, int HttpErrors, int WebSocketRejected,
    int TimedResponses, double? MedianResponseMs);
internal sealed record KinqDiagnosticTrendRead(KinqDiagnosticTrendPoint[] Points, bool Unavailable);

internal sealed class KinqServiceDiagnosticTrend(string path)
{
    internal const int PointsPerSlot = 8;
    private const int MaxPoints = PointsPerSlot * 4;
    private const int MaxBytes = 32 * 1024;
    private sealed record Store(int Format, KinqDiagnosticTrendPoint[] Points);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5
    };
    private readonly object _gate = new();

    internal static KinqDiagnosticTrendPoint Summarize(KinqDiagnosticSnapshot value)
    {
        var snapshot = KinqServiceDiagnosticHistory.Normalize(value);
        if (snapshot.IsRetry) throw new InvalidDataException("A repeated partial check is not a full trend point.");
        var rows = snapshot.Report.Rows;
        var times = rows.Where(r => r.HttpStatus.HasValue && r.ElapsedMs.HasValue)
            .Select(r => (double)r.ElapsedMs!.Value).Order().ToArray();
        double? median = times.Length == 0 ? null : (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2;
        return new(snapshot.Report.Service, snapshot.Slot, snapshot.Report.CheckedAt, rows.Length,
            rows.Count(r => r.HttpStatus.HasValue), rows.Count(r => !r.HttpStatus.HasValue && r.Status != "restricted"),
            rows.Count(r => r.Status == "restricted"), rows.Count(r => r.Status == "http-error"),
            rows.Count(r => r.Status == "ws-rejected"), times.Length, median);
    }

    private static bool Valid(KinqDiagnosticTrendPoint p)
    {
        if (p is null || p.Service is not ("youtube" or "discord") || p.Slot is not ("A" or "B") ||
            p.CheckedAt == default || p.Targets != KinqServiceDiagnostics.Endpoints(p.Service).Count) return false;
        return p.Responded >= 0 && p.NoResponse >= 0 && p.Skipped >= 0 &&
            p.Responded <= p.Targets && p.NoResponse <= p.Targets && p.Skipped <= p.Targets &&
            p.Responded + p.NoResponse + p.Skipped == p.Targets &&
            p.HttpErrors >= 0 && p.WebSocketRejected >= 0 && p.HttpErrors <= p.Responded &&
            p.WebSocketRejected <= p.Responded - p.HttpErrors &&
            p.WebSocketRejected <= (p.Service == "discord" ? 1 : 0) &&
            p.TimedResponses >= 0 && p.TimedResponses <= p.Responded &&
            (p.TimedResponses == 0 ? p.MedianResponseMs is null :
                p.MedianResponseMs is >= 0 and <= 600000);
    }

    internal KinqDiagnosticTrendRead Load()
    {
        lock (_gate) return LoadCore();
    }

    private KinqDiagnosticTrendRead LoadCore()
    {
        try
        {
            if (!File.Exists(path)) return new([], false);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 2 or > MaxBytes) return new([], true);
            var data = JsonSerializer.Deserialize<Store>(stream, Options);
            if (data is null || data.Format != 1 || data.Points is null || data.Points.Length > MaxPoints ||
                !data.Points.All(Valid) || data.Points.GroupBy(p => (p.Service, p.Slot)).Any(g => g.Count() > PointsPerSlot) ||
                data.Points.Select(p => (p.Service, p.Slot, p.CheckedAt)).Distinct().Count() != data.Points.Length)
                return new([], true);
            return new(data.Points, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return new([], true); }
    }

    // Existing successful reports must remain available even if this optional history cannot be saved.
    internal bool TryAppend(KinqDiagnosticSnapshot value)
    {
        if (value.IsRetry) return true;
        var point = Summarize(value);
        lock (_gate)
        {
            try
            {
                var old = LoadCore();
                var points = new[] { point }.Concat(old.Points.Where(p =>
                    (p.Service, p.Slot, p.CheckedAt) != (point.Service, point.Slot, point.CheckedAt)))
                    .GroupBy(p => (p.Service, p.Slot)).SelectMany(g => g.Take(PointsPerSlot)).ToArray();
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new Store(1, points), Options);
                if (bytes.Length > MaxBytes) return false;
                AtomicFile.Write(path, bytes);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { return false; }
        }
    }
}
