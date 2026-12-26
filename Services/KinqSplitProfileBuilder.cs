using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ZapretManager.Models;

namespace ZapretManager.Services;

internal sealed record KinqSplitOutput(string ProfileId, byte[] Batch, byte[] AllowBytes, byte[] ExcludeBytes, int AllowCount, int ExcludeCount);
internal sealed record KinqSplitPack(IReadOnlyList<KinqSplitOutput> Profiles, IReadOnlyList<string> Skipped, int EquivalentVariants);

/// <summary>Strict, offline generator for the reviewed Flowseal 2.0.0 domain-only subset.
/// Never executes source BATs, and refuses byte-modified source and engine files.</summary>
internal static class KinqSplitProfileBuilder
{
    internal const string Prefix = "kinq-split-";
    internal const string DefaultAllow = "youtube.com\nyoutu.be\ngooglevideo.com\nytimg.com\ndiscord.com\ndiscord.gg\ndiscordapp.com\ndiscordapp.net";
    internal const string DefaultExclude = "gosuslugi.ru\nsberbank.ru\nsber.ru\nvtb.ru\ntbank.ru\nyandex.ru\nya.ru\nvk.com\nmail.ru\nnalog.gov.ru";
    private const string BaseHeader = "rem KINQ Split source: ";
    private const string TcpHeader = "rem KINQ Split transport: TCP";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool IsGenerated(string id) => id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    internal static void VerifyEngine(ZapretInstallation installation)
    {
        if (installation.Version != KinqSplitVerifiedRelease.Version || installation.Engine.Generation != 2)
            throw new InvalidOperationException("Smart Split поддерживает только проверенный официальный Flowseal 2.0.0 (winws2).");
        foreach (var (rel, digest) in KinqSplitVerifiedRelease.RuntimeFiles)
        {
            var path = Path.Combine(installation.RootPath, rel.Replace('/', Path.DirectorySeparatorChar));
            VerifyFile(path, digest, rel);
        }
        // Verify root and write destinations are real directories.
        foreach (var dir in new[] { installation.RootPath, installation.BinPath, installation.ListsPath, installation.Engine.LuaPath! })
            EnsureRegularDirectory(dir);
    }

    internal static byte[] ReadVerifiedSource(ConfigProfile profile)
    {
        if (!KinqSplitVerifiedRelease.Profiles.TryGetValue(profile.FileName, out var expected))
            throw new InvalidOperationException("Этот исходный профиль не входит в проверенный каталог Flowseal 2.0.0.");
        return VerifyFile(profile.FilePath, expected, profile.FileName);
    }

    private static byte[] VerifyFile(string path, string expected, string label)
    {
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException($"Smart Split: отсутствует обычный проверяемый файл {label}.");
        var bytes = File.ReadAllBytes(path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Smart Split: {label} отличается от официального файла Flowseal 2.0.0.");
        return bytes;
    }

    private static void EnsureRegularDirectory(string path)
    {
        if (!Directory.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Smart Split не записывает в перенаправленные или отсутствующие каталоги.");
    }

    internal static string[] NormalizeDomains(string text, string label)
    {
        if (text is null || text.Length > 128_000)
            throw new ArgumentException($"Список «{label}» отсутствует или слишком большой.");
        var domains = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith('#')) continue;
            try
            {
                if (raw.Length > 253 || raw.Any(char.IsWhiteSpace) || raw.EndsWith('.'))
                    throw new ArgumentException();
                var ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(raw).ToLowerInvariant();
                var labels = ascii.Split('.');
                if (labels.Length < 2 || labels.Any(p => !Regex.IsMatch(p, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z", RegexOptions.CultureInvariant)) ||
                    IPAddress.TryParse(ascii, out _) || !labels[^1].Any(char.IsLetter) ||
                    labels.Length == 2 && labels[^1].Length == 2 &&
                    new[] { "co", "com", "org", "net", "gov", "edu", "ac", "mil" }.Contains(labels[0], StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException();
                domains.Add(ascii);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException($"Список «{label}», строка {i + 1}: нужен обычный полный домен без URL, IP, масок или доменной зоны.");
            }
        }
        if (domains.Count > 4096) throw new ArgumentException($"Список «{label}» превышает 4096 доменов.");
        return domains.ToArray();
    }

    internal static KinqSplitOutput Build(ConfigProfile source, string allowText, string excludeText, bool tcpOnly = false)
    {
        var sourceBytes = ReadVerifiedSource(source);
        var allow = NormalizeDomains(allowText, "через Zapret");
        var exclude = NormalizeDomains(excludeText, "напрямую");
        if (allow.Length == 0)
            throw new ArgumentException("Нужен хотя бы один разрешённый домен. Пустой список небезопасен — для прямого доступа остановите Zapret.");
        if (allow.All(site => exclude.Any(ex => site == ex || site.EndsWith("." + ex, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Все разрешённые домены исключены. Исправьте два списка.");
        // Keep the exclude file nonempty even if no exclusions were supplied.
        var exFile = exclude.Length > 0 ? exclude : ["kinq-noir-unused.invalid"];
        var allowBytes = Utf8.GetBytes(string.Join("\r\n", allow) + "\r\n");
        var excludeBytes = Utf8.GetBytes(string.Join("\r\n", exFile) + "\r\n");
        var sourceText = Utf8.GetString(sourceBytes).TrimStart('\ufeff').Replace("\r\n", "\n");
        var (globals, sections) = ReadDomainSubset(sourceText);
        if (tcpOnly) sections = sections.Where(section => section[0] == "--name=\"Domain TLS\"").ToList();
        var digestInputs = source.FileName + "\n" + Convert.ToHexString(SHA256.HashData(sourceBytes)) +
            "\n" + Convert.ToHexString(SHA256.HashData(allowBytes)) + "\n" + Convert.ToHexString(SHA256.HashData(excludeBytes));
        if (tcpOnly) digestInputs += "\ntransport=tcp"; // preserve existing full-profile IDs
        var digest = Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(digestInputs))).ToLowerInvariant()[..20];
        var id = Prefix + digest;
        var options = new List<string>(globals);
        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0) options.Add("--new");
            var section = sections[i];
            options.Add(section[0]); // name, followed by replacement filters (no original hostlist/import survives)
            options.Add(section[1]);
            options.Add($"--hostlist=\"%LISTS%{id}-allow.txt\"");
            options.Add($"--hostlist-exclude=\"%LISTS%{id}-exclude.txt\"");
            options.AddRange(section.Skip(2));
        }
        var batch = "@echo off\r\nsetlocal DisableDelayedExpansion\r\n" + BaseHeader + source.FileName +
            "\r\n" + (tcpOnly ? TcpHeader + "\r\n" : "") + "rem KINQ NOIR Smart Split - immutable allowlist profile\r\n" +
            "cd /d \"%~dp0bin\"\r\nset \"BIN=%~dp0bin\\\"\r\nset \"LISTS=%~dp0lists\\\"\r\nset \"LUA=%~dp0lua\\\"\r\n" +
            "start \"zapret: %~n0\" /min \"%BIN%winws2.exe\" --wf-tcp-out=80,443" + (tcpOnly ? "" : " --wf-udp-out=443") + " ^\r\n" +
            string.Join(" ^\r\n", options) + "\r\n";
        return new KinqSplitOutput(id + ".bat", Utf8.GetBytes(batch), allowBytes, excludeBytes, allow.Length, exclude.Length);
    }


    // Only the two supported transport scopes of hash-verified stock profiles. No speculative
    // flags, broad IP rules, or scripts from unknown sources. Deduplicate identical command
    // lines after removing per-file IDs, regardless of the originating stock profile's name.
    internal static KinqSplitPack BuildPack(IEnumerable<ConfigProfile> sources, string allowText, string excludeText)
    {
        var allow = NormalizeDomains(allowText, "через Zapret");
        var exclude = NormalizeDomains(excludeText, "напрямую");
        if (allow.Length == 0 || allow.All(site => exclude.Any(ex => site == ex || site.EndsWith("." + ex, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Нет разрешённых доменов после исключений.");
        var candidates = new List<KinqSplitOutput>();
        var skipped = new List<string>();
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);
        int equivalent = 0;
        foreach (var source in sources.Where(p => KinqSplitVerifiedRelease.Profiles.ContainsKey(p.FileName))
                     .OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
        {
            KinqSplitOutput full, tcp;
            try
            {
                full = Build(source, allowText, excludeText);
                tcp = Build(source, allowText, excludeText, tcpOnly: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                skipped.Add(source.FileName);
                continue;
            }
            foreach (var output in new[] { full, tcp })
            {
                var text = Utf8.GetString(output.Batch);
                var command = text[text.IndexOf("start \"zapret:", StringComparison.Ordinal)..]
                    .Replace(Path.GetFileNameWithoutExtension(output.ProfileId), "PROFILE", StringComparison.Ordinal);
                if (fingerprints.Add(command)) candidates.Add(output);
                else equivalent++;
            }
        }
        if (candidates.Count == 0)
            throw new InvalidOperationException("Не найдено ни одной проверенной совместимой стратегии.");
        return new KinqSplitPack(candidates, skipped, equivalent);
    }

    // Used by both the live manager's additive upgrade and the independent packaging test.
    // Requires all official stock BATs and runtime hashes; never overwrites existing files.
    internal static KinqSplitPack InstallDefaultPack(ZapretInstallation installation)
    {
        VerifyEngine(installation);
        if (installation.Profiles.Count(p => KinqSplitVerifiedRelease.Profiles.ContainsKey(p.FileName)) != KinqSplitVerifiedRelease.Profiles.Count)
            throw new InvalidOperationException("Для штатного набора нужны все исходные стратегии Flowseal 2.0.0.");
        var pack = BuildPack(installation.Profiles, DefaultAllow, DefaultExclude);
        if (pack.Skipped.Count > 0) throw new InvalidOperationException("Исходные стратегии изменены; расширенный набор не добавлен.");
        InstallPack(installation, pack);
        return pack;
    }

    // Validate all existing files before writing any candidate, refusing to overwrite
    // prior or user-modified files. New files are published atomically, one BAT at a time.
    internal static void InstallPack(ZapretInstallation installation, KinqSplitPack pack)
    {
        int added = pack.Profiles.Count(output => !File.Exists(Path.Combine(installation.RootPath, output.ProfileId)));
        if (installation.Profiles.Count + added > 200)
            throw new InvalidOperationException("Не более 200 профилей в одном каталоге. Удалите старые дубликаты вручную в отдельной копии.");
        foreach (var output in pack.Profiles)
        {
            var stem = Path.GetFileNameWithoutExtension(output.ProfileId);
            CheckImmutable(Path.Combine(installation.ListsPath, stem + "-allow.txt"), output.AllowBytes);
            CheckImmutable(Path.Combine(installation.ListsPath, stem + "-exclude.txt"), output.ExcludeBytes);
            CheckImmutable(Path.Combine(installation.RootPath, output.ProfileId), output.Batch);
        }
        foreach (var output in pack.Profiles) InstallGenerated(installation, output);
    }

    // Presentation only; runtime still validates the full generated BAT and all list files.
    internal static string Describe(ConfigProfile profile)
    {
        if (!IsGenerated(profile.FileName)) return profile.Name;
        try
        {
            var info = new FileInfo(profile.FilePath);
            if (!info.Exists || info.Length > 128_000 || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return profile.Name;
            var header = File.ReadLines(profile.FilePath).Take(6).ToArray();
            var source = header.SingleOrDefault(x => x.StartsWith(BaseHeader, StringComparison.Ordinal))?[BaseHeader.Length..];
            if (source is null || !KinqSplitVerifiedRelease.Profiles.ContainsKey(source)) return profile.Name;
            var scope = header.Contains(TcpHeader, StringComparer.Ordinal) ? "TCP" : "TCP+QUIC";
            var id = Path.GetFileNameWithoutExtension(profile.FileName);
            return $"Smart Split {Path.GetFileNameWithoutExtension(source)} · {scope} · {id[Prefix.Length..Math.Min(id.Length, Prefix.Length + 6)]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return profile.Name;
        }
    }
    // Hash-verified source is additionally reduced by an explicit allowlist of options.
    // Unknown options, absent per-section filters/payloads, and unexpected formats abort.
    private static (List<string> Globals, List<List<string>> Sections) ReadDomainSubset(string source)
    {
        var startMatch = Regex.Match(source, @"(?im)^start\s+""zapret: %~n0"" /min ""%BIN%winws2\.exe""[^\n]*\n");
        if (!startMatch.Success) throw new InvalidOperationException("Smart Split: неизвестный формат команды запуска.");
        var body = source[(startMatch.Index + startMatch.Length)..];
        var chunks = Regex.Split(body, @"(?im)^\s*--new\s*\^?\s*$");
        if (chunks.Length < 2) throw new InvalidOperationException("Smart Split: профили не разделены.");
        var globals = new List<string>();
        var initial = CleanLines(chunks[0]);
        foreach (var line in initial)
        {
            if (line.StartsWith("--template=", StringComparison.Ordinal)) break;
            if (line is "--ipcache-hostname=1" or "--ipcache-lifetime=86400")
                continue; // no IP-derived hostname matching in Smart Split
            if (Regex.IsMatch(line, @"\A--blob=zero4:0x[0-9A-Fa-f]+\z") ||
                Regex.IsMatch(line, @"\A--lua-init=@""%LUA%(blobs|zapret-lib|zapret-antidpi|quic-upgrade)\.lua""\z") ||
                line == "--lua-init=\"zero256=string.rep(string.char(0),256)\"")
                globals.Add(line);
            else throw new InvalidOperationException("Smart Split: неподдерживаемый глобальный параметр исходного профиля.");
        }
        if (!globals.Any(line => line.Contains("zapret-antidpi.lua", StringComparison.Ordinal)))
            throw new InvalidOperationException("Smart Split: не найдена библиотека стратегии.");

        var sections = new List<List<string>>();
        foreach (var chunk in chunks)
        {
            var lines = CleanLines(chunk);
            var expectedName = lines.SingleOrDefault(line => line is "--name=\"Domain TLS\"" or "--name=\"Domain Quic\"");
            if (expectedName is null) continue;
            bool tls = expectedName.Contains("TLS");
            var section = new List<string> { expectedName, tls ? "--filter-tcp=80,443" : "--filter-udp=443" };
            var filterCount = 0;
            var hostCount = 0;
            bool quicL7 = false;
            var desyncCount = 0;
            foreach (var line in lines)
            {
                if (line == expectedName || line == "%YoutubeWSProfile%") continue;
                if (tls && Regex.IsMatch(line, @"\A--filter-tcp=80,443(?:,2053,2083,2087,2096,8443)?\z") ||
                    !tls && line == "--filter-udp=443") { filterCount++; continue; }
                if (Regex.IsMatch(line, @"\A--hostlist=""%LISTS%list-(general(?:-user)?|google)\.txt""(?:\s+--hostlist=""%LISTS%list-(general(?:-user)?|google)\.txt"")*\z"))
                { hostCount++; continue; }
                if (line is "--import=h" or "--import=i") continue;
                if (line == "--filter-l7=quic" && !tls)
                { quicL7 = true; section.Add(line); continue; }
                if (tls && (line is "--payload=http_req" or "--payload=tls_client_hello" or "--payload=tls_client_hello,http_req") ||
                    !tls && line == "--payload=quic_initial")
                { section.Add(line); continue; }
                // Official exact hashes already bind option text. For output still refuse shell metacharacters.
                if (line.StartsWith("--lua-desync=", StringComparison.Ordinal) &&
                    !line.Any(c => c is '%' or '&' or '|' or '<' or '>' or '^' or '!' or '\r' or '\n'))
                { section.Add(line); desyncCount++; continue; }
                throw new InvalidOperationException("Smart Split: в доменном правиле обнаружен неподдерживаемый параметр.");
            }
            if (!(filterCount == 1 || !tls && filterCount == 0 && quicL7) || hostCount == 0 || desyncCount == 0 || !section.Any(x => x.StartsWith("--payload=", StringComparison.Ordinal)))
                throw new InvalidOperationException("Smart Split: исходное доменное правило неполное.");
            sections.Add(section);
        }
        if (sections.Count != 2 || sections.Select(s => s[0]).Distinct().Count() != 2)
            throw new InvalidOperationException("Smart Split: ожидаются два проверяемых правила HTTP/TLS и QUIC.");
        return (globals, sections);
    }

    private static string[] CleanLines(string chunk) => chunk.Split('\n')
        .Select(line => line.Trim().TrimEnd('^').Trim())
        .Where(line => line.Length > 0).ToArray();

    internal static void InstallGenerated(ZapretInstallation installation, KinqSplitOutput output)
    {
        var stem = Path.GetFileNameWithoutExtension(output.ProfileId);
        // Create the two list files first; only publish runnable BAT after both are complete.
        WriteImmutable(Path.Combine(installation.ListsPath, stem + "-allow.txt"), output.AllowBytes);
        WriteImmutable(Path.Combine(installation.ListsPath, stem + "-exclude.txt"), output.ExcludeBytes);
        WriteImmutable(Path.Combine(installation.RootPath, output.ProfileId), output.Batch);
    }

    private static void CheckImmutable(string path, byte[] bytes)
    {
        if (Directory.Exists(path)) throw new InvalidOperationException("Smart Split: на месте файла находится каталог.");
        if (File.Exists(path))
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) || !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                throw new InvalidOperationException("Smart Split: существующий сгенерированный файл изменён. Не перезаписываем его.");
            return;
        }
    }

    private static void WriteImmutable(string path, byte[] bytes)
    {
        CheckImmutable(path, bytes);
        if (File.Exists(path)) return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static void ValidateGeneratedForUse(ZapretInstallation installation, ConfigProfile profile)
    {
        if (!IsGenerated(profile.FileName)) return;
        VerifyEngine(installation);
        if (!Regex.IsMatch(profile.FileName, @"\Akinq-split-[0-9a-f]{20}\.bat\z", RegexOptions.IgnoreCase) ||
            File.GetAttributes(profile.FilePath).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Smart Split: недействительный сгенерированный профиль.");
        var batchBytes = File.ReadAllBytes(profile.FilePath);
        var sourceLine = Utf8.GetString(batchBytes).Replace("\r\n", "\n").Split('\n')
            .SingleOrDefault(x => x.StartsWith(BaseHeader, StringComparison.Ordinal));
        var sourceName = sourceLine?[BaseHeader.Length..];
        var source = installation.Profiles.SingleOrDefault(x => string.Equals(x.FileName, sourceName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Smart Split: исходный проверенный профиль отсутствует.");
        var stem = Path.GetFileNameWithoutExtension(profile.FileName);
        var allowPath = Path.Combine(installation.ListsPath, stem + "-allow.txt");
        var excludePath = Path.Combine(installation.ListsPath, stem + "-exclude.txt");
        if (!File.Exists(allowPath) || !File.Exists(excludePath) ||
            File.GetAttributes(allowPath).HasFlag(FileAttributes.ReparsePoint) || File.GetAttributes(excludePath).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Smart Split: списки отсутствуют или перенаправлены.");
        var allow = File.ReadAllBytes(allowPath);
        var exclude = File.ReadAllBytes(excludePath);
        var tcpOnly = Utf8.GetString(batchBytes).Contains(TcpHeader + "\r\n", StringComparison.Ordinal);
        var built = Build(source, Utf8.GetString(allow), Utf8.GetString(exclude), tcpOnly);
        if (!string.Equals(built.ProfileId, profile.FileName, StringComparison.OrdinalIgnoreCase) ||
            !built.Batch.AsSpan().SequenceEqual(batchBytes) || !built.AllowBytes.AsSpan().SequenceEqual(allow) ||
            !built.ExcludeBytes.AsSpan().SequenceEqual(exclude))
            throw new InvalidOperationException("Smart Split: профиль или списки изменены. Создайте новый профиль.");
    }
}
