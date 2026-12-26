using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace ZapretManager.Services;

internal sealed record KinqHealthResult(string Domain, string Status, int? HttpStatus, long? ElapsedMs, string Detail)
{
    public bool Responded => HttpStatus.HasValue;
}

/// <summary>One-shot HTTPS header checks. No cookies, redirects, proxy, credentials, response body or persistent telemetry.</summary>
internal static class KinqHealthProbe
{
    internal static readonly string[] ControlDomains = ["example.com", "www.microsoft.com", "www.cloudflare.com"];
    private static readonly string[] ReservedSuffixes = ["localhost", "local", "internal", "lan", "home", "test", "invalid", "example", "onion", "corp"];

    internal static string NormalizeDomain(string input)
    {
        if (input is null || input.Length > 300) throw new ArgumentException("Укажите публичный HTTPS-домен.");
        var value = input.Trim();
        if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) value = value[8..];
        if (value.EndsWith('/')) value = value[..^1];
        value = value.TrimEnd('.');
        if (value.Length == 0 || value.Contains(':') || value.Contains('/') || value.Contains('\\') ||
            value.Contains('?') || value.Contains('#') || value.Contains('@') || value.Contains('%') ||
            value.Any(char.IsWhiteSpace))
            throw new ArgumentException("Введите только домен без пути, порта, параметров и логина.");
        string ascii;
        try { ascii = new IdnMapping().GetAscii(value).ToLowerInvariant(); }
        catch (ArgumentException) { throw new ArgumentException("Некорректное доменное имя."); }
        var labels = ascii.Split('.');
        if (ascii.Length > 253 || labels.Length < 2 || IPAddress.TryParse(ascii, out _) ||
            ReservedSuffixes.Contains(labels[^1], StringComparer.OrdinalIgnoreCase) ||
            labels.Any(l => l.Length is < 1 or > 63 || l[0] == '-' || l[^1] == '-' ||
                l.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) || labels[^1].All(char.IsDigit))
            throw new ArgumentException("Разрешены только публичные доменные имена.");
        return ascii;
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            // Reject special-use, private, benchmark, documentation, multicast and link-local ranges.
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224 ||
                b[0] == 100 && b[1] >= 64 && b[1] <= 127 ||
                b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 ||
                b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] is 0 or 2 || b[1] == 88 && b[2] == 99) ||
                b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100) ||
                b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;
        // Require conventional global unicast 2000::/3; exclude 6to4, Teredo and documentation/special-use prefixes.
        if ((b[0] & 0xE0) != 0x20 || address.ScopeId != 0) return false;
        if (b[0] == 0x20 && b[1] == 0x02) return false;
        if (b[0] == 0x20 && b[1] == 0x01 && (b[2] < 2 || b[2] == 0x0d && b[3] == 0xb8)) return false;
        if (b[0] == 0x3f && b[1] == 0xff && b[2] < 0x10) return false;
        return true;
    }

    internal static async Task<KinqHealthResult[]> CheckAsync(IEnumerable<string> domains, CancellationToken token)
    {
        var normalized = domains.Select(NormalizeDomain).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length is < 1 or > 8) throw new ArgumentException("Укажите от одного до восьми доменов.");
        using var limit = new SemaphoreSlim(4);
        return await Task.WhenAll(normalized.Select(async domain =>
        {
            await limit.WaitAsync(token);
            try { return await CheckOneAsync(domain, token); }
            finally { limit.Release(); }
        }));
    }

    internal static async Task<KinqHealthResult> CheckOneAsync(string domain, CancellationToken token, string path = "/", bool webSocket = false)
    {
        domain = NormalizeDomain(domain);
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Contains('#') || path.Any(char.IsControl))
            throw new ArgumentException("Недопустимый путь HTTPS-проверки.");
        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        var resolved = false;
        var blockedAddress = false;
        try
        {
            using var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                Credentials = null,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                MaxResponseHeadersLength = 16,
                ConnectCallback = async (context, ct) =>
                {
                    var endpoint = context.DnsEndPoint;
                    if (!string.Equals(endpoint.Host, domain, StringComparison.OrdinalIgnoreCase) || endpoint.Port != 443)
                        throw new HttpRequestException("Unexpected endpoint");
                    var addresses = await Dns.GetHostAddressesAsync(domain, ct);
                    resolved = addresses.Length > 0;
                    if (addresses.Length == 0) throw new HttpRequestException("No addresses");
                    if (addresses.Any(a => !IsPublicAddress(a)))
                    {
                        blockedAddress = true;
                        throw new HttpRequestException("Non-public DNS result");
                    }
                    // Connect only to validated addresses to avoid DNS rebinding/redirects. IPv4 first when available.
                    foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Take(4))
                    {
                        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(new IPEndPoint(address, 443), ct);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch (SocketException) { socket.Dispose(); }
                        catch { socket.Dispose(); throw; }
                    }
                    throw new HttpRequestException("No connection");
                }
            };
            using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            using var request = new HttpRequestMessage(webSocket ? HttpMethod.Get : HttpMethod.Head, new Uri($"https://{domain}{path}"));
            string? expectedAccept = null;
            if (webSocket)
            {
                // One unauthenticated upgrade handshake, then dispose. No IDENTIFY, messages,
                // heartbeat, account/session token or application frames are sent/read.
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
                var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                request.Headers.TryAddWithoutValidation("Connection", "Upgrade");
                request.Headers.TryAddWithoutValidation("Upgrade", "websocket");
                request.Headers.TryAddWithoutValidation("Sec-WebSocket-Version", "13");
                request.Headers.TryAddWithoutValidation("Sec-WebSocket-Key", nonce);
                expectedAccept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(nonce + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var code = (int)response.StatusCode;
            if (webSocket)
            {
                var accepted = IsWebSocketUpgrade(response, expectedAccept!);
                return new(domain, accepted ? "ws-ok" : "ws-rejected", code, stopwatch.ElapsedMilliseconds,
                    accepted ? "WebSocket Upgrade 101 подтверждён; сессия чата не открывалась"
                        : "TLS/HTTP ответ получен, но WebSocket Upgrade не подтверждён");
            }
            return new(domain, code >= 200 && code < 400 ? "ok" : "http-error", code, stopwatch.ElapsedMilliseconds,
                code >= 200 && code < 400 ? "Получен HTTPS-ответ" : "Сервер ответил; HTTP-код неуспешный");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(domain, "timeout", null, stopwatch.ElapsedMilliseconds, "Превышено время ожидания"); }
        catch (HttpRequestException ex)
        {
            token.ThrowIfCancellationRequested();
            if (blockedAddress) return new(domain, "restricted", null, stopwatch.ElapsedMilliseconds, "DNS указывает на непубличный адрес; запрос не выполнен");
            if (!resolved || ex.HttpRequestError == HttpRequestError.NameResolutionError)
                return new(domain, "dns-error", null, stopwatch.ElapsedMilliseconds, "Не удалось разрешить домен через DNS");
            if (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
                return new(domain, "tls-error", null, stopwatch.ElapsedMilliseconds, "Ошибка TLS или проверки сертификата");
            return new(domain, "network-error", null, stopwatch.ElapsedMilliseconds, "HTTPS-соединение не установлено");
        }
        catch (SocketException)
        { token.ThrowIfCancellationRequested(); return new(domain, "network-error", null, stopwatch.ElapsedMilliseconds, "Ошибка сетевого соединения"); }
    }

    internal static bool IsWebSocketUpgrade(HttpResponseMessage response, string expectedAccept) =>
        (int)response.StatusCode == 101 &&
        response.Headers.TryGetValues("Sec-WebSocket-Accept", out var accepts) &&
        accepts.Count() == 1 && string.Equals(accepts.Single().Trim(), expectedAccept, StringComparison.Ordinal) &&
        response.Headers.Upgrade.Any(x => string.Equals(x.Name, "websocket", StringComparison.OrdinalIgnoreCase)) &&
        response.Headers.Connection.Any(x => string.Equals(x, "Upgrade", StringComparison.OrdinalIgnoreCase));

    internal static bool ControlsFailed(IEnumerable<string> baselineResponding, IEnumerable<KinqHealthResult> after)
    {
        var baseline = baselineResponding.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var results = after.ToDictionary(x => x.Domain, StringComparer.OrdinalIgnoreCase);
        // A DNS/security restriction is not proof of failure caused by the profile.
        return baseline.Length >= 2 && baseline.All(domain => results.TryGetValue(domain, out var item) &&
            !item.Responded && item.Status is "timeout" or "network-error" or "tls-error" or "dns-error");
    }
}
