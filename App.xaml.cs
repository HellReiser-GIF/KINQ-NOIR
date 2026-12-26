using System.Windows;
using ZapretManager.Services;
using ZapretManager.Desktop;
using ZapretManager.ViewModels;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using System.ServiceProcess;
using System.Security.Cryptography;
using Forms = System.Windows.Forms;

namespace ZapretManager;

public partial class App : System.Windows.Application
{
    private const string InstanceMutexNamePrefix = @"Local\ZapretManager.Instance.";
    private const string ActivateEventNamePrefix = @"Local\ZapretManager.Activate.";
    private const string AdminTaskLogEnvironmentVariable = "ZAPRETMANAGER_ADMIN_TASK_LOG";

    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateEventRegistration;

    protected override async void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length > 0 &&
            string.Equals(e.Args[0], "--service-host", StringComparison.OrdinalIgnoreCase))
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            ZapretWindowsService.RunFromArguments(e.Args);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += App_DispatcherUnhandledException;
        Forms.Application.ThreadException += Application_ThreadException;

        if (e.Args.Length > 0)
        {
            var adminTaskLogPath = Environment.GetEnvironmentVariable(AdminTaskLogEnvironmentVariable);
            try
            {
                var exitCode = await AdminTaskDispatcher.TryRunAsync(e.Args);
                TryWriteAdminTaskLog(adminTaskLogPath, exitCode.HasValue ? $"EXIT={exitCode.Value}" : "NO_MATCH");
                if (exitCode.HasValue)
                {
                    Shutdown(exitCode.Value);
                    return;
                }
            }
            catch (Exception ex)
            {
                TryWriteAdminTaskLog(adminTaskLogPath, ex.ToString());
                DialogService.ShowError(ex, "Zapret Manager");
                Shutdown(1);
                return;
            }
        }

        // New build waits for the old manager only when the verified updater requested a restart.
        var waitArg = e.Args.FirstOrDefault(arg => arg.StartsWith("--kinq-wait-for-pid=", StringComparison.Ordinal));
        if (waitArg is not null)
        {
            try
            {
                var parts = waitArg["--kinq-wait-for-pid=".Length..].Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out var pid) || pid <= 0 ||
                    !long.TryParse(parts[1], out var ticks)) throw new InvalidDataException("Некорректный аргумент перезапуска.");
                try
                {
                    using var previous = System.Diagnostics.Process.GetProcessById(pid);
                    if (previous.StartTime.ToUniversalTime().Ticks == ticks)
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                        await previous.WaitForExitAsync(timeout.Token);
                    }
                }
                catch (ArgumentException) { } // The old process already exited.
            }
            catch (Exception ex)
            {
                DialogService.ShowError(new InvalidOperationException("Старая версия KINQ NOIR ещё работает. Закройте её и откройте новую версию.", ex), "KINQ NOIR");
                Shutdown(1);
                return;
            }
        }

        if (!EnsureSingleInstance())
        {
            Shutdown();
            return;
        }

        try
        {
            var startHidden = e.Args.Any(arg => string.Equals(arg, "--start-hidden", StringComparison.OrdinalIgnoreCase));
            // NOIR 1.3.1 uses only the guarded interface; the unguarded original legacy UI is not a fallback.
            var updateAck = ParseUpdateAckContext(e.Args, startHidden);
            const string settingsPrefix = "--settings-directory=";
            var settingsArgument = e.Args.FirstOrDefault(arg => arg.StartsWith(settingsPrefix, StringComparison.OrdinalIgnoreCase));
            var isolatedDirectory = settingsArgument is null ? null : Path.GetFullPath(settingsArgument[settingsPrefix.Length..].Trim().Trim('"'));
            var desktop = new DesktopWindow(isolatedDirectory, updateAck, waitArg is not null && e.Args.Contains("--kinq-renew-startup"));
            MainWindow = desktop;
            if (!startHidden) desktop.BringToFront();
            else desktop.ConfirmHiddenStartupIfNeeded();
            return;
        }
        catch (Exception ex)
        {
            DialogService.ShowError(ex, "Zapret Manager");
            Shutdown(1);
        }
    }

    internal void SwitchToClassicWindow(bool startHidden)
    {
        OpenClassicMainWindow(startHidden);
    }

    private void OpenClassicMainWindow(bool startHidden)
    {
        var viewModel = new MainViewModel();

        var window = new MainWindow(startHidden, viewModel.UseLightThemeEnabled)
        {
            DataContext = viewModel
        };

        if (startHidden)
        {
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.WindowState = WindowState.Minimized;
        }

        MainWindow = window;
        window.Show();
        if (!startHidden)
        {
            window.Activate();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= App_DispatcherUnhandledException;
        Forms.Application.ThreadException -= Application_ThreadException;
        _activateEventRegistration?.Unregister(null);
        _activateEvent?.Dispose();

        if (_ownsInstanceMutex && _instanceMutex is not null)
        {
            _instanceMutex.ReleaseMutex();
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private bool EnsureSingleInstance()
    {
        var instanceKey = ResolveInstanceKey();
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexNamePrefix + instanceKey, out var createdNew);
        _ownsInstanceMutex = createdNew;
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventNamePrefix + instanceKey);

        if (!createdNew)
        {
            _activateEvent.Set();
            return false;
        }

        _activateEventRegistration = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is MainWindow mainWindow)
                {
                    mainWindow.BringToFrontFromExternal();
                }
                else if (MainWindow is DesktopWindow desktop)
                {
                    desktop.BringToFront();
                }
            }),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        return true;
    }

    private static string ResolveInstanceKey()
    {
        var processPath = Environment.ProcessPath;
        var pathSeed = !string.IsNullOrWhiteSpace(processPath)
            ? processPath
            : Path.Combine(AppContext.BaseDirectory, "ZapretManager.exe");
        var fullPath = Path.GetFullPath(pathSeed).ToUpperInvariant();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath));
        return Convert.ToHexString(bytes[..8]);
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        DialogService.ShowError(e.Exception, "Zapret Manager");
        e.Handled = true;
    }

    private void Application_ThreadException(object sender, ThreadExceptionEventArgs e)
    {
        DialogService.ShowError(e.Exception, "Zapret Manager");
    }

    private static ZapretManager.Models.UpdateAckContext? ParseUpdateAckContext(string[] args, bool startHidden)
    {
        const string txPrefix = "--update-tx=";
        const string ackPrefix = "--update-ack=";
        var txArg = args.FirstOrDefault(arg => arg.StartsWith(txPrefix, StringComparison.OrdinalIgnoreCase));
        var ackArg = args.FirstOrDefault(arg => arg.StartsWith(ackPrefix, StringComparison.OrdinalIgnoreCase));
        if (txArg is null || ackArg is null)
        {
            return null;
        }

        var txId = txArg[txPrefix.Length..].Trim();
        var ackPath = ackArg[ackPrefix.Length..].Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(txId) || string.IsNullOrWhiteSpace(ackPath))
        {
            return null;
        }

        return new ZapretManager.Models.UpdateAckContext(txId, Path.GetFullPath(ackPath), startHidden);
    }

    private static void TryWriteAdminTaskLog(string? path, string content)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content);
        }
        catch
        {
        }
    }

}
