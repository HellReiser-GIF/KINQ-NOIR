using System.Text.Json.Serialization;
using ZapretManager.Services;
using ZapretManager.Models;

namespace ZapretManager.Desktop;

internal sealed partial class DesktopSession
{
    private KinqStrategyCatalog.Verified? _stagedStrategyCatalog;
    private CancellationTokenSource? _strategyCatalogCancel;
    private string StrategyCatalogPath => Path.Combine(settingsService.SettingsDirectory,"strategy-catalog-state.json");
    private sealed record CatalogConfirm([property:JsonRequired] bool Confirmed);
    private object StrategyCatalogStatus()
    {
        var state=KinqStrategyCatalog.Available ? KinqStrategyCatalog.Load(StrategyCatalogPath,KinqStrategyCatalog.TrustedSpkiBase64) : null;
        return new { configured=KinqStrategyCatalog.Available, sequence=state?.Floor??0, enabled=state?.Enabled??false };
    }
    private async Task<object> CheckStrategyCatalog(CancellationToken token)
    {
        _stagedStrategyCatalog=null;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token);
        _strategyCatalogCancel=cancel;
        try
        {
            var state=KinqStrategyCatalog.Load(StrategyCatalogPath,KinqStrategyCatalog.TrustedSpkiBase64);
            var data=await KinqStrategyCatalog.FetchAsync(cancel.Token);
            var candidate=KinqStrategyCatalog.Verify(data,KinqStrategyCatalog.TrustedSpkiBase64,(state?.Floor??0)-1,KinqWindowsUpdate.CurrentVersion);
            if(state is not null && candidate.Sequence==state.Floor)
            {
                if(!candidate.Envelope.SequenceEqual(Convert.FromBase64String(state.Envelope)))throw new InvalidDataException("Содержимое уже принятой версии каталога отличается.");
                if(state.Enabled)return new { current=true,sequence=candidate.Sequence,count=0 };
                // A user who explicitly restored the bundled catalog may re-enable the exact verified edition.
            }
            var pack=BuildStrategyCatalogPack(candidate);
            cancel.Token.ThrowIfCancellationRequested();
            _stagedStrategyCatalog=candidate;
            return new { current=false,sequence=candidate.Sequence, count=pack.Profiles.Count };
        }
        finally { _strategyCatalogCancel=null; }
    }
    internal void CancelStrategyCatalogCheck()
    {
        _strategyCatalogCancel?.Cancel(); _stagedStrategyCatalog=null;
    }
    private KinqSplitPack BuildStrategyCatalogPack(KinqStrategyCatalog.Verified catalog)
    {
        var install=RequireInstallation(); KinqSplitProfileBuilder.VerifyEngine(install);
        var output=catalog.Recipes.Select(r=>KinqSplitProfileBuilder.Build(RequireProfile(r.Source),
            KinqStrategyCatalog.Scope(r),KinqSplitProfileBuilder.DefaultExclude,r.TcpOnly)).ToArray();
        if(output.Select(p=>p.ProfileId).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=output.Length)
            throw new InvalidDataException("Каталог содержит повторяющиеся локальные профили.");
        return new KinqSplitPack(output,Array.Empty<string>(),0);
    }
    private object ApplyStrategyCatalog(CatalogConfirm request,CancellationToken token)
    {
        EnsureLiveOperation(); EnsureNoBlockedFlowsealRecovery();
        if(!request.Confirmed)throw new OperationCanceledException();
        var candidate=_stagedStrategyCatalog??throw new InvalidOperationException("Сначала проверьте каталог.");
        var state=KinqStrategyCatalog.Load(StrategyCatalogPath,KinqStrategyCatalog.TrustedSpkiBase64);
        candidate=KinqStrategyCatalog.Verify(candidate.Envelope,KinqStrategyCatalog.TrustedSpkiBase64,(state?.Floor??0)-1,KinqWindowsUpdate.CurrentVersion);
        if(state is not null&&candidate.Sequence==state.Floor&&
           (state.Enabled||!candidate.Envelope.SequenceEqual(Convert.FromBase64String(state.Envelope))))
            throw new InvalidDataException("Каталог уже применён или изменился.");
        var pack=BuildStrategyCatalogPack(candidate);
        token.ThrowIfCancellationRequested();
        var install=RequireInstallation();
        var newIds=pack.Profiles.Where(p=>!File.Exists(Path.Combine(install.RootPath,p.ProfileId))).Select(p=>p.ProfileId);
        var managed=(state?.Managed??Array.Empty<string>()).Concat(newIds).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(managed.Length>200)throw new InvalidOperationException("Слишком много сохранённых дополнительных профилей.");
        KinqSplitProfileBuilder.InstallPack(install,pack);
        KinqStrategyCatalog.Save(StrategyCatalogPath,new(candidate.Sequence,true,Convert.ToBase64String(candidate.Envelope),managed));
        _installation=_discovery.TryLoad(RequireInstallation().RootPath)??throw new InvalidOperationException("Новые профили записаны; перечитайте папку движка.");
        _stagedStrategyCatalog=null;
        Log($"Подписанный каталог #{candidate.Sequence}: {pack.Profiles.Count} проверенных вариантов; активное подключение не изменено.");
        return StrategyCatalogStatus();
    }
    // Never delete profile files, including a running/selected profile. Withdraw priority only.
    private object RestoreBundledStrategyCatalog(CatalogConfirm request)
    {
        EnsureLiveOperation();
        if(!request.Confirmed)throw new OperationCanceledException();
        var state=KinqStrategyCatalog.Load(StrategyCatalogPath,KinqStrategyCatalog.TrustedSpkiBase64);
        if(state is not null)KinqStrategyCatalog.Save(StrategyCatalogPath,state with { Enabled=false });
        _stagedStrategyCatalog=null;
        return StrategyCatalogStatus();
    }
    private ConfigProfile[] PrioritizeStrategyCatalog(ConfigProfile[] profiles)
    {
        if(!KinqStrategyCatalog.Available)return profiles;
        try
        {
            var state=KinqStrategyCatalog.Load(StrategyCatalogPath,KinqStrategyCatalog.TrustedSpkiBase64);
            if(state is null)return profiles;
            var managed=state.Managed.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(!state.Enabled)return profiles.Where(p=>!managed.Contains(p.FileName)).ToArray();
            try
            {
                var catalog=KinqStrategyCatalog.Verify(Convert.FromBase64String(state.Envelope),KinqStrategyCatalog.TrustedSpkiBase64,state.Floor-1,KinqWindowsUpdate.CurrentVersion);
                var ids=BuildStrategyCatalogPack(catalog).Profiles.Select(x=>x.ProfileId).ToArray();
                var active=ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
                return profiles.Where(p=>!managed.Contains(p.FileName)||active.Contains(p.FileName))
                    .OrderBy(p=>Array.FindIndex(ids,id=>id.Equals(p.FileName,StringComparison.OrdinalIgnoreCase)) is var i && i>=0?i:int.MaxValue).ToArray();
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or FormatException)
            { Log("Каталог несовместим с текущим движком; используется штатный набор.","warn");return profiles.Where(p=>!managed.Contains(p.FileName)).ToArray(); }
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or FormatException)
        { Log("Каталог недоступен; штатные стратегии сохранены.","warn");return profiles; }
    }
}
