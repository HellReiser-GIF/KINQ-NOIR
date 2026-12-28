using System.Security.Cryptography;
using System.Text.Json;
using ZapretManager.Models;
using ZapretManager.Services;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private sealed record KinqHealthCheckRequest(string[] Domains);
    private sealed record KinqConfirm(bool Confirmed);
    private sealed record KinqSwitchRequest(string Profile, bool Confirmed);
    private sealed record KinqCheckpoint(int Format, string RootPath, string Version, string Profile, string ProfileHash,
        string Mode, DateTimeOffset SavedAt, string[] Controls);
    private sealed record KinqMeasurement(DateTimeOffset CheckedAt, KinqHealthResult[] Results);
    private KinqMeasurement? _kinqLastMeasurement;
    private string? _kinqLastSwitch;
    private string KinqCheckpointPath => Path.Combine(settingsService.SettingsDirectory, "kinq-health-checkpoint-v1.json");

    private KinqCheckpoint? ReadKinqCheckpoint()
    {
        try
        {
            var file = new FileInfo(KinqCheckpointPath);
            if (!file.Exists || file.Length is < 2 or > 32768) return null;
            var checkpoint = JsonSerializer.Deserialize<KinqCheckpoint>(File.ReadAllText(file.FullName), Json);
            return checkpoint is { Format: 1, ProfileHash.Length: 64 } &&
                checkpoint.ProfileHash.All(Uri.IsHexDigit) && (checkpoint.Mode is "manual" or "service") &&
                !string.IsNullOrWhiteSpace(checkpoint.Profile) ? checkpoint : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return null; }
    }

    private static string KinqProfileHash(ConfigProfile profile)
    {
        using var stream = File.OpenRead(profile.FilePath);
        if (stream.Length > 4 * 1024 * 1024) throw new InvalidDataException("Профиль слишком большой для контрольной точки.");
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private bool IsKinqCheckpointCompatible(KinqCheckpoint? saved)
    {
        if (saved is null || _installation is not { } installation || isolated) return false;
        try
        {
            if (!string.Equals(saved.RootPath, installation.RootPath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(saved.Version, installation.Version, StringComparison.Ordinal)) return false;
            var profile = RequireProfile(saved.Profile);
            ValidateKinqSplitForUse(installation, profile);
            return string.Equals(KinqProfileHash(profile), saved.ProfileHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }

    private object GetKinqHealth()
    {
        var saved = ReadKinqCheckpoint();
        return new
        {
            lastMeasurement = _kinqLastMeasurement,
            checkpoint = saved is null ? null : new { saved.Profile, saved.Mode, saved.SavedAt, saved.Version, valid = IsKinqCheckpointCompatible(saved), controlCount = saved.Controls?.Length ?? 0 },
            lastSwitch = _kinqLastSwitch,
            defaults = new[] { "example.com", "www.microsoft.com", "www.cloudflare.com" }
        };
    }

    private async Task<object> CheckKinqHealthAsync(KinqHealthCheckRequest request, CancellationToken token)
    {
        EnsureLiveOperation(); // no unsolicited traffic from isolated preview
        if (request.Domains is null || request.Domains.Length is < 1 or > 8) throw new ArgumentException("Укажите от одного до восьми доменов.");
        var results = await KinqHealthProbe.CheckAsync(request.Domains, token);
        _kinqLastMeasurement = new(GetUtcNow(), results);
        return GetKinqHealth();
    }

    private sealed record KinqServiceDiagnosticsRequest(string Service, string? Slot = null, bool Retry = false);
    private sealed record KinqServiceDiagnosticsExport(string Service, string Slot);
    private readonly KinqServiceDiagnosticHistory _kinqServiceHistory = new(Path.Combine(settingsService.SettingsDirectory, "kinq-service-diagnostics-v1.json"));
    private readonly KinqServiceDiagnosticTrend _kinqServiceTrend = new(Path.Combine(settingsService.SettingsDirectory, "kinq-service-diagnostic-trend-v1.json"));

    private KinqDiagnosticContext CaptureKinqDiagnosticContext()
    {
        // Observe the manager only; do not start, switch, restore or test a route here.
        try
        {
            var runtime = CaptureKinqRunningState();
            var profile = RequireProfile(runtime.RunningProfileFileName);
            var hash = KinqProfileHash(profile);
            var mode = runtime.RuntimeMode == ZapretRuntimeMode.Service ? "service" : "manual";
            var identity = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", runtime.RunningProfileFileName, hash))));
            var installation = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", runtime.RootPath, runtime.Version, runtime.ExecutablePath, mode))));
            var label = profile.Name;
            if (string.IsNullOrWhiteSpace(label) || label.Length > 160 || label.Any(char.IsControl) || label.IndexOfAny(['/', '\\']) >= 0)
                label = "Активный профиль";
            return new(mode, identity, label, installation);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException)
        { return KinqDiagnosticContext.Unknown; }
    }

    private object GetKinqServiceDiagnostics(bool trendWriteFailed = false)
    {
        var history = _kinqServiceHistory.Load();
        var trend = _kinqServiceTrend.Load();
        var comparable = new[] { "youtube", "discord" }.ToDictionary(service => service,
            service => KinqServiceDiagnosticHistory.Comparable(
                KinqServiceDiagnosticHistory.FindSlot(history.LastFull, service, "A"),
                KinqServiceDiagnosticHistory.FindSlot(history.LastFull, service, "B")));
        // The WebView needs only display labels, never local profile/installation fingerprints.
        static object View(KinqDiagnosticSnapshot value) => new
        {
            value.Report, context = new { value.Context.Mode, value.Context.ProfileLabel }, value.IsRetry, value.Slot
        };
        return new { latest = history.Latest.Select(View).ToArray(), lastFull = history.LastFull.Select(View).ToArray(),
            lastSuccess = history.LastSuccess.Select(View).ToArray(), comparable, trend = trend.Points, trendUnavailable = trend.Unavailable || trendWriteFailed };
    }

    private async Task<object> CheckKinqServiceAsync(KinqServiceDiagnosticsRequest request, CancellationToken token)
    {
        try
        {
            var result = await CheckKinqServiceCoreAsync(request, token);
            _kinqActionJournal.TryAppend(KinqActionEvent.DIAGNOSTIC_COMPLETED);
            return result;
        }
        catch (OperationCanceledException) { _kinqActionJournal.TryAppend(KinqActionEvent.DIAGNOSTIC_CANCELLED); throw; }
        catch { _kinqActionJournal.TryAppend(KinqActionEvent.DIAGNOSTIC_FAILED); throw; }
    }

    private async Task<object> CheckKinqServiceCoreAsync(KinqServiceDiagnosticsRequest request, CancellationToken token)
    {
        EnsureLiveOperation();
        _ = KinqServiceDiagnostics.Endpoints(request.Service);
        var slot = request.Slot ?? "A";
        if (slot is not ("A" or "B")) throw new ArgumentException("Выберите слот A или B.");
        using var gameGuard = BeginKinqProbeGameGuard(token);
        var before = CaptureKinqDiagnosticContext();
        var prior = KinqServiceDiagnosticHistory.FindSlot(_kinqServiceHistory.Load().Latest, request.Service, slot);
        if (request.Retry && (prior is null || !before.SameAs(prior.Context)))
            throw new InvalidOperationException("Повтор возможен только для последнего замера с тем же подтверждённым активным профилем. Выполните полную проверку.");
        var report = request.Retry
            ? await KinqServiceDiagnostics.RetryAsync(prior!.Report, gameGuard.Token)
            : await KinqServiceDiagnostics.CheckAsync(request.Service, gameGuard.Token);
        gameGuard.Token.ThrowIfCancellationRequested();
        var after = CaptureKinqDiagnosticContext();
        var context = before.SameAs(after) ? before : KinqDiagnosticContext.Unknown;
        if (request.Retry && !context.Confirmed)
            throw new InvalidOperationException("Активный профиль не подтверждён после повторной проверки; прежний замер сохранён.");
        var snapshot = new KinqDiagnosticSnapshot(report, context, request.Retry, slot);
        _kinqServiceHistory.Append(snapshot, gameGuard.Token);
        var savedTrend = _kinqServiceTrend.TryAppend(snapshot);
        return GetKinqServiceDiagnostics(!savedTrend);
    }

    private object ExportKinqServiceDiagnostics(KinqServiceDiagnosticsExport request)
    {
        EnsureLiveOperation();
        _ = KinqServiceDiagnostics.Endpoints(request.Service);
        if (request.Slot is not ("A" or "B")) throw new ArgumentException("Выберите слот A или B.");
        var snapshot = KinqServiceDiagnosticHistory.FindSlot(_kinqServiceHistory.Load().Latest, request.Service, request.Slot)
            ?? throw new InvalidOperationException("Сначала выполните диагностику.");
        var content = KinqServiceDiagnosticHistory.RedactedExport(snapshot);
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Сохранить обезличенный отчёт диагностики", Filter = "Текстовый отчёт|*.txt",
            DefaultExt = ".txt", AddExtension = true, OverwritePrompt = true,
            FileName = $"KINQ-NOIR-{request.Service}-diagnostics.txt"
        };
        if (picker.ShowDialog() != true) return new { saved = false };
        // The chosen file is the only destination; no upload or telemetry.
        AtomicFile.Write(picker.FileName, System.Text.Encoding.UTF8.GetBytes(content));
        return new { saved = true };
    }

    private ZapretStateSnapshot CaptureKinqRunningState()
    {
        var installation = RequireInstallation();
        EnsureNoBlockedFlowsealRecovery();
        if (TcpProbeIpSetScope.HasPending(installation))
            throw new InvalidOperationException("Сначала восстановите список IPSet после предыдущей проверки.");
        var runtime = _stateService.CaptureZapretState(installation, _selected, _activeManualProfileFileName,
            _settings.LastStartedConfigPath, requireUnambiguousRunningProfile: true);
        if (runtime.RuntimeMode == ZapretRuntimeMode.Stopped || runtime.RunningProcessCount != 1 || string.IsNullOrWhiteSpace(runtime.RunningProfileFileName))
            throw new InvalidOperationException("Нужен один достоверно определённый работающий профиль; проверьте состояние Zapret.");
        if (runtime.RuntimeMode == ZapretRuntimeMode.Service && (!runtime.Service.UsesManagerServiceHost ||
            !runtime.Service.BelongsToInstallation || runtime.Service.IsForeignService || runtime.Service.ExecutablePath is null ||
            !File.Exists(runtime.Service.ExecutablePath)))
            throw new InvalidOperationException("Служба не использует совместимый хост этого менеджера; переключение заблокировано.");
        if (runtime.RuntimeMode == ZapretRuntimeMode.Manual && runtime.Service.IsRegistered)
            throw new InvalidOperationException("Ручной режим при зарегистрированной службе неоднозначен; сначала определите один режим запуска.");
        ValidateKinqSplitForUse(installation, RequireProfile(runtime.RunningProfileFileName));
        return runtime;
    }

    private static bool SameKinqRuntime(ZapretStateSnapshot first, ZapretStateSnapshot second) =>
        first.RuntimeMode == second.RuntimeMode && first.RunningProcessCount == second.RunningProcessCount &&
        string.Equals(first.RootPath, second.RootPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Version, second.Version, StringComparison.Ordinal) &&
        string.Equals(first.RunningProfileFileName, second.RunningProfileFileName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Service.ImagePath, second.Service.ImagePath, StringComparison.OrdinalIgnoreCase);

    private void WriteKinqCheckpoint(ZapretStateSnapshot current, string profileHash, string[] responding)
    {
        var saved = new KinqCheckpoint(1, current.RootPath!, current.Version!, current.RunningProfileFileName!, profileHash,
            current.RuntimeMode == ZapretRuntimeMode.Service ? "service" : "manual", GetUtcNow(), responding);
        Directory.CreateDirectory(settingsService.SettingsDirectory);
        var temporary = KinqCheckpointPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved, Json));
            File.Move(temporary, KinqCheckpointPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private async Task<string[]> VerifyKinqBaselineAsync(ZapretStateSnapshot runtime, string hash, CancellationToken token)
    {
        var measurements = await KinqHealthProbe.CheckAsync(KinqHealthProbe.ControlDomains, token);
        _kinqLastMeasurement = new(GetUtcNow(), measurements);
        // A 4xx/5xx is still proof that an authenticated HTTPS peer responded; only network failure matters for rollback.
        var responding = measurements.Where(m => m.Responded).Select(m => m.Domain).ToArray();
        if (responding.Length < 2)
            throw new InvalidOperationException("Контрольная точка не сохранена: требуется HTTPS-ответ хотя бы от двух независимых контрольных доменов.");
        if (!SameKinqRuntime(runtime, CaptureKinqRunningState()) || hash != KinqProfileHash(RequireProfile(runtime.RunningProfileFileName)))
            throw new InvalidOperationException("Активный профиль или файл изменился во время проверки. Повторите операцию.");
        return responding;
    }

    private async Task<object> SaveKinqCheckpointAsync(CancellationToken token)
    {
        EnsureLiveOperation();
        var runtime = CaptureKinqRunningState();
        var hash = KinqProfileHash(RequireProfile(runtime.RunningProfileFileName));
        var responding = await VerifyKinqBaselineAsync(runtime, hash, token);
        WriteKinqCheckpoint(runtime, hash, responding);
        PushNotice("Рабочий профиль сохранён в контрольной точке.", "ok");
        Log("Сохранена контрольная точка профиля.");
        return GetKinqHealth();
    }

    private bool IsKinqRuntimeHealthy(ZapretStateSnapshot mode, ConfigProfile profile)
    {
        try
        {
            var current = CaptureKinqRunningState();
            return current.RuntimeMode == mode.RuntimeMode && string.Equals(current.RunningProfileFileName, profile.FileName, StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Switch in the same execution mode; never remove a service, change DNS or touch the other installation.</summary>
    private async Task ApplyKinqProfileAsync(ZapretStateSnapshot original, ConfigProfile target, CancellationToken token)
    {
        var installation = RequireInstallation();
        if (!string.Equals(original.RootPath, installation.RootPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(original.Version, installation.Version, StringComparison.Ordinal))
            throw new InvalidOperationException("Сборка изменилась: переключение заблокировано.");
        ValidateKinqSplitForUse(installation, target);
        var serviceNow = _services.CaptureRegistrationSnapshot(installation);
        if (original.RuntimeMode == ZapretRuntimeMode.Service)
        {
            if (!serviceNow.IsRegistered || !serviceNow.BelongsToInstallation || !serviceNow.UsesManagerServiceHost ||
                !string.Equals(serviceNow.ExecutablePath, original.Service.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Служба изменилась или принадлежит другой установке; восстановление остановлено.");
            if (!serviceNow.IsStopped) await _services.StopAsync();
            await _processes.WaitForStateAsync(installation, false, token);
            await _services.UpdateServiceConfigurationInPlaceAsync(installation, target, original.Service.ExecutablePath, original.Service);
            await _services.StartAsync();
            await _processes.WaitForStateAsync(installation, true, token);
            _settings.LastInstalledServiceConfigPath = target.FilePath;
            _settings.LastInstalledServiceProfileName = target.Name;
            _settings.LastInstalledServiceProfileFileName = target.FileName;
            _activeManualProfileFileName = null;
        }
        else if (original.RuntimeMode == ZapretRuntimeMode.Manual)
        {
            if (serviceNow.IsRegistered) throw new InvalidOperationException("Обнаружена служба Zapret; ручной запуск заблокирован.");
            await _processes.StopAsync(installation);
            await _processes.WaitForStateAsync(installation, false, token);
            await _processes.StartAsync(installation, target, silentMode: true, token);
            await _processes.WaitForStateAsync(installation, true, token);
            _activeManualProfileFileName = target.FileName;
            _settings.LastStartedConfigPath = target.FilePath;
        }
        else throw new InvalidOperationException("Запуск из остановленного состояния не выполняется.");
        Select(target);
        _networkRestartRequired = false;
        if (!IsKinqRuntimeHealthy(original, target)) throw new InvalidOperationException("Не удалось подтвердить запуск выбранного профиля.");
    }

    private async Task CompensateKinqSwitchAsync(ZapretStateSnapshot original, ConfigProfile previous, string hash)
    {
        // Recovery must not be cancelled by user closing the UI or game start after the switch began.
        if (KinqProfileHash(previous) != hash) throw new InvalidOperationException("Файл прошлого профиля был изменён.");
        // Existing service/process operations have their own bounded timeouts. Avoid abandoning recovery mid-mutation.
        if (!IsKinqRuntimeHealthy(original, previous)) await ApplyKinqProfileAsync(original, previous, CancellationToken.None);
    }

    private async Task<object> RestoreKinqCheckpointAsync(KinqConfirm request, CancellationToken token)
    {
        EnsureLiveOperation();
        if (!request.Confirmed) throw new ArgumentException("Подтвердите восстановление профиля.");
        var saved = ReadKinqCheckpoint();
        if (saved is null || !IsKinqCheckpointCompatible(saved))
            throw new InvalidOperationException("Нет совместимой контрольной точки. Профиль или сборка могли измениться.");
        EnsureNoBlockedFlowsealRecovery();
        var installation = RequireInstallation();
        if (TcpProbeIpSetScope.HasPending(installation)) throw new InvalidOperationException("Сначала восстановите список IPSet после предыдущей проверки.");
        var target = RequireProfile(saved.Profile);
        ValidateKinqSplitForUse(installation, target);
        var current = _stateService.CaptureZapretState(installation, _selected, _activeManualProfileFileName,
            _settings.LastStartedConfigPath, requireUnambiguousRunningProfile: true);
        if (current.RuntimeMode == ZapretRuntimeMode.Stopped)
        {
            token.ThrowIfCancellationRequested();
            KinqGameGuardOperation("kinqRollback");
            // Explicit restore may restart a stopped, still-owned service or a manual profile without a registered service.
            if (saved.Mode == "manual" && !current.Service.IsRegistered)
                await StartAsync(new Start(target.FileName), CancellationToken.None);
            else if (saved.Mode == "service" && current.Service.IsRegistered && current.Service.IsStopped &&
                current.Service.BelongsToInstallation && current.Service.UsesManagerServiceHost && !current.Service.IsForeignService &&
                current.Service.ExecutablePath is not null && File.Exists(current.Service.ExecutablePath))
                await ApplyKinqProfileAsync(current with { RuntimeMode = ZapretRuntimeMode.Service }, target, CancellationToken.None);
            else throw new InvalidOperationException("Режим запуска изменился; восстановление не будет создавать или удалять службу.");
            _kinqLastSwitch = $"Восстановлен профиль {target.Name} из остановленного состояния. Запуск подтверждён.";
            Log(_kinqLastSwitch);
            PushNotice(_kinqLastSwitch, "ok");
            return GetKinqHealth();
        }
        var runtime = CaptureKinqRunningState();
        var expectedMode = runtime.RuntimeMode == ZapretRuntimeMode.Service ? "service" : "manual";
        if (saved.Mode != expectedMode) throw new InvalidOperationException("Режим службы или ручного запуска изменился. Автоматический откат этого состояния запрещён.");
        var previous = RequireProfile(runtime.RunningProfileFileName);
        var previousHash = KinqProfileHash(previous);
        if (string.Equals(previous.FileName, target.FileName, StringComparison.OrdinalIgnoreCase)) return GetKinqHealth();
        token.ThrowIfCancellationRequested();
        KinqGameGuardOperation("kinqRollback");
        try { await ApplyKinqProfileAsync(runtime, target, CancellationToken.None); }
        catch (Exception error)
        {
            try { await CompensateKinqSwitchAsync(runtime, previous, previousHash); }
            catch (Exception rollbackError) { throw new InvalidOperationException("Восстановление не удалось, и прежний запуск не подтверждён: " + rollbackError.Message); }
            throw new InvalidOperationException("Восстановление не удалось; текущий профиль возвращён: " + error.Message);
        }
        _kinqLastSwitch = $"Восстановлен профиль {target.Name}. Запуск подтверждён, доступность можно проверить отдельно.";
        Log(_kinqLastSwitch);
        PushNotice(_kinqLastSwitch, "ok");
        return GetKinqHealth();
    }

    private async Task<object> SwitchKinqProfileAsync(KinqSwitchRequest request, CancellationToken token)
    {
        EnsureLiveOperation();
        if (!request.Confirmed) throw new ArgumentException("Подтвердите переключение работающего профиля.");
        var runtime = CaptureKinqRunningState();
        var previous = RequireProfile(runtime.RunningProfileFileName);
        var target = RequireProfile(request.Profile);
        ValidateKinqSplitForUse(RequireInstallation(), target);
        if (string.Equals(previous.FileName, target.FileName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Выбранный профиль уже запущен.");
        var previousHash = KinqProfileHash(previous);
        var targetHash = KinqProfileHash(target);
        var responding = await VerifyKinqBaselineAsync(runtime, previousHash, token);
        if (KinqProfileHash(target) != targetHash) throw new InvalidOperationException("Целевой профиль изменился. Повторите операцию.");
        WriteKinqCheckpoint(runtime, previousHash, responding);
        token.ThrowIfCancellationRequested();
        KinqGameGuardOperation("kinqSafeSwitch");
        try
        {
            // No cancellation after beginning mutation; must either complete or compensate.
            await ApplyKinqProfileAsync(runtime, target, CancellationToken.None);
            var first = await KinqHealthProbe.CheckAsync(responding, CancellationToken.None);
            _kinqLastMeasurement = new(GetUtcNow(), first);
            if (KinqHealthProbe.ControlsFailed(responding, first))
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                var second = await KinqHealthProbe.CheckAsync(responding, CancellationToken.None);
                _kinqLastMeasurement = new(GetUtcNow(), second);
                if (KinqHealthProbe.ControlsFailed(responding, second))
                    throw new InvalidOperationException("Две проверки подряд потеряли HTTPS-связь со всеми ранее отвечавшими контрольными доменами.");
            }
            if (!IsKinqRuntimeHealthy(runtime, target)) throw new InvalidOperationException("Новый процесс не остался запущенным.");
        }
        catch (Exception error)
        {
            try { await CompensateKinqSwitchAsync(runtime, previous, previousHash); }
            catch (Exception rollbackError)
            {
                _kinqLastSwitch = "Сбой переключения; автоматический откат не подтверждён. Контрольная точка сохранена.";
                throw new InvalidOperationException(_kinqLastSwitch + " " + rollbackError.Message);
            }
            _kinqLastSwitch = "Автоматический откат: прежний профиль возвращён. " + error.Message;
            Log(_kinqLastSwitch, "warn");
            PushNotice(_kinqLastSwitch, "warn");
            // A compensated switch is a valid result, not a false success for the target; UI shows explicit status.
            return GetKinqHealth();
        }
        var responded = _kinqLastMeasurement?.Results.Count(m => m.Responded) ?? 0;
        _kinqLastSwitch = $"Активен {target.Name}: HTTPS-ответы {responded} из {responding.Length}. Прежний профиль доступен для отката.";
        Log(_kinqLastSwitch, responded == responding.Length ? "ok" : "warn");
        PushNotice(_kinqLastSwitch, responded == responding.Length ? "ok" : "warn");
        return GetKinqHealth();
    }
}
