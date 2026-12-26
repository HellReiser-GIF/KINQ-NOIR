using System.Text.Json.Serialization;
using ZapretManager.Models;
using ZapretManager.Services;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private sealed record KinqSplitRequest([property: JsonRequired] string Profile,
        [property: JsonRequired] string Allow, [property: JsonRequired] string Exclude, bool AllCompatible = false);

    // The verified manager update intentionally retains the attached stock engine directory.
    // Only the live manager may add new inert profiles; the existing isolated guard remains
    // unchanged. Existing BAT/list files, current network profile, service and DNS are untouched.
    private void EnsureDefaultKinqCompatibilityPack()
    {
        var installation = _installation;
        if (isolated || installation is null || installation.Version != KinqSplitVerifiedRelease.Version ||
            HasCriticalStartupError || HasBlockedFlowsealRecovery) return;
        try
        {
            EnsureLiveOperation();
            EnsureNoBlockedFlowsealRecovery();
            var before = installation.Profiles.Count;
            KinqSplitProfileBuilder.InstallDefaultPack(installation);
            _installation = _discovery.TryLoad(installation.RootPath) ?? installation;
            var added = _installation.Profiles.Count - before;
            if (added > 0)
                Log($"Smart Split: добавлено {added} вариантов для YouTube и Discord. Текущий профиль, служба и пользовательские списки не изменены.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log("Расширенный набор не добавлен: " + ex.Message, "warn");
            PushNotice("Не удалось добавить проверенные варианты YouTube/Discord. Существующее подключение сохранено.", "warn");
        }
    }

    private object ReadKinqSplit()
    {
        var installation = _installation;
        string? reason = null;
        if (installation is null) reason = "Сначала подключите папку Zapret на странице «Компоненты».";
        else
        {
            try { KinqSplitProfileBuilder.VerifyEngine(installation); }
            catch (Exception ex) { reason = ex.Message; }
        }
        var compatible = new List<object>();
        if (reason is null && installation is not null)
        {
            foreach (var profile in installation.Profiles)
            {
                try
                {
                    KinqSplitProfileBuilder.ReadVerifiedSource(profile);
                    compatible.Add(new { id = profile.FileName, name = profile.Name });
                }
                catch (Exception) { /* Unverified profiles can't be narrowed safely. */ }
            }
            if (compatible.Count == 0) reason = "Не найдено неизменённых профилей официального Flowseal 2.0.0.";
        }
        string? savedProfileId = null, savedSource = null, savedAllow = null, savedExclude = null;
        if (reason is null && installation is not null)
        {
            // Recover the most recent valid saved draft. A tampered version isn't offered as a verified draft.
            foreach (var profile in installation.Profiles.Where(p => KinqSplitProfileBuilder.IsGenerated(p.FileName))
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p.FilePath)).Take(10))
            {
                try
                {
                    KinqSplitProfileBuilder.ValidateGeneratedForUse(installation, profile);
                    var stem = Path.GetFileNameWithoutExtension(profile.FileName);
                    savedAllow = File.ReadAllText(Path.Combine(installation.ListsPath, stem + "-allow.txt")).Trim();
                    savedExclude = File.ReadAllText(Path.Combine(installation.ListsPath, stem + "-exclude.txt")).Trim();
                    if (savedExclude == "kinq-noir-unused.invalid") savedExclude = "";
                    const string marker = "rem KINQ Split source: ";
                    savedSource = File.ReadLines(profile.FilePath).Single(line => line.StartsWith(marker, StringComparison.Ordinal))[marker.Length..];
                    savedProfileId = profile.FileName;
                    break;
                }
                catch (Exception) { }
            }
        }
        return new
        {
            available = reason is null,
            reason,
            profiles = compatible,
            defaultAllow = KinqSplitProfileBuilder.DefaultAllow,
            defaultExclude = KinqSplitProfileBuilder.DefaultExclude,
            savedProfileId, savedSource, savedAllow, savedExclude
        };
    }

    private object CreateKinqSplit(KinqSplitRequest request, CancellationToken token)
    {
        EnsureLiveOperation();
        EnsureNoBlockedFlowsealRecovery();
        token.ThrowIfCancellationRequested();
        var installation = RequireInstallation();
        KinqSplitProfileBuilder.VerifyEngine(installation);
        if (request.AllCompatible)
        {
            var pack = KinqSplitProfileBuilder.BuildPack(installation.Profiles, request.Allow, request.Exclude);
            token.ThrowIfCancellationRequested();
            KinqSplitProfileBuilder.InstallPack(installation, pack);
            _installation = _discovery.TryLoad(installation.RootPath)
                ?? throw new InvalidOperationException("Набор записан, но каталог установки не удалось перечитать.");
            var installedIds = _installation.Profiles.Select(p => p.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (pack.Profiles.Any(p => !installedIds.Contains(p.ProfileId)))
                throw new InvalidOperationException("Не удалось обнаружить часть созданных профилей.");
            Log($"Smart Split: набор из {pack.Profiles.Count} совместимых вариантов; эквивалентных пропущено {pack.EquivalentVariants}, несовместимых исходников {pack.Skipped.Count}. Активное подключение не изменено.");
            return new
            {
                profileId = pack.Profiles[0].ProfileId,
                allowCount = pack.Profiles[0].AllowCount,
                excludeCount = pack.Profiles[0].ExcludeCount,
                profileIds = pack.Profiles.Select(p => p.ProfileId).ToArray(),
                equivalentVariants = pack.EquivalentVariants,
                skipped = pack.Skipped
            };
        }
        var source = RequireProfile(request.Profile);
        var result = KinqSplitProfileBuilder.Build(source, request.Allow, request.Exclude);
        token.ThrowIfCancellationRequested();
        // No changes to the current profile, service, lists, DNS or routing.
        KinqSplitProfileBuilder.InstallGenerated(installation, result);
        _installation = _discovery.TryLoad(installation.RootPath)
            ?? throw new InvalidOperationException("Профиль записан, но каталог установки не удалось перечитать.");
        if (!_installation.Profiles.Any(profile => profile.FileName.Equals(result.ProfileId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Не удалось обнаружить созданный профиль.");
        Log($"Smart Split: создан {result.ProfileId}; разрешено {result.AllowCount}, исключено {result.ExcludeCount}. Активное подключение не изменено.");
        return new { profileId = result.ProfileId, allowCount = result.AllowCount, excludeCount = result.ExcludeCount };
    }

    private static void ValidateKinqSplitForUse(ZapretInstallation installation, ConfigProfile profile)
        => KinqSplitProfileBuilder.ValidateGeneratedForUse(installation, profile);
}
