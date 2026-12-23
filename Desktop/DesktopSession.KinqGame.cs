using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ZapretManager.Services;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    // Game protection deliberately does not inject, modify priority, or inspect command
    // lines, account names, memory, or windows. Only request the configured process names.
    private static readonly string[] KinqGameDefaults =
    [
        "PathOfExile.exe", "PathOfExileSteam.exe", "PathOfExile_x64.exe",
        "PathOfExile_x64Steam.exe", "PathOfExileEpic.exe", "PathOfExile_x64Epic.exe",
        "PathOfExile2.exe", "PathOfExile2Steam.exe", "PathOfExile2_x64.exe",
        "PathOfExile2_x64Steam.exe", "PathOfExile2Epic.exe", "PathOfExile2_x64Epic.exe"
    ];

    private static readonly HashSet<string> KinqGameDisruptiveOperations = new(StringComparer.Ordinal)
    {
        "startZapret", "stopZapret", "restartZapret", "setService", "selectProfile", "runProbe",
        "zapretVersion", "saveNetwork", "saveList", "beginSaveList", "commitSaveList",
        "openListInNotepad", "maintenance", "toggleTelegram", "saveTelegram", "autoTelegram", "component",
        "kinqSplitApply", "kinqSplitRestore", "kinqSwitchProfile", "kinqRollback", "kinqApplyProfile",
        "kinqSafeSwitch", "kinqInstallUpdate", "kinqHealthRollback", "kinqMemoryApply", "kinqMemorySelect", "createKinqSplit"
    };

    private readonly object _kinqGameGate = new();
    private string KinqGameSettingsPath => Path.Combine(settingsService.SettingsDirectory, "kinq-game.json");

    private sealed record KinqGameSettings(
        [property:JsonRequired] bool Enabled,
        [property:JsonRequired] string[] Processes);

    private sealed record KinqGameState(
        bool Enabled, string[] Processes, bool Active, string[] Detected, string? CheckError);

    internal static string[] NormalizeKinqGameNames(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var normal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var raw in names)
        {
            if (++count > 64) throw new ArgumentException("Укажите не более 64 имён процессов.");
            var name = raw?.Trim() ?? "";
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
            // Process name, not a path, wildcard, or command. Dots in executable basenames
            // are legitimate; leading/trailing dots/spaces are not.
            if (name.Length is < 1 or > 100 || !Regex.IsMatch(name, @"\A[\p{L}\p{Nd}_() .-]+\z") ||
                name.StartsWith('.') || name.EndsWith('.') || name.EndsWith(' '))
                throw new ArgumentException("Укажите только имена EXE без путей и подстановочных знаков.");
            normal.Add(name + ".exe");
        }
        if (normal.Count == 0) throw new ArgumentException("Укажите хотя бы один защищённый процесс.");
        return normal.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private KinqGameSettings ReadKinqGameSettings()
    {
        lock (_kinqGameGate)
        {
            if (!File.Exists(KinqGameSettingsPath))
                return new KinqGameSettings(true, KinqGameDefaults.ToArray());
            using var stream = File.OpenRead(KinqGameSettingsPath);
            if (stream.Length > 16384) throw new InvalidDataException("Слишком большой файл настроек игрового режима.");
            var settings = JsonSerializer.Deserialize<KinqGameSettings>(stream, Json)
                ?? throw new InvalidDataException("Не удалось прочитать настройки игрового режима.");
            return settings with { Processes = NormalizeKinqGameNames(settings.Processes) };
        }
    }

    private KinqGameState KinqGameStatus()
    {
        KinqGameSettings settings;
        try { settings = ReadKinqGameSettings(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Invalid settings are fail-closed. Saving from the settings page repairs the file.
            return new KinqGameState(true, KinqGameDefaults.ToArray(), true, [],
                "Проверьте настройки игрового режима: файл повреждён или недоступен.");
        }

        // Separate settings-directory runs never inspect the real desktop process list.
        if (isolated || !settings.Enabled)
            return new KinqGameState(settings.Enabled, settings.Processes, false, [], null);

        try
        {
            string[] detected = DetectKinqGames(settings.Processes, ProcessExistsByName);
            return new KinqGameState(settings.Enabled, settings.Processes, detected.Length > 0, detected, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or
            UnauthorizedAccessException or NotSupportedException)
        {
            return new KinqGameState(true, settings.Processes, true, [],
                "Проверка процессов недоступна. Сетевые переключения временно заблокированы.");
        }
    }

    // Injectable pure selector makes names/detection logic testable without inspecting real games.
    internal static string[] DetectKinqGames(IEnumerable<string> names, Func<string, bool> exists)
        => NormalizeKinqGameNames(names).Where(name => exists(name[..^4])).ToArray();

    private static bool ProcessExistsByName(string basename)
    {
        var processes = Process.GetProcessesByName(basename);
        try { return processes.Length > 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private KinqGameState SaveKinqGame(KinqGameSettings request)
    {
        var processes = NormalizeKinqGameNames(request.Processes);
        lock (_kinqGameGate)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(request with { Processes = processes }, Json);
            AtomicFile.Write(KinqGameSettingsPath, bytes);
        }
        Changed?.Invoke();
        return KinqGameStatus();
    }

    internal static bool IsKinqGameDisruptiveOperation(string operation) =>
        KinqGameDisruptiveOperations.Contains(operation);

    private void KinqGameGuardOperation(string operation)
    {
        if (isolated || !IsKinqGameDisruptiveOperation(operation)) return;
        var state = KinqGameStatus();
        if (!state.Active) return;
        if (state.CheckError is not null)
            throw new InvalidOperationException(state.CheckError);
        throw new InvalidOperationException(
            $"Игровой режим защищает подключение: {string.Join(", ", state.Detected)}. " +
            "Дождитесь выхода из игры, затем повторите операцию.");
    }

    private KinqProbeGameGuard BeginKinqProbeGameGuard(CancellationToken token)
    {
        KinqGameGuardOperation("runProbe");
        return new KinqProbeGameGuard(token, () => !isolated && KinqGameStatus().Active);
    }

    // Profile sweeps can run for minutes. If a listed game starts in the meantime, cancel
    // the sweep promptly; the existing RunProbesAsync finally restores previous runtime.
    private sealed class KinqProbeGameGuard : IDisposable
    {
        private readonly CancellationTokenSource _linked;
        private readonly CancellationTokenSource _monitorStop = new();
        private readonly Task _monitor;
        public CancellationToken Token => _linked.Token;

        public KinqProbeGameGuard(CancellationToken parent, Func<bool> isGameActive)
        {
            _linked = CancellationTokenSource.CreateLinkedTokenSource(parent);
            _monitor = Task.Run(async () =>
            {
                try
                {
                    while (!_monitorStop.Token.IsCancellationRequested && !_linked.IsCancellationRequested)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), _monitorStop.Token).ConfigureAwait(false);
                        if (isGameActive())
                        {
                            _linked.Cancel();
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) { }
                // Failed checks must stop the sweep, not silently leave repeated restarts running.
                catch { if (!_linked.IsCancellationRequested) _linked.Cancel(); }
            });
        }

        public void Dispose()
        {
            _monitorStop.Cancel();
            // The monitor uses ConfigureAwait(false) and runs on a worker; no UI deadlock.
            try { _monitor.GetAwaiter().GetResult(); }
            finally
            {
                _monitorStop.Dispose();
                _linked.Dispose();
            }
        }
    }
}
