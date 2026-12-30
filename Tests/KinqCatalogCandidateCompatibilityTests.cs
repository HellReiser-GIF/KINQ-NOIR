using System.Reflection;
using System.IO;
using ZapretManager.Desktop;
using ZapretManager.Models;
using ZapretManager.Services;
using Xunit;

namespace ZapretManager.Tests;

public sealed class KinqCatalogCandidateCompatibilityTests
{
    [Theory]
    [InlineData("strategy-catalog.json",3)]
    [InlineData("strategy-catalog-seq5.json",5)]
    public void CandidateRejectsOldCatalogAndFallsBackWithoutDeletingOrRewritingState(string fixture,int sequence)
    {
        const string managed = "kinq-split-0123456789abcdef0123.bat";
        var dir = Path.Combine(Path.GetTempPath(), "noir-catalog-136-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, fixture));
            Assert.Throws<InvalidDataException>(() => KinqStrategyCatalog.Verify(bytes,
                KinqStrategyCatalog.TrustedSpkiBase64, sequence-1, KinqWindowsUpdate.CurrentVersion));
            var statePath = Path.Combine(dir, "strategy-catalog-state.json");
            var managedPath = Path.Combine(dir,managed);
            File.WriteAllText(managedPath,"fixture; not executed");
            KinqStrategyCatalog.Save(statePath,new(sequence,true,Convert.ToBase64String(bytes),[managed]));
            var savedBytes = File.ReadAllBytes(statePath);
            var usual = new ConfigProfile("ordinary",Path.Combine(dir,"ordinary.bat"));
            var oldManaged = new ConfigProfile("previous",managedPath);
            var session = new DesktopSession(new AppSettingsService(dir),isolated:true);
            var method = typeof(DesktopSession).GetMethod("PrioritizeStrategyCatalog",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var result = Assert.IsType<ConfigProfile[]>(method.Invoke(session,[new[] {usual,oldManaged}]));
            Assert.Equal(new[]{usual}, result);
            Assert.True(File.Exists(managedPath));
            Assert.Equal(savedBytes,File.ReadAllBytes(statePath));
        }
        finally { Directory.Delete(dir,true); }
    }

}
