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

    // Mirrors project-listed domains plus vetted diagnostic endpoints; no claim that dynamic CDN hosts remain online.
    // Diagnostic-only targets are intentionally excluded from the strategy score: they may be outside the default split pack.
    private static readonly string[] ListedYouTube =
    [
            "youtu.be",
            "youtube.com",
            "i.ytimg.com",
            "i9.ytimg.com",
            "yt3.ggpht.com",
            "yt4.ggpht.com",
            "googleapis.com",
            "jnn-pa.googleapis.com",
            "googleusercontent.com",
            "signaler-pa.youtube.com",
            "youtubei.googleapis.com",
            "manifest.googlevideo.com",
            "yt3.googleusercontent.com",
            "rr1---sn-4axm-n8vs.googlevideo.com",
            "rr1---sn-gvnuxaxjvh-o8ge.googlevideo.com",
            "rr1---sn-ug5onuxaxjvh-p3ul.googlevideo.com",
            "rr1---sn-ug5onuxaxjvh-n8v6.googlevideo.com",
            "rr4---sn-q4flrnsl.googlevideo.com",
            "rr10---sn-gvnuxaxjvh-304z.googlevideo.com",
            "rr14---sn-n8v7kn7r.googlevideo.com",
            "rr16---sn-axq7sn76.googlevideo.com",
            "rr1---sn-8ph2xajvh-5xge.googlevideo.com",
            "rr1---sn-gvnuxaxjvh-5gie.googlevideo.com",
            "rr12---sn-gvnuxaxjvh-bvwz.googlevideo.com",
            "rr5---sn-n8v7knez.googlevideo.com",
            "rr1---sn-u5uuxaxjvhg0-ocje.googlevideo.com",
            "rr2---sn-q4fl6ndl.googlevideo.com",
            "rr5---sn-gvnuxaxjvh-n8vk.googlevideo.com",
            "rr4---sn-jvhnu5g-c35d.googlevideo.com",
            "rr1---sn-q4fl6n6y.googlevideo.com",
            "rr2---sn-hgn7ynek.googlevideo.com",
            "rr1---sn-xguxaxjvh-gufl.googlevideo.com"
    ];
    private static readonly string[] ListedDiscord =
    [
            "dis.gd",
            "discord.co",
            "discord.gg",
            "discord.app",
            "discord.com",
            "discord.dev",
            "discord.new",
            "discord.gift",
            "discord.gifts",
            "discord.media",
            "discord.store",
            "discord.design",
            "discordapp.com",
            "discordcdn.com",
            "discordsez.com",
            "discordsays.com",
            "discordmerch.com",
            "discordpartygames.com",
            "discordactivities.com",
            "stable.dl2.discordapp.net",
            "discord-attachments-uploads-prd.storage.googleapis.com"
    ];
    private static readonly HashSet<string> PrimaryYouTube = new(StringComparer.OrdinalIgnoreCase)
    {
        "www.youtube.com", "youtube.com", "m.youtube.com", "youtu.be", "i.ytimg.com", "i9.ytimg.com",
        "s.ytimg.com", "redirector.googlevideo.com", "manifest.googlevideo.com"
    };
    private static readonly HashSet<string> PrimaryDiscord = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com", "gateway.discord.gg", "cdn.discordapp.com", "media.discordapp.net",
        "images-ext-1.discordapp.net", "images-ext-2.discordapp.net", "updates.discord.com",
        "discord.gg", "discordapp.com", "stable.dl2.discordapp.net"
    };
    internal static IReadOnlyList<ZapretManager.Models.ConnectivityTarget> StrategyTargets(string service)
    {
        var endpoints = Endpoints(service);
        var listed = service == "youtube" ? ListedYouTube : ListedDiscord;
        var primary = service == "youtube" ? PrimaryYouTube : PrimaryDiscord;
        // Prefer useful bounded paths instead of generic roots and deduplicate by hostname.
        var preferred = endpoints.OrderByDescending(x => x.Id is "youtube-connectivity" or "discord-discovery" or "discord-cdn")
            .Select(x => new Uri("https://" + x.Domain + x.Path))
            .Concat(listed.Select(x => new Uri("https://" + x + "/")))
            .DistinctBy(x => x.Host, StringComparer.OrdinalIgnoreCase);
        return preferred.Select(x => new ZapretManager.Models.ConnectivityTarget
        {
            Name = x.Host, PingHost = x.Host, Url = x, IsDiagnosticOnly = !primary.Contains(x.Host)
        }).ToArray();
    }
    internal static string StrategyTargetGroupText(string service) =>
        string.Join(", ", StrategyTargets(service).Select(x => x.Url!.AbsoluteUri));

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
