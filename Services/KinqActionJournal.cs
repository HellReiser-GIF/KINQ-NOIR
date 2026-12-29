using System.Text;

namespace ZapretManager.Services;

// Intentional closed vocabulary. Never record URLs, versions, paths, errors, profile names or timestamps.
internal enum KinqActionEvent
{
    UPDATE_CURRENT, UPDATE_VERIFIED, CHECK_FAILED, CHECK_CANCELLED,
    LAUNCH_REQUESTED, INSTALL_FAILED, INSTALL_CANCELLED, STAGED_CLEAR_REQUESTED,
    DIAGNOSTIC_COMPLETED, DIAGNOSTIC_FAILED, DIAGNOSTIC_CANCELLED
}

internal sealed class KinqActionJournal(string settingsDirectory)
{
    internal const int Limit = 24;
    internal const int MaxBytes = 1024;
    private readonly string _path = Path.Combine(settingsDirectory, "noir-action-journal-v1.txt");
    private readonly object _gate = new();

    internal KinqActionEvent[] Read()
    {
        lock (_gate) return ReadCore();
    }

    private KinqActionEvent[] ReadCore()
    {
        try
        {
            if ((File.GetAttributes(_path) & FileAttributes.ReparsePoint) != 0)
                throw InvalidJournal();
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxBytes) throw InvalidJournal();
        var buffer = new byte[MaxBytes + 1];
        var count = stream.ReadAtLeast(buffer, buffer.Length, false);
        if (count > MaxBytes) throw InvalidJournal();
        if (count == 0) return [];
        // Exact ASCII allowlist; Enum.TryParse alone would accept numeric values.
        var lines = Encoding.ASCII.GetString(buffer, 0, count).Split('\n');
        if (lines.Length > Limit) throw InvalidJournal();
        var events = new KinqActionEvent[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Enum.TryParse<KinqActionEvent>(lines[i], out var e) || Enum.GetName(e) != lines[i])
                throw InvalidJournal();
            events[i] = e;
        }
        return events;
    }

    internal bool TryAppend(KinqActionEvent value)
    {
        if (!Enum.IsDefined(value)) return false;
        lock (_gate)
        {
            try
            {
                var old = ReadCore();
                var next = new[] { value }.Concat(old).Take(Limit);
                AtomicFile.Write(_path, Encoding.ASCII.GetBytes(string.Join("\n", next)));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A failed journal write must never change or block the actual operation.
                return false;
            }
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            try
            {
                if ((File.GetAttributes(_path) & FileAttributes.ReparsePoint) != 0)
                    throw InvalidJournal();
            }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            AtomicFile.Write(_path, []);
        }
    }

    private static InvalidDataException InvalidJournal() => new("История действий повреждена или недоступна.");
}
