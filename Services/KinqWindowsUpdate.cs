using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace ZapretManager.Services;

// KINQ NOIR release updater. No upstream updater, arbitrary URL, or executable-only download.
internal sealed class KinqWindowsUpdate
{
    internal const string Repository = "HellReiser-GIF/KINQ-NOIR";
    internal const string CurrentVersion = "1.4.0";
    internal const string StableCatalogUrl = "https://raw.githubusercontent.com/HellReiser-GIF/KINQ-NOIR/main/updates/stable-releases.json";
    internal const long MaxArchive = 256L * 1024 * 1024;
    internal const long MaxExpanded = 768L * 1024 * 1024;
    private static readonly Regex TagPattern = new(@"\Awindows-v(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})(?:-rc\.([1-9]\d{0,3}))?\z", RegexOptions.CultureInvariant);
    private static readonly Regex HashPattern = new(@"\A[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal record Candidate(string Tag, string Version, string Name, long Size, Uri Download, string? Digest, Uri? Checksums);
    internal record Staged(Candidate Release, string Archive, string Sha256);

    internal static (int Major, int Minor, int Patch, int Rc)? ParseTag(string tag)
    {
        var m = TagPattern.Match(tag);
        if (!m.Success) return null;
        return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
            int.Parse(m.Groups[3].Value), m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : int.MaxValue);
    }

    private static bool IsCanonicalDownload(Uri uri, string tag, string name) =>
        uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        uri.AbsolutePath.Equals($"/{Repository}/releases/download/{tag}/{name}", StringComparison.Ordinal);

    internal static Candidate? SelectCandidate(string json, string currentVersion)
    {
        var current = ParseTag("windows-v" + currentVersion) ?? throw new InvalidDataException("Версия KINQ NOIR некорректна.");
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Некорректный каталог релизов GitHub.");
        var candidates = new List<Candidate>();
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            var parsed = ParseTag(tag);
            if (parsed is null || parsed.Value.CompareTo(current) <= 0) continue;
            // Accept prerelease only when installed version is a release candidate.
            var pre = release.GetProperty("prerelease").GetBoolean();
            if (pre != (parsed.Value.Rc != int.MaxValue) || (current.Rc == int.MaxValue && pre)) continue;
            var assets = release.GetProperty("assets").EnumerateArray().ToArray();
            var version = tag["windows-v".Length..];
            var longName = $"KINQ-NOIR-Windows-{parsed.Value.Major}.{parsed.Value.Minor}.{parsed.Value.Patch}-PUBLIC.zip";
            var shortName = $"KINQ-NOIR-Windows-{parsed.Value.Major}.{parsed.Value.Minor}-PUBLIC.zip";
            Uri? sums = null;
            foreach (var asset in assets)
            {
                if (asset.GetProperty("name").GetString() != "SHA256SUMS.txt") continue;
                if (asset.GetProperty("size").GetInt64() is < 1 or > 65536) continue;
                if (Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var u)
                    && IsCanonicalDownload(u, tag, "SHA256SUMS.txt")) sums = u;
            }
            foreach (var asset in assets)
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name != longName && !(parsed.Value.Patch == 0 && name == shortName)) continue;
                if (!Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var url)
                    || !IsCanonicalDownload(url, tag, name)) continue;
                var size = asset.GetProperty("size").GetInt64();
                if (size is < 1 or > MaxArchive) continue;
                var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                if (digest is not null)
                {
                    if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !HashPattern.IsMatch(digest[7..])) continue;
                    digest = digest[7..].ToLowerInvariant();
                }
                if (digest is null && sums is null) continue;
                candidates.Add(new Candidate(tag, version, name, size, url, digest, sums));
            }
        }
        // Never downgrade or use a candidate with ambiguous assets for the same tag.
        return candidates.GroupBy(c => c.Tag, StringComparer.Ordinal).Where(g => g.Count() == 1)
            .Select(g => g.Single()).OrderByDescending(c => ParseTag(c.Tag)!.Value).FirstOrDefault();
    }

    // The owner-published static catalog contains only public stable releases. A malformed
    // catalog is an error, never a successful "up to date" result.
    internal static Candidate? SelectStableCatalog(string json, string currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() > 1)
            throw new InvalidDataException("Invalid KINQ NOIR stable release catalog.");
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            var version = ParseTag(tag);
            if (version is null || version.Value.Rc != int.MaxValue || !tags.Add(tag) ||
                release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
                release.GetProperty("published_at").ValueKind != JsonValueKind.String ||
                !release.GetProperty("published_at").TryGetDateTimeOffset(out _))
                throw new InvalidDataException("Invalid KINQ NOIR stable release metadata.");
            var longName = $"KINQ-NOIR-Windows-{version.Value.Major}.{version.Value.Minor}.{version.Value.Patch}-PUBLIC.zip";
            var shortName = $"KINQ-NOIR-Windows-{version.Value.Major}.{version.Value.Minor}-PUBLIC.zip";
            var assets = release.GetProperty("assets").EnumerateArray().ToArray();
            var archives = assets.Where(a => a.GetProperty("name").GetString() == longName ||
                (version.Value.Patch == 0 && a.GetProperty("name").GetString() == shortName)).ToArray();
            var checksums = assets.Where(a => a.GetProperty("name").GetString() == "SHA256SUMS.txt").ToArray();
            if (archives.Length != 1 || checksums.Length != 1 || assets.Length != 2)
                throw new InvalidDataException("Missing or ambiguous KINQ NOIR release assets.");
            foreach (var asset in assets)
            {
                var name = asset.GetProperty("name").GetString()!;
                var size = asset.GetProperty("size").GetInt64();
                var digest = asset.GetProperty("digest").GetString();
                var maximum = name == "SHA256SUMS.txt" ? 65536 : MaxArchive;
                if (size < 1 || size > maximum || asset.GetProperty("state").GetString() != "uploaded" ||
                    digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || !HashPattern.IsMatch(digest[7..]) ||
                    !Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var url) ||
                    !IsCanonicalDownload(url, tag, name))
                    throw new InvalidDataException("Invalid KINQ NOIR stable release asset metadata.");
            }
        }
        return SelectCandidate(json, currentVersion);
    }

    // Static owner-published metadata is independent of the public GitHub REST API quota.
    // Use this exact URL directly; do not follow redirects or expand the asset host allowlist.
    private static async Task<string> ReadStableCatalogAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(StableCatalogUrl));
        request.Headers.UserAgent.ParseAdd("KINQ-NOIR-Windows-Updater/" + CurrentVersion);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadBoundedTextAsync(response, 4 * 1024 * 1024, token).ConfigureAwait(false);
    }
    internal static string ParseChecksum(string sums, string file)
    {
        var matches = new List<string>();
        foreach (var line in sums.Split('\n'))
        {
            var match = Regex.Match(line.TrimEnd('\r').TrimStart('\uFEFF'), @"\A([a-fA-F0-9]{64})[ \t]+\*?([^\r\n]+)\z");
            if (match.Success && match.Groups[2].Value == file) matches.Add(match.Groups[1].Value.ToLowerInvariant());
        }
        if (matches.Count != 1) throw new InvalidDataException("В официальном SHA256SUMS.txt нет единственной контрольной суммы для этой сборки.");
        return matches[0];
    }

    private static bool AllowedUri(Uri uri)
    {
        return uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
            uri.Host.ToLowerInvariant() is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or
                "objects.githubusercontent.com" or "github-releases.githubusercontent.com";
    }

    private static async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        for (int i = 0; i < 6; i++)
        {
            if (!AllowedUri(uri)) throw new InvalidDataException("Получен небезопасный адрес загрузки обновления.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("KINQ-NOIR-Windows-Updater/" + CurrentVersion);
            if (uri.Host == "api.github.com")
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            }
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var next = response.Headers.Location;
                response.Dispose();
                if (next is null) throw new InvalidDataException("Ссылка обновления недействительна.");
                uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                continue;
            }
            try { response.EnsureSuccessStatusCode(); return response; }
            catch { response.Dispose(); throw; }
        }
        throw new InvalidDataException("Слишком много перенаправлений.");
    }

    private static async Task<string> ReadTextAsync(Uri uri, int maximum, CancellationToken token)
    {
        using var response = await GetAsync(uri, token).ConfigureAwait(false);
        return await ReadBoundedTextAsync(response, maximum, token).ConfigureAwait(false);
    }

    private static async Task<string> ReadBoundedTextAsync(HttpResponseMessage response, int maximum, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > maximum) throw new InvalidDataException("Ответ GitHub слишком большой.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            if (output.Length + n > maximum) throw new InvalidDataException("Ответ GitHub слишком большой.");
            output.Write(buffer, 0, n);
        }
        return new UTF8Encoding(false, true).GetString(output.ToArray());
    }

    internal static async Task<Candidate?> CheckAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        try
        {
            var json = await ReadStableCatalogAsync(timeout.Token).ConfigureAwait(false);
            return SelectStableCatalog(json, CurrentVersion);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            throw new InvalidDataException("Не удалось получить или проверить каталог обновлений KINQ NOIR. Повторите попытку позже.", ex);
        }
    }

    internal static async Task<Staged> DownloadAsync(Candidate candidate, string stageRoot, Action<long,long> progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));
        token = timeout.Token;
        string? sumFromAsset = candidate.Checksums is null ? null : ParseChecksum(await ReadTextAsync(candidate.Checksums, 65536, token), candidate.Name);
        var expected = candidate.Digest ?? sumFromAsset ?? throw new InvalidDataException("Контрольная сумма SHA-256 недоступна.");
        if (sumFromAsset is not null && !string.Equals(expected, sumFromAsset, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Контрольные суммы GitHub не совпадают.");
        Directory.CreateDirectory(stageRoot);
        var path = Path.Combine(stageRoot, $"noir-{Guid.NewGuid():N}.zip");
        try
        {
            using var response = await GetAsync(candidate.Download, token).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long length && length != candidate.Size)
                throw new InvalidDataException("Размер файла обновления не соответствует каталогу GitHub.");
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
            long total = 0;
            var bytes = new byte[128 * 1024];
            var clock = Stopwatch.StartNew();
            int n;
            while ((n = await input.ReadAsync(bytes, token).ConfigureAwait(false)) > 0)
            {
                total += n;
                if (total > candidate.Size || total > MaxArchive) throw new InvalidDataException("Размер файла обновления превышает допустимый.");
                hash.AppendData(bytes, 0, n);
                await output.WriteAsync(bytes.AsMemory(0, n), token).ConfigureAwait(false);
                if (clock.ElapsedMilliseconds >= 350) { progress(total, candidate.Size); clock.Restart(); }
            }
            if (total != candidate.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Файл обновления не прошёл контрольную проверку SHA-256.");
            await output.FlushAsync(token).ConfigureAwait(false);
            progress(total, candidate.Size);
            return new Staged(candidate, path, expected);
        }
        catch { TryDelete(path); throw; }
    }

    internal static string PrepareInstallation(Staged stage, string versionsRoot, CancellationToken token)
    {
        // Unique hidden staging directory and version directory prevent overwriting old installations.
        Directory.CreateDirectory(versionsRoot);
        var temp = Path.Combine(versionsRoot, $".staging-{Guid.NewGuid():N}");
        var target = Path.Combine(versionsRoot, $"KINQ-NOIR-Windows-{stage.Release.Version}-{Guid.NewGuid().ToString("N")[..8]}");
        // No follow of existing version folders or overwrite of a running program.
        Directory.CreateDirectory(temp);
        try
        {
            using var file = new FileStream(stage.Archive, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length != stage.Release.Size || !string.Equals(Convert.ToHexString(SHA256.HashData(file)), stage.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Файл обновления изменился после загрузки.");
            file.Position = 0;
            var bundle = ExtractSafe(file, temp, token);
            var exe = Path.Combine(bundle, "ZapretManager.exe");
            PortableExecutableValidator.ValidateWindowsExecutable(exe);
            var version = PortableExecutableValidator.ReadProductOrFileVersion(exe);
            if (version is null || !string.Equals(version.Split('+')[0], stage.Release.Version, StringComparison.Ordinal))
                throw new InvalidDataException($"Версия EXE ({version ?? "неизвестна"}) не соответствует релизу {stage.Release.Version}.");
            Directory.Move(bundle, target);
            return Path.Combine(target, "ZapretManager.exe");
        }
        finally { if (Directory.Exists(temp)) { try { Directory.Delete(temp, true); } catch { } } }
    }

    // Hold the installed EXE open without write/delete sharing while its digest is matched to
    // the already verified ZIP and the caller launches it. This narrows the privileged launch
    // race, and prevents replacing a verified file through a writable destination directory.
    internal static FileStream LockAndVerifyLaunchTarget(Staged stage, string exe)
    {
        using var source = new FileStream(stage.Archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length != stage.Release.Size || !string.Equals(Convert.ToHexString(SHA256.HashData(source)), stage.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Проверенный архив изменился перед запуском.");
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen:true);
        var candidates = archive.Entries.Where(e => e.FullName.Replace('\\','/').Split('/') is {Length:2} parts &&
            string.Equals(parts[1], "ZapretManager.exe", StringComparison.Ordinal)).ToArray();
        if (candidates.Length != 1) throw new InvalidDataException("В архиве отсутствует единственный основной EXE.");
        using var member = candidates[0].Open();
        var expected = SHA256.HashData(member);
        var stream = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(stream)))
                throw new InvalidDataException("Установленный EXE изменился перед запуском.");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal static string ExtractSafe(Stream input, string temp, CancellationToken token)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 1 or > 3000) throw new InvalidDataException("Некорректное количество файлов в ZIP.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
        long total = 0;
        string? top = null;
        foreach (var item in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            var raw = item.FullName.Replace('\\', '/');
            var directory = raw.EndsWith('/');
            var parts = raw.TrimEnd('/').Split('/');
            if (parts.Length < 1 || parts.Any(x => !ValidSegment(x)) || (!directory && parts.Length < 2)
                || (item.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0
                || ((item.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("Небезопасный путь или ссылка в ZIP обновления.");
            top ??= parts[0];
            if (!string.Equals(top, parts[0], StringComparison.Ordinal)) throw new InvalidDataException("В ZIP ожидается одна папка сборки.");
            var relative = string.Join(Path.DirectorySeparatorChar, parts);
            var destination = Path.GetFullPath(Path.Combine(temp, relative));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !seen.Add(destination))
                throw new InvalidDataException("Повторяющийся или небезопасный путь в ZIP.");
            if (directory) { Directory.CreateDirectory(destination); continue; }
            if (item.Length < 0 || item.Length > MaxExpanded - total) throw new InvalidDataException("ZIP обновления слишком большой после распаковки.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var source = item.Open();
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[65536];
            long count = 0;
            int n;
            while ((n = source.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                count += n;
                if (count > item.Length || total + count > MaxExpanded) throw new InvalidDataException("Превышен допустимый размер ZIP.");
                output.Write(buffer, 0, n);
            }
            if (count != item.Length) throw new InvalidDataException("ZIP обновления неполный.");
            total += count;
        }
        var bundle = Path.Combine(temp, top!);
        foreach (var required in new[] { "ZapretManager.exe", "service.bat", "bin/winws2.exe", "bin/WinDivert.dll", "bin/WinDivert64.sys", "LICENSE", "THIRD-PARTY-NOTICES.md" })
            if (!File.Exists(Path.Combine(bundle, required))) throw new InvalidDataException($"В ZIP отсутствует файл {required}.");
        return bundle;
    }

    private static bool ValidSegment(string s)
    {
        if (s.Length is < 1 or > 180 || s is "." or ".." || s.EndsWith('.') || s.EndsWith(' ') ||
            s.Any(c => c < 32 || "<>:\"|?*/\\".Contains(c))) return false;
        var stem = s.Split('.')[0];
        return !Regex.IsMatch(stem, @"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    internal static void TryDelete(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); } catch { }
    }
}
