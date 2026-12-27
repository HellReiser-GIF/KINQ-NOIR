using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZapretManager.Services;

internal sealed record KinqDiagnosticContext(string Mode, string? ProfileKey, string? ProfileLabel, string? InstallationKey)
{
    internal static readonly KinqDiagnosticContext Unknown = new("not-confirmed", null, null, null);
    internal bool Confirmed => Mode is "manual" or "service" && ProfileKey is { Length: 64 } && ProfileKey.All(Uri.IsHexDigit) &&
        InstallationKey is { Length: 64 } && InstallationKey.All(Uri.IsHexDigit);
    internal bool SameAs(KinqDiagnosticContext other) => Confirmed && other.Confirmed && Mode == other.Mode &&
        ProfileKey == other.ProfileKey && InstallationKey == other.InstallationKey;
}
internal sealed record KinqDiagnosticSnapshot(KinqServiceDiagnosticReport Report, KinqDiagnosticContext Context, bool IsRetry, string Slot);
internal sealed record KinqDiagnosticHistory(int Format, KinqDiagnosticSnapshot[] Latest, KinqDiagnosticSnapshot[] LastFull, KinqDiagnosticSnapshot[] LastSuccess)
{
    internal static readonly KinqDiagnosticHistory Empty = new(1, [], [], []);
}

/// <summary>Local bounded diagnostics only. Reports reconstruct all labels/details from fixed known targets.</summary>
internal sealed class KinqServiceDiagnosticHistory(string fileName)
{
    private const int MaxSlots = 4;
    private const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };
    private readonly object _gate = new();

    internal static string Explanation(string status) => status switch
    {
        "ok" => "HTTPS 2xx/3xx; получены заголовки, содержимое не проверено.",
        "http-error" => "Получен HTTP-ответ вне 2xx/3xx; это не доказывает сетевой сбой.",
        "ws-ok" => "Подтверждён WebSocket Upgrade 101; сессия чата не открывалась.",
        "ws-rejected" => "Получен HTTP-ответ, но WebSocket Upgrade не подтверждён.",
        "timeout" => "Нет ответа за отведённое время. Проверьте соединение и повторите позже.",
        "dns-error" => "Не получен публичный адрес домена. Проверьте настройки DNS.",
        "tls-error" => "Не установлено защищённое соединение или не пройдена проверка сертификата.",
        "network-error" => "Не удалось установить сетевое соединение; причина может быть локальной или внешней.",
        "restricted" => "Непубличный адрес: проверка не выполнялась по правилам безопасности.",
        _ => throw new InvalidDataException("Неизвестный результат диагностики.")
    };

    internal static KinqDiagnosticSnapshot Normalize(KinqDiagnosticSnapshot snapshot)
    {
        if (snapshot is null || snapshot.Slot is not ("A" or "B")) throw new InvalidDataException("Недопустимый слот диагностики.");
        var report = snapshot.Report ?? throw new InvalidDataException("Нет отчёта.");
        var endpoints = KinqServiceDiagnostics.Endpoints(report.Service);
        if (report.CheckedAt == default || report.Rows is null || report.Rows.Length == 0 ||
            report.Rows.Length > endpoints.Count || (!snapshot.IsRetry && report.Rows.Length != endpoints.Count))
            throw new InvalidDataException("Неверное количество целей диагностики.");
        var saved = new Dictionary<string, KinqServiceDiagnosticRow>(StringComparer.Ordinal);
        foreach (var row in report.Rows)
        {
            if (row is null || string.IsNullOrEmpty(row.Id) || !saved.TryAdd(row.Id, row))
                throw new InvalidDataException("Повторяющаяся или отсутствующая цель диагностики.");
        }
        var rows = endpoints.Where(e => saved.ContainsKey(e.Id)).Select(e =>
        {
            var r = saved[e.Id];
            var explanation = Explanation(r.Status);
            bool answered = r.Status is "ok" or "http-error" or "ws-ok" or "ws-rejected";
            if (answered != r.HttpStatus.HasValue || r.HttpStatus is < 100 or > 599 || r.ElapsedMs is < 0 or > 600000 ||
                (e.WebSocket && answered && r.Status is not ("ws-ok" or "ws-rejected")) ||
                (!e.WebSocket && r.Status is "ws-ok" or "ws-rejected") ||
                (r.Status == "ok" && r.HttpStatus is not (>= 200 and < 400)) ||
                (r.Status == "http-error" && r.HttpStatus is >= 200 and < 400) ||
                (r.Status == "ws-ok" && r.HttpStatus != 101))
                throw new InvalidDataException("Некорректный результат проверки.");
            return new KinqServiceDiagnosticRow(e.Id, e.Label, e.Endpoint, r.Status, r.HttpStatus, r.ElapsedMs, explanation);
        }).ToArray();
        if (rows.Length != saved.Count) throw new InvalidDataException("Неизвестная цель диагностики.");
        var context = snapshot.Context;
        if (context is null || !context.Confirmed || string.IsNullOrWhiteSpace(context.ProfileLabel) || context.ProfileLabel.Length > 160 ||
            context.ProfileLabel.Any(char.IsControl) || context.ProfileLabel.IndexOfAny(['/', '\\']) >= 0)
            context = KinqDiagnosticContext.Unknown;
        return new(report with { Rows = rows }, context, snapshot.IsRetry, snapshot.Slot);
    }

    // Success here means every HTTPS target responded and the WSS upgrade (if any) was confirmed; not media or login functionality.
    internal static bool FullTransportSuccess(KinqDiagnosticSnapshot value) => !value.IsRetry &&
        value.Report.Rows.Length == KinqServiceDiagnostics.Endpoints(value.Report.Service).Count && value.Report.Rows.All(r => r.HttpStatus.HasValue && (!r.Endpoint.StartsWith("wss://", StringComparison.Ordinal) || r.Status == "ws-ok"));

    internal KinqDiagnosticHistory Load()
    {
        lock (_gate) return LoadCore();
    }

    private KinqDiagnosticHistory LoadCore()
    {
        try
        {
            var info = new FileInfo(fileName);
            if (!info.Exists || info.Length is < 2 or > MaxBytes) return KinqDiagnosticHistory.Empty;
            using var stream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 2 or > MaxBytes) return KinqDiagnosticHistory.Empty;
            var state = JsonSerializer.Deserialize<KinqDiagnosticHistory>(stream, Options);
            if (state is null || state.Format != 1 || state.Latest is null || state.LastFull is null || state.LastSuccess is null ||
                state.Latest.Length > MaxSlots || state.LastFull.Length > MaxSlots || state.LastSuccess.Length > MaxSlots) return KinqDiagnosticHistory.Empty;
            var latest = state.Latest.Select(Normalize).ToArray();
            var full = state.LastFull.Select(Normalize).ToArray();
            var success = state.LastSuccess.Select(Normalize).ToArray();
            if (full.Any(s => s.IsRetry) || !success.All(FullTransportSuccess) ||
                !DistinctSlots(latest) || !DistinctSlots(full) || !DistinctSlots(success)) return KinqDiagnosticHistory.Empty;
            return new(1, latest, full, success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or InvalidDataException)
        { return KinqDiagnosticHistory.Empty; }
    }

    internal KinqDiagnosticHistory Append(KinqDiagnosticSnapshot snapshot, CancellationToken token)
    {
        snapshot = Normalize(snapshot);
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            var old = LoadCore();
            var latest = SetSlot(old.Latest, snapshot);
            var full = snapshot.IsRetry ? old.LastFull : SetSlot(old.LastFull, snapshot);
            var success = FullTransportSuccess(snapshot) ? SetSlot(old.LastSuccess, snapshot) : old.LastSuccess;
            var state = new KinqDiagnosticHistory(1, latest, full, success);
            token.ThrowIfCancellationRequested();
            AtomicFile.Write(fileName, JsonSerializer.SerializeToUtf8Bytes(state, Options));
            return state;
        }
    }

    private static bool DistinctSlots(IEnumerable<KinqDiagnosticSnapshot> snapshots) => snapshots.Select(v => (v.Report.Service, v.Slot)).Distinct().Count() == snapshots.Count();
    private static KinqDiagnosticSnapshot[] SetSlot(KinqDiagnosticSnapshot[] values, KinqDiagnosticSnapshot value) =>
        new[] { value }.Concat(values.Where(v => v.Report.Service != value.Report.Service || v.Slot != value.Slot)).Take(MaxSlots).ToArray();
    internal static KinqDiagnosticSnapshot? FindSlot(KinqDiagnosticSnapshot[] values, string service, string slot) =>
        values.FirstOrDefault(v => v.Report.Service == service && v.Slot == slot);
    internal static bool Comparable(KinqDiagnosticSnapshot? a, KinqDiagnosticSnapshot? b) =>
        a is not null && b is not null && !a.IsRetry && !b.IsRetry && a.Report.Service == b.Report.Service &&
        a.Slot != b.Slot && a.Context.Confirmed && b.Context.Confirmed && a.Context.Mode == b.Context.Mode && a.Context.InstallationKey == b.Context.InstallationKey && a.Context.ProfileKey != b.Context.ProfileKey &&
        a.Report.Rows.Select(r => r.Id).SequenceEqual(b.Report.Rows.Select(r => r.Id));

    internal static string RedactedExport(KinqDiagnosticSnapshot value)
    {
        // Never copy raw profile names/keys, paths, custom domains, raw URLs, query strings, IPs, exception details, account data or logs.
        var snapshot = Normalize(value);
        var report = snapshot.Report;
        var text = new StringBuilder();
        text.AppendLine("KINQ NOIR — локальный отчёт сетевой диагностики");
        text.AppendLine($"Сервис: {(report.Service == "youtube" ? "YouTube" : "Discord")}");
        text.AppendLine(snapshot.IsRetry ? "Повторная проверка неответивших целей, отдельный замер." : "Полная проверка фиксированных целей.");
        text.AppendLine(snapshot.Context.Confirmed ? "Профиль менеджера определён до и после замера; путь трафика не доказан." : "Активный профиль менеджера не подтверждён.");
        text.AppendLine($"Ответов транспорта: {report.Rows.Count(r => r.HttpStatus.HasValue)}/{report.Rows.Length}");
        foreach (var row in report.Rows)
            text.AppendLine($"{row.Id}: {row.Status}; HTTP {row.HttpStatus?.ToString() ?? "—"}; {row.ElapsedMs?.ToString() ?? "—"} мс; {row.Detail}");
        text.AppendLine("HTTP/WebSocket не доказывают работу видео, голоса, чата или входа в аккаунт.");
        return text.ToString();
    }
}
