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
            new("youtube-image-cdn", "CDN изображений", "i.ytimg.com", "/"),
            new("youtube-video-redirector", "Видеоредиректор (TLS/HTTP)", "redirector.googlevideo.com", "/")
        ],
        "discord" =>
        [
            new("discord-web", "Сайт Discord", "discord.com", "/"),
            new("discord-discovery", "Публичный Gateway API", "discord.com", "/api/v10/gateway"),
            new("discord-gateway", "Gateway WebSocket", "gateway.discord.gg", "/?v=10&encoding=json", true),
            new("discord-cdn", "CDN медиа (TLS/HTTP)", "cdn.discordapp.com", "/")
        ],
        _ => throw new ArgumentException("Выберите YouTube или Discord.")
    };

    internal static Task<KinqServiceDiagnosticReport> CheckAsync(string service, CancellationToken token) =>
        CheckAsync(service, (endpoint, ct) => KinqHealthProbe.CheckOneAsync(endpoint.Domain, ct, endpoint.Path, endpoint.WebSocket), token);

    // Injectable runner lets tests verify endpoint selection, cancellation and status without live traffic.
    internal static async Task<KinqServiceDiagnosticReport> CheckAsync(string service,
        Func<KinqServiceEndpoint, CancellationToken, Task<KinqHealthResult>> check, CancellationToken token)
    {
        var endpoints = Endpoints(service);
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
