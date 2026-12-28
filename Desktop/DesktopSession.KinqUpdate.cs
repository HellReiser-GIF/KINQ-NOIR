using System.Diagnostics;
using System.Text.Json.Serialization;
using ZapretManager.Services;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private KinqWindowsUpdate.Staged? _kinqStagedUpdate;
    internal Func<CancellationToken,Task<KinqWindowsUpdate.Candidate?>>? KinqReleaseCheckOverride { get; set; }
    internal Func<KinqWindowsUpdate.Candidate,string,Action<long,long>,CancellationToken,Task<KinqWindowsUpdate.Staged>>? KinqReleaseDownloadOverride { get; set; }
    internal Func<KinqWindowsUpdate.Staged,string,CancellationToken,string>? KinqInstallPrepareOverride { get; set; }
    internal Action<ProcessStartInfo>? KinqStartOverride { get; set; }
    private sealed record KinqInstallUpdateRequest([property:JsonRequired] bool Confirmed);

    private object GetKinqActionHistory()
    {
        try { return _kinqActionJournal.Read().Select(e => e.ToString()).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { throw new InvalidOperationException("Не удалось прочитать локальный журнал действий."); }
    }

    private object ClearKinqActionHistory(KinqInstallUpdateRequest request)
    {
        if (!request.Confirmed) throw new OperationCanceledException("Очистка не подтверждена.");
        try { _kinqActionJournal.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { throw new InvalidOperationException("Не удалось очистить локальный журнал действий."); }
        return new { cleared = true };
    }

    private async Task<object> CheckAndDownloadKinqUpdateAsync(CancellationToken token)
    {
        try { return await CheckAndDownloadKinqUpdateCoreAsync(token); }
        catch (OperationCanceledException) { _kinqActionJournal.TryAppend(KinqActionEvent.CHECK_CANCELLED); throw; }
        catch { _kinqActionJournal.TryAppend(KinqActionEvent.CHECK_FAILED); throw; }
    }

    private async Task<object> CheckAndDownloadKinqUpdateCoreAsync(CancellationToken token)
    {
        if (_kinqStagedUpdate is { } previous) KinqWindowsUpdate.TryDelete(previous.Archive);
        _kinqStagedUpdate = null;
        Operation = "Проверка обновлений KINQ NOIR";
        Changed?.Invoke();
        var candidate = KinqReleaseCheckOverride is not null
            ? await KinqReleaseCheckOverride(token)
            : await KinqWindowsUpdate.CheckAsync(token);
        if (candidate is null)
        {
            _kinqActionJournal.TryAppend(KinqActionEvent.UPDATE_CURRENT);
            PushNotice("Установлена актуальная проверяемая версия KINQ NOIR.", "ok");
            return new { current = KinqWindowsUpdate.CurrentVersion, available = false };
        }
        var dir = Path.Combine(settingsService.SettingsDirectory, "KinqUpdateDownloads");
        Operation = $"Загрузка KINQ NOIR {candidate.Version} · 0%";
        Changed?.Invoke();
        // Progress callbacks can run on a worker; post only on originating context.
        var context = System.Threading.SynchronizationContext.Current;
        void Report(long bytes, long total)
        {
            void Update()
            {
                if (Operation?.StartsWith("Загрузка KINQ NOIR ", StringComparison.Ordinal) != true) return;
                Operation = $"Загрузка KINQ NOIR {candidate.Version} · {(int)(bytes * 100 / total)}%";
                Changed?.Invoke();
            }
            if (context is not null) context.Post(_ => Update(), null);
            else Update();
        }
        _kinqStagedUpdate = KinqReleaseDownloadOverride is not null
            ? await KinqReleaseDownloadOverride(candidate, dir, Report, token)
            : await KinqWindowsUpdate.DownloadAsync(candidate, dir, Report, token);
        _kinqActionJournal.TryAppend(KinqActionEvent.UPDATE_VERIFIED);
        PushNotice($"KINQ NOIR {candidate.Version}: загрузка завершена, SHA-256 проверен.", "ok");
        return new { current = KinqWindowsUpdate.CurrentVersion, available = true, version = candidate.Version,
            size = candidate.Size, sha256 = _kinqStagedUpdate.Sha256 };
    }

    private async Task<object> InstallKinqUpdateAsync(KinqInstallUpdateRequest request, CancellationToken token)
    {
        try { return await InstallKinqUpdateCoreAsync(request, token); }
        catch (OperationCanceledException) { _kinqActionJournal.TryAppend(KinqActionEvent.INSTALL_CANCELLED); throw; }
        catch { _kinqActionJournal.TryAppend(KinqActionEvent.INSTALL_FAILED); throw; }
    }

    private async Task<object> InstallKinqUpdateCoreAsync(KinqInstallUpdateRequest request, CancellationToken token)
    {
        if (!request.Confirmed) throw new OperationCanceledException("Установка не подтверждена.");
        var staged = _kinqStagedUpdate ?? throw new InvalidOperationException("Сначала проверьте и загрузите обновление KINQ NOIR.");
        if (PrepareForShutdownAsync is not null && !await PrepareForShutdownAsync("kinqUpdate", token))
            throw new OperationCanceledException("Не удалось завершить сохранение настроек. Установка отменена.");
        var installationRoot = Path.Combine(settingsService.SettingsDirectory, "KinqVersions");
        Operation = "Подготовка новой версии KINQ NOIR";
        Changed?.Invoke();
        var executable = await Task.Run(() => KinqInstallPrepareOverride is not null
            ? KinqInstallPrepareOverride(staged, installationRoot, token)
            : KinqWindowsUpdate.PrepareInstallation(staged, installationRoot, token), token);
        // Current engine and its user lists remain exactly as attached. Do not stop or change drivers/services.
        // Another process is started only after explicit user confirmation; its startup waits for this manager to exit.
        KinqGameGuardOperation("kinqInstallUpdate");
        token.ThrowIfCancellationRequested();
        using var current = Process.GetCurrentProcess();
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        startInfo.ArgumentList.Add($"--kinq-wait-for-pid={Environment.ProcessId}:{current.StartTime.ToUniversalTime().Ticks}");
        if (isolated) startInfo.ArgumentList.Add("--settings-directory=" + settingsService.SettingsDirectory);
        if (!isolated && _settings.StartWithWindowsEnabled) startInfo.ArgumentList.Add("--kinq-renew-startup");
        if (KinqStartOverride is not null) KinqStartOverride(startInfo);
        else
        {
            using var verifiedLaunch = KinqWindowsUpdate.LockAndVerifyLaunchTarget(staged, executable);
            using var next = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Не удалось открыть новую версию. Предыдущая версия остаётся активной.");
        }
        _kinqActionJournal.TryAppend(KinqActionEvent.LAUNCH_REQUESTED);
        _kinqStagedUpdate = null;
        KinqWindowsUpdate.TryDelete(staged.Archive);
        Log($"Подготовлено обновление KINQ NOIR {staged.Release.Version}. Предыдущая сборка сохранена.");
        ShutdownRequested?.Invoke();
        return new { installed = true, version = staged.Release.Version };
    }

    private object CancelKinqUpdate()
    {
        if (_kinqStagedUpdate is { } previous)
        {
            KinqWindowsUpdate.TryDelete(previous.Archive);
            _kinqActionJournal.TryAppend(KinqActionEvent.STAGED_CLEAR_REQUESTED);
        }
        _kinqStagedUpdate = null;
        return new { cancelled = true };
    }

    internal void RefreshKinqStartupIfEnabled()
    {
        if (isolated || !_settings.StartWithWindowsEnabled) return;
        try { new StartupRegistrationService().SetEnabled(true); }
        catch (Exception ex) { PushNotice("Новая версия запущена; не удалось перенести автозапуск. Проверьте настройку: " + ex.Message, "warn"); }
    }
}
