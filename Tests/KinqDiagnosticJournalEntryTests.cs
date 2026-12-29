using System.Text.Json;
using Xunit;
using ZapretManager.Desktop;
using ZapretManager.Services;

namespace ZapretManager.Tests;

public sealed class KinqDiagnosticJournalEntryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "noir-diagnostic-journal-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public async Task IsolatedRefusalIsRecordedWithoutStartingDiagnosticOrChangingDetailedHistory()
    {
        Directory.CreateDirectory(_root);
        var session = new DesktopSession(new AppSettingsService(_root), isolated: true);
        var empty = JsonSerializer.SerializeToElement(new {});
        Assert.Empty(Assert.IsType<string[]>(await session.ExecuteAsync("kinqActionHistoryGet", empty, CancellationToken.None)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ExecuteAsync("kinqServiceDiagnostics",
            JsonSerializer.SerializeToElement(new { service = "youtube", slot = "A", retry = false }), CancellationToken.None));
        Assert.Equal(new[]{"DIAGNOSTIC_FAILED"}, Assert.IsType<string[]>(await session.ExecuteAsync("kinqActionHistoryGet", empty, CancellationToken.None)));
        Assert.False(File.Exists(Path.Combine(_root, "kinq-service-diagnostics-v1.json")));
        Assert.Equal("DIAGNOSTIC_FAILED", File.ReadAllText(Path.Combine(_root, "noir-action-journal-v1.txt")));
    }
}
