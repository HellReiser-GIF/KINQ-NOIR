using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqActionJournalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "noir-journal-" + Guid.NewGuid().ToString("N"));
    private string Journal => Path.Combine(_dir, "noir-action-journal-v1.txt");
    public KinqActionJournalTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void NewestFirstPersistsAndIsBounded()
    {
        var journal = new KinqActionJournal(_dir);
        Assert.Empty(journal.Read());
        for (var i = 0; i < 30; i++) Assert.True(journal.TryAppend(KinqActionEvent.UPDATE_CURRENT));
        Assert.True(journal.TryAppend(KinqActionEvent.CHECK_FAILED));
        var loaded = new KinqActionJournal(_dir).Read();
        Assert.Equal(KinqActionJournal.Limit, loaded.Length);
        Assert.Equal(KinqActionEvent.CHECK_FAILED, loaded[0]);
        Assert.All(loaded.Skip(1), e => Assert.Equal(KinqActionEvent.UPDATE_CURRENT, e));
        Assert.True(new FileInfo(Journal).Length <= KinqActionJournal.MaxBytes);
    }

    [Fact]
    public void MixedDiagnosticAndUpdateEventsPersistWithoutDetail()
    {
        var journal = new KinqActionJournal(_dir);
        var detailed = Path.Combine(_dir, "kinq-service-diagnostics-v1.json");
        File.WriteAllText(detailed, "private fixture");
        File.WriteAllText(Journal, "UPDATE_CURRENT");
        foreach (var e in new[] { KinqActionEvent.DIAGNOSTIC_COMPLETED,
            KinqActionEvent.DIAGNOSTIC_FAILED, KinqActionEvent.DIAGNOSTIC_CANCELLED })
            Assert.True(journal.TryAppend(e));
        Assert.Equal(new[]{KinqActionEvent.DIAGNOSTIC_CANCELLED, KinqActionEvent.DIAGNOSTIC_FAILED,
            KinqActionEvent.DIAGNOSTIC_COMPLETED, KinqActionEvent.UPDATE_CURRENT}, journal.Read());
        Assert.Equal("DIAGNOSTIC_CANCELLED\nDIAGNOSTIC_FAILED\nDIAGNOSTIC_COMPLETED\nUPDATE_CURRENT", File.ReadAllText(Journal));
        journal.Clear();
        Assert.Equal("private fixture", File.ReadAllText(detailed));
        Assert.Empty(journal.Read());
    }

    [Theory]
    [InlineData("UPDATE_CURRENT\nhttps://private.invalid/secret")]
    [InlineData("0")]
    [InlineData("UPDATE_CURRENT\n")]
    public void RejectsUnknownOrNonCanonicalValues(string raw)
    {
        File.WriteAllText(Journal, raw);
        var journal = new KinqActionJournal(_dir);
        Assert.Throws<InvalidDataException>(() => journal.Read());
        Assert.False(journal.TryAppend(KinqActionEvent.UPDATE_CURRENT));
        Assert.Equal(raw, File.ReadAllText(Journal));
    }

    [Fact]
    public void RejectsOversizedAndUndefinedEvents()
    {
        var journal = new KinqActionJournal(_dir);
        Assert.False(journal.TryAppend((KinqActionEvent)999));
        Assert.False(File.Exists(Journal));
        File.WriteAllText(Journal, new string('A', KinqActionJournal.MaxBytes + 1));
        Assert.Throws<InvalidDataException>(() => journal.Read());
        Assert.False(journal.TryAppend(KinqActionEvent.UPDATE_VERIFIED));
    }

    [Fact]
    public void ClearAffectsOnlyJournalEvenIfCorrupt()
    {
        var settings = Path.Combine(_dir, "settings.json");
        File.WriteAllText(settings, "fixture");
        File.WriteAllText(Journal, "corrupt");
        var journal = new KinqActionJournal(_dir);
        journal.Clear();
        Assert.Empty(journal.Read());
        Assert.Equal("fixture", File.ReadAllText(settings));
        Assert.True(journal.TryAppend(KinqActionEvent.UPDATE_VERIFIED));
        Assert.Equal(new[]{KinqActionEvent.UPDATE_VERIFIED}, journal.Read());
    }
}
