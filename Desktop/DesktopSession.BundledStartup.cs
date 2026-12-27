using ZapretManager.Models;
using ZapretManager.Services;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private bool TryAttachBundledOnStartup(string? activeUpdateTransactionId)
    {
        if (_installation is not null || !string.IsNullOrWhiteSpace(_settings.LastInstallationPath) ||
            HasCriticalStartupError || HasBlockedFlowsealRecovery ||
            !string.IsNullOrWhiteSpace(activeUpdateTransactionId))
            return false;

        try
        {
            var candidate = _discovery.DiscoverBundledOnFirstStart(AppContext.BaseDirectory, _settings.LastInstallationPath);
            if (candidate is null) return false;

            var previous = _settings.LastInstallationPath;
            _settings.LastInstallationPath = candidate.RootPath;
            try { settingsService.SaveMigrated(_settings); }
            catch
            {
                _settings.LastInstallationPath = previous;
                throw;
            }

            _installation = candidate;
            Log("Папка Zapret из комплекта подключена автоматически.");
            PushNotice("Папка Zapret подключена автоматически. Сетевой профиль не запущен.", "ok");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                                   ArgumentException or System.Text.Json.JsonException or System.Security.SecurityException)
        {
            const string text = "Папка из комплекта не подключена. Откройте «Компоненты» → «Ещё» → «Подключить папку».";
            _checks.Add(new DiagnosticCheck("Установка Zapret", "warn", text));
            Log(text + " " + ex.Message, "warn");
            PushNotice(text, "warn");
            return false;
        }
    }
}
