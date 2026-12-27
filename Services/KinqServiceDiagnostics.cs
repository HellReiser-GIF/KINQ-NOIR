namespace ZapretManager.Services;

internal sealed record KinqServiceEndpoint(string Id, string Label, string Domain, string Path, bool WebSocket = false)
{
    internal string Endpoint => (WebSocket ? "wss://" : "https://") + Domain + Path;
}
internal sealed record KinqServiceDiagnosticRow(string Id, string Label, string Endpoint,
    string Status, int? HttpStatus, long? ElapsedMs, string Detail);
internal sealed record KinqServiceDiagnosticReport(string Service, DateTimeOffset CheckedAt,
    KinqServiceDiagnosticRow[] Rows);

/// <summary>Fixed, bounded public service endpoints only. No account data or media downloads.</summary>
internal static class KinqServiceDiagnostics
{
    internal static IReadOnlyList<KinqServiceEndpoint> Endpoints(string service) => service switch
    {
        "youtube" =>
        [
            new("youtube-site", "Сайт YouTube", "www.youtube.com", "/"),
            new("youtube-connectivity", "HTTP-запрос YouTube", "www.youtube.com", "/generate_204"),
            new("youtube-root", "Основной домен", "youtube.com", "/"),
            new("youtube-mobile", "Мобильная версия", "m.youtube.com", "/"),
            new("youtube-short", "Короткие ссылки", "youtu.be", "/"),
            new("youtube-embed", "Встроенный плеер (TLS/HTTP)", "www.youtube-nocookie.com", "/"),
            new("youtube-api", "YouTube Data API (без ключа)", "youtube.googleapis.com", "/youtube/v3/videos?part=id"),
            new("youtube-app-api", "API клиента (TLS/HTTP)", "youtubei.googleapis.com", "/"),
            new("youtube-image-cdn", "CDN изображений", "i.ytimg.com", "/"),
            new("youtube-image-alt", "Альтернативный CDN изображений", "i9.ytimg.com", "/"),
            new("youtube-static", "Статические ресурсы", "s.ytimg.com", "/"),
            new("youtube-avatars", "Аватары каналов", "yt3.ggpht.com", "/"),
            new("youtube-avatars-alt", "Аватары каналов (другой CDN)", "yt3.googleusercontent.com", "/"),
            new("youtube-video-redirector", "Видеоредиректор (TLS/HTTP)", "redirector.googlevideo.com", "/"),
            new("youtube-video-manifest", "Сервер манифестов (TLS/HTTP)", "manifest.googlevideo.com", "/")
        ],
        "discord" =>
        [
            new("discord-web", "Сайт Discord", "discord.com", "/"),
            new("discord-discovery", "Публичный Gateway API", "discord.com", "/api/v10/gateway"),
            new("discord-gateway", "Gateway WebSocket", "gateway.discord.gg", "/?v=10&encoding=json", true),
            new("discord-cdn", "CDN медиа (TLS/HTTP)", "cdn.discordapp.com", "/embed/avatars/0.png"),
            new("discord-media", "Медиапрокси", "media.discordapp.net", "/"),
            new("discord-image-proxy-1", "Прокси изображений 1", "images-ext-1.discordapp.net", "/"),
            new("discord-image-proxy-2", "Прокси изображений 2", "images-ext-2.discordapp.net", "/"),
            new("discord-updates", "Обновления клиента", "updates.discord.com", "/"),
            new("discord-invites", "Приглашения", "discord.gg", "/"),
            new("discord-legacy", "Домен клиента (редирект)", "discordapp.com", "/"),
            new("discord-download", "Загрузки клиента (TLS/HTTP)", "stable.dl2.discordapp.net", "/"),
            new("discord-attachments", "Хранилище вложений (TLS/HTTP; без загрузки)", "discord-attachments-uploads-prd.storage.googleapis.com", "/"),
            new("discord-status", "Страница состояния (вспомогательная)", "discordstatus.com", "/")
        ],
        _ => throw new ArgumentException("Выберите YouTube или Discord.")
    };

    internal static Task<KinqServiceDiagnosticReport> CheckAsync(string service, CancellationToken token) =>
        CheckAsync(service, (endpoint, ct) => KinqHealthProbe.CheckOneAsync(endpoint.Domain, ct, endpoint.Path, endpoint.WebSocket), token);

    internal static Task<KinqServiceDiagnosticReport> RetryAsync(KinqServiceDiagnosticReport prior, CancellationToken token) =>
        RetryAsync(prior, (endpoint, ct) => KinqHealthProbe.CheckOneAsync(endpoint.Domain, ct, endpoint.Path, endpoint.WebSocket), token);

    internal static Task<KinqServiceDiagnosticReport> RetryAsync(KinqServiceDiagnosticReport prior,
        Func<KinqServiceEndpoint, CancellationToken, Task<KinqHealthResult>> check, CancellationToken token)
    {
        var ids = prior.Rows.Where(Retryable).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0) throw new InvalidOperationException("Нет неответивших целей для повторной проверки.");
        var endpoints = Endpoints(prior.Service).Where(e => ids.Contains(e.Id)).ToArray();
        if (endpoints.Length != ids.Count) throw new ArgumentException("Неизвестная цель проверки.");
        return CheckEndpointsAsync(prior.Service, endpoints, check, token);
    }

    // Any HTTP response, including a rejected WSS upgrade, is evidence of transport response.
    // Never retry a restricted address: policy rejection is not a timeout.
    internal static bool Retryable(KinqServiceDiagnosticRow row) => row.HttpStatus is null &&
        row.Status is "timeout" or "dns-error" or "tls-error" or "network-error";

    // Injectable runner lets tests verify endpoint selection, cancellation and status without live traffic.
    internal static async Task<KinqServiceDiagnosticReport> CheckAsync(string service,
        Func<KinqServiceEndpoint, CancellationToken, Task<KinqHealthResult>> check, CancellationToken token)
    {
        return await CheckEndpointsAsync(service, Endpoints(service), check, token);
    }

    private static async Task<KinqServiceDiagnosticReport> CheckEndpointsAsync(string service,
        IReadOnlyList<KinqServiceEndpoint> endpoints, Func<KinqServiceEndpoint, CancellationToken, Task<KinqHealthResult>> check, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var limit = new SemaphoreSlim(2);
        var rows = await Task.WhenAll(endpoints.Select(async endpoint =>
        {
            await limit.WaitAsync(token);
            try
            {
                var result = await check(endpoint, token);
                token.ThrowIfCancellationRequested();
                return new KinqServiceDiagnosticRow(endpoint.Id, endpoint.Label, endpoint.Endpoint,
                    result.Status, result.HttpStatus, result.ElapsedMs, result.Detail);
            }
            finally { limit.Release(); }
        }));
        token.ThrowIfCancellationRequested();
        return new(service, DateTimeOffset.UtcNow, rows);
    }
}
