using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZapretManager.Models;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private sealed record KinqNetworkIdentity(string Key, string Detection);
    private sealed record KinqMemoryItem(string Key, string Label, string Profile, string Hash, string Version,
        string Source, int? Passed, int? Total, DateTimeOffset SavedAt);
    private sealed record KinqMemorySave([property: JsonRequired] string Label, [property: JsonRequired] bool Confirmed);
    private sealed record KinqMemoryDelete([property: JsonRequired] string Key);
    private readonly object _kinqMemoryGate = new();
    private string KinqMemoryPath => Path.Combine(settingsService.SettingsDirectory, "kinq-network-memory.json");

    // NLM uses local Windows network IDs instead of sending IPs or network names to an outside service.
    // Fallback only when Windows COM is unavailable; a gateway signature is less unique and reported as such.
    private static KinqNetworkIdentity? CaptureKinqNetwork()
    {
        if (!OperatingSystem.IsWindows()) return null;
        object? manager = null;
        object? networks = null;
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (type is not null) manager = Activator.CreateInstance(type);
            if (manager is not null)
            {
                networks = ((dynamic)manager).GetNetworks(1);
                foreach (var item in (System.Collections.IEnumerable)networks!)
                {
                    if (item is null) continue;
                    try
                    {
                        var id = ((dynamic)item).GetNetworkId();
                        if (Guid.TryParse(Convert.ToString(id), out Guid guid) && guid != Guid.Empty)
                            ids.Add(guid.ToString("D"));
                    }
                    finally { if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item); }
                }
            }
        }
        catch { /* Network profiles can be unavailable during a transition. */ }
        finally
        {
            if (networks is not null && Marshal.IsComObject(networks)) Marshal.ReleaseComObject(networks);
            if (manager is not null && Marshal.IsComObject(manager)) Marshal.ReleaseComObject(manager);
        }
        if (ids.Count > 0) return new KinqNetworkIdentity(KinqMemoryHash("nlm:" + string.Join("|",ids)), "windows");
        try
        {
            var signatures = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses
                    .Where(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any))
                    .Select(g => n.Id + ":" + g.Address))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            return signatures.Length == 0 ? null : new KinqNetworkIdentity(KinqMemoryHash("gateway:" + string.Join("|", signatures)), "adapter");
        }
        catch { return null; }
    }

    private static string KinqMemoryHash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string KinqMemoryProfileHash(ConfigProfile profile)
    {
        using var stream = File.OpenRead(profile.FilePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private List<KinqMemoryItem> ReadKinqMemories()
    {
        lock (_kinqMemoryGate)
        {
            if (!File.Exists(KinqMemoryPath)) return [];
            if (new FileInfo(KinqMemoryPath).Length > 1024 * 1024)
                throw new InvalidOperationException("Файл памяти сетей повреждён или слишком велик.");
            return JsonSerializer.Deserialize<List<KinqMemoryItem>>(File.ReadAllText(KinqMemoryPath), Json) ?? [];
        }
    }

    private void WriteKinqMemories(List<KinqMemoryItem> items)
    {
        lock (_kinqMemoryGate)
        {
            Directory.CreateDirectory(settingsService.SettingsDirectory);
            var temp = KinqMemoryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(items.OrderByDescending(x=>x.SavedAt).Take(64), Json));
                File.Move(temp, KinqMemoryPath, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    private bool IsKinqMemoryCompatible(KinqMemoryItem item)
    {
        var installation = _installation;
        if (installation is null || item.Version != installation.Version) return false;
        var profile = installation.Profiles.FirstOrDefault(p => p.FileName.Equals(item.Profile, StringComparison.OrdinalIgnoreCase));
        if (profile is null || _settings.HiddenConfigPaths.Contains(profile.FilePath,StringComparer.OrdinalIgnoreCase)) return false;
        try { return KinqMemoryProfileHash(profile).Equals(item.Hash, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private object GetKinqMemory()
    {
        var identity = isolated ? null : CaptureKinqNetwork();
        var items = ReadKinqMemories();
        var current = identity is null ? null : items.FirstOrDefault(i => i.Key == identity.Key);
        if (Operation is null && !isolated) ReadRuntime();
        var running = ResolveDisplayedRunningProfile(_installation, OwnsService(_installation,_service), _running > 0 || _service.IsRunning);
        return new {
            network = identity is null ? null : new { detection = identity.Detection, tag = identity.Key[..8], label = current?.Label ?? "Новая сеть" },
            current = current is null ? null : MemoryView(current, true),
            memories = items.OrderByDescending(i=>i.SavedAt).Select(i=>MemoryView(i,identity?.Key == i.Key)).ToArray(),
            runningProfile = running,
            selectedProfile = _selected
        };
    }

    private object MemoryView(KinqMemoryItem item, bool current) => new {
        key = item.Key, item.Label, item.Profile, item.Version, item.Source, item.Passed, item.Total, item.SavedAt,
        compatible = IsKinqMemoryCompatible(item), current
    };

    private object SaveKinqMemory(KinqMemorySave request)
    {
        EnsureLiveOperation();
        if (!request.Confirmed) throw new InvalidOperationException("Подтвердите, что активный профиль работает.");
        var label = request.Label?.Trim() ?? "";
        if (label.Length is < 1 or > 70 || label.Any(char.IsControl))
            throw new ArgumentException("Введите название сети от 1 до 70 символов.");
        var identity = CaptureKinqNetwork() ?? throw new InvalidOperationException("Подключённую сеть определить не удалось.");
        var installation = RequireInstallation();
        ReadRuntime();
        var running = ResolveDisplayedRunningProfile(installation, OwnsService(installation,_service),_running > 0 || _service.IsRunning);
        if (string.IsNullOrEmpty(running)) throw new InvalidOperationException("Сначала запустите и проверьте профиль.");
        var profile = RequireProfile(running);
        lock (_kinqMemoryGate)
        {
            var items = ReadKinqMemories();
            items.RemoveAll(i=>i.Key==identity.Key);
            items.Add(new(identity.Key,label,profile.FileName,KinqMemoryProfileHash(profile),installation.Version,"manual",null,null,DateTimeOffset.UtcNow));
            WriteKinqMemories(items);
        }
        Log("Рабочий профиль сохранён для текущей сети.");
        return GetKinqMemory();
    }

    private object SelectKinqMemory()
    {
        EnsureLiveOperation();
        var identity = CaptureKinqNetwork() ?? throw new InvalidOperationException("Подключённую сеть определить не удалось.");
        var item = ReadKinqMemories().FirstOrDefault(i=>i.Key==identity.Key)
            ?? throw new InvalidOperationException("Сохранённого профиля для текущей сети нет.");
        if (!IsKinqMemoryCompatible(item))
            throw new InvalidOperationException("Профиль обновился, скрыт или недоступен. Проверьте его заново.");
        Select(RequireProfile(item.Profile)); // Only selects; never starts/stops a running service.
        Changed?.Invoke();
        Log("Рекомендуемый профиль выбран. Текущее подключение не изменено.");
        return GetKinqMemory();
    }

    private object DeleteKinqMemory(KinqMemoryDelete request)
    {
        EnsureLiveOperation();
        lock (_kinqMemoryGate)
        {
            var items=ReadKinqMemories();
            items.RemoveAll(i=>i.Key==request.Key);
            WriteKinqMemories(items);
        }
        return GetKinqMemory();
    }

    internal static bool KinqMemoryIsFullSuccess(string status, string mode, string group, string resultStatus, int passed, int total)
        => status == "complete" && mode == "connectivity" && group == "all" && resultStatus == "success" && total >= 2 && passed == total;

    private void RememberKinqProbe(KinqNetworkIdentity? before, ProbeRun run, ZapretInstallation installation)
    {
        // A successful partial/single-target result is not sufficient to label a whole connection as working.
        if (isolated || before is null || string.IsNullOrEmpty(run.RecommendedId) ||
            !run.Results.TryGetValue(run.RecommendedId,out var result) || result.Metrics is null ||
            !KinqMemoryIsFullSuccess(run.Status,run.Mode,run.TargetGroup,result.Status,result.Metrics.Passed,result.Metrics.Total)) return;
        try
        {
            var after=CaptureKinqNetwork();
            if (after?.Key != before.Key) return;
            var profile=RequireProfile(run.RecommendedId);
            lock (_kinqMemoryGate)
            {
                var items=ReadKinqMemories();
                var label=items.FirstOrDefault(i=>i.Key==before.Key)?.Label ?? "Сеть "+before.Key[..8];
                items.RemoveAll(i=>i.Key==before.Key);
                items.Add(new(before.Key,label,profile.FileName,KinqMemoryProfileHash(profile),installation.Version,
                    "tested",result.Metrics.Passed,result.Metrics.Total,DateTimeOffset.UtcNow));
                WriteKinqMemories(items);
            }
            Log("Проверенный профиль запомнен для этой сети.");
        }
        catch (Exception ex) { Log("Память сети: "+ex.Message,"warn"); }
    }
}
