using Xunit;
using ZapretManager.Desktop;

namespace ZapretManager.Tests;

public sealed class KinqGameTests
{
    [Fact]
    public void ProcessNamesNormalizeAndDeduplicateCaseInsensitively()
    {
        var names = DesktopSession.NormalizeKinqGameNames(new[] { "  PathOfExileSteam.exe  ", "pathofexilesteam", "Game2.exe", "Игра.exe" });
        Assert.Equal(3, names.Length);
        Assert.Contains("PathOfExileSteam.exe", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Game2.exe", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Игра.exe", names, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("C:\\Games\\game.exe")]
    [InlineData("game*.exe")]
    [InlineData("game?.exe")]
    [InlineData("..")]
    [InlineData(".exe")]
    [InlineData("foo.exe && shutdown.exe")]
    [InlineData("game/.exe")]
    public void UnsafeOrInvalidNamesAreRejected(string name)
    {
        Assert.Throws<ArgumentException>(() => DesktopSession.NormalizeKinqGameNames(new[] { name }));
    }

    [Fact]
    public void GameCheckOnlyUsesConfiguredNamesAndReturnsExactMatches()
    {
        var asked = new List<string>();
        var found = DesktopSession.DetectKinqGames(new[] { "OtherGame", "PathOfExileSteam.exe" }, name =>
        {
            asked.Add(name);
            return string.Equals(name, "PathOfExileSteam", StringComparison.OrdinalIgnoreCase);
        });
        Assert.Equal(new[] { "PathOfExileSteam.exe" }, found);
        Assert.Equal(new[] { "OtherGame", "PathOfExileSteam" }, asked);
    }

    [Theory]
    [InlineData("startZapret", true)]
    [InlineData("stopZapret", true)]
    [InlineData("restartZapret", true)]
    [InlineData("runProbe", true)]
    [InlineData("saveNetwork", true)]
    [InlineData("commitSaveList", true)]
    [InlineData("kinqSplitApply", true)]
    [InlineData("kinqSafeSwitch", true)]
    [InlineData("kinqRollback", true)]
    [InlineData("kinqMemoryApply", true)]
    [InlineData("kinqMemorySelect", true)]
    [InlineData("createKinqSplit", true)]
    [InlineData("kinqCheckpointSave", false)]
    [InlineData("kinqGameStatus", false)]
    [InlineData("kinqGameSave", false)]
    [InlineData("cancelProbe", false)]
    [InlineData("checkUpdates", false)]
    [InlineData("readLicenses", false)]
    public void OperationGuardDistinguishesReadOnlyFromDisruptive(string operation, bool disruptive)
        => Assert.Equal(disruptive, DesktopSession.IsKinqGameDisruptiveOperation(operation));
}
