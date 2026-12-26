import { useEffect, useState } from 'react';
import { ArrowRight, CheckCircle2, Globe2, ListFilter, Shield, ShieldCheck, Split } from 'lucide-react';
import { useWorkspace } from '../workspace';
import { Button, Callout, PageHeader, Status } from '../ui/primitives';
import './kinq-split.css';

interface SplitInfo {
  available: boolean;
  reason?: string | null;
  profiles: { id: string; name: string }[];
  defaultAllow: string;
  defaultExclude: string;
  savedProfileId?: string | null;
  savedSource?: string | null;
  savedAllow?: string | null;
  savedExclude?: string | null;
}
interface SplitResult { profileId: string; allowCount: number; excludeCount: number; profileIds?: string[]; equivalentVariants?: number; skipped?: string[]; }
const exampleAllow = 'youtube.com\nyoutu.be\ngooglevideo.com\nytimg.com\ndiscord.com\ndiscord.gg\ndiscordapp.com\ndiscordapp.net';
const exampleExclude = 'gosuslugi.ru\nsberbank.ru\nsber.ru\nvtb.ru\ntbank.ru\nyandex.ru\nya.ru\nvk.com\nmail.ru\nnalog.gov.ru';
const lineCount = (value: string) => value.split(/\r?\n/).filter(line => line.trim() && !line.trim().startsWith('#')).length;

export function KinqSplit() {
  const ctx = useWorkspace();
  const [info, setInfo] = useState<SplitInfo | null>(null);
  const [profile, setProfile] = useState('');
  const [allow, setAllow] = useState(exampleAllow);
  const [exclude, setExclude] = useState(exampleExclude);
  const [result, setResult] = useState<SplitResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const demo = ctx.preview;
  const invoke = ctx.invoke;
  const installation = ctx.state.components.zapret.installation;
  const installationIdentity = installation?.identity;
  useEffect(() => {
    let active = true;
    setError(''); setInfo(null);
    const apply = (value: SplitInfo) => {
      if (!active) return;
      setInfo(value);
      setProfile(old => value.profiles.some(p => p.id === old) ? old :
        value.profiles.find(p => p.id === value.savedSource)?.id ??
        value.profiles.find(p => /ALT3/i.test(p.name))?.id ?? value.profiles[0]?.id ?? '');
      setAllow(value.savedAllow ?? value.defaultAllow);
      setExclude(value.savedExclude ?? value.defaultExclude);
    };
    if (demo) {
      apply({
        available: true, reason: null,
        profiles: [{id: 'general (ALT3).bat',name:'general (ALT3)'},{id:'general.bat',name:'general'}],
        defaultAllow: exampleAllow, defaultExclude: exampleExclude
      });
    } else if (invoke) {
      void invoke<SplitInfo>({ operation: 'readKinqSplit', payload: {} })
        .then(apply).catch(e => { if (active) setError(e instanceof Error ? e.message : String(e)); });
    } else { setError('Подключение к движку недоступно.'); }
    return () => { active = false; };
  }, [demo, invoke, installationIdentity]);

  async function create(allCompatible = false) {
    setError(''); setResult(null);
    if ((!profile && !allCompatible) || !lineCount(allow)) { setError('Выберите исходную стратегию и хотя бы один домен.'); return; }
    if (demo) { setError('Демонстрация: профиль не записывается и сеть не изменяется.'); return; }
    if (!invoke) { setError('Движок недоступен.'); return; }
    setBusy(true);
    try {
      const created = await invoke<SplitResult>({ operation: 'createKinqSplit', payload: { profile, allow, exclude, allCompatible } });
      setResult(created);
      ctx.notify(created.profileIds ? 'Smart Split: набор создан. Сеть не изменена.' : 'Smart Split: профиль создан. Сеть не изменена.', 'ok');
    } catch (e) { setError(e instanceof Error ? e.message : String(e)); }
    finally { setBusy(false); }
  }

  return <div className="page settings-page kinq-split-page">
    <PageHeader title="Smart Split" description="По умолчанию напрямую · Запрет применяется только к выбранным доменам.">
      <Status tone={info?.available ? 'ok' : 'muted'}>{info?.available ? 'Конструктор готов' : 'Требуется установка'}</Status>
    </PageHeader>
    <div className="kinq-split-hero">
      <div className="kinq-split-mark"><Split size={29}/></div>
      <div><h2>Одна сеть. Два пути.</h2><p>Создайте отдельный профиль. Широкий обход по IP и игровым портам не используется. HTTP/TLS и QUIC обрабатываются только для распознанных доменов из вашего списка.</p></div>
      <span className="kinq-split-badge"><ShieldCheck size={16}/> DEFAULT DIRECT</span>
    </div>
    {!info && !error && <p className="muted">Проверяем совместимость установленного ядра…</p>}
    {info?.reason && <Callout>{info.reason} Используйте неизменённый официальный релиз из каталога, иначе профиль не создаётся.</Callout>}
    {error && <Callout tone="error">{error}</Callout>}
    {info?.available && <>
      {info.savedProfileId && <p className="kinq-split-note">Последняя сохранённая версия: {info.savedProfileId}. Редактирование создаёт отдельную версию, не меняет текущую сеть.</p>}
      <div className="kinq-split-choice">
        <label htmlFor="split-source">Исходная проверенная стратегия<span> Flowseal 2.0.0 · winws2</span></label>
        <select id="split-source" className="kinq-split-select" value={profile} onChange={event => { setProfile(event.target.value); setResult(null); }}>
          {info.profiles.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
        </select>
      </div>
      <div className="kinq-split-columns">
        <section className="kinq-split-card">
          <div className="kinq-split-card-title"><Globe2 size={20}/><div><h2>Через Zapret</h2><p>Только указанные домены и поддомены.</p></div><b>{lineCount(allow)}</b></div>
          <textarea aria-label="Домены через Zapret" spellCheck={false} rows={10} value={allow}
            onChange={event => {setAllow(event.target.value);setResult(null);}} placeholder="example.com" />
          <small>Один домен на строку. Это примеры, не автоматически определённый список блокировок.</small>
        </section>
        <section className="kinq-split-card">
          <div className="kinq-split-card-title"><Shield size={20}/><div><h2>Строго напрямую</h2><p>Исключения имеют приоритет.</p></div><b>{lineCount(exclude)}</b></div>
          <textarea aria-label="Домены напрямую" spellCheck={false} rows={10} value={exclude}
            onChange={event => {setExclude(event.target.value);setResult(null);}} placeholder="bank.example" />
          <small>Российские сервисы и банки можно редактировать. Все неуказанные домены и так идут без обхода.</small>
        </section>
      </div>
      <Callout tone="muted"><ListFilter size={16}/> Имя сайта должен распознать движок. ECH, соединение по IP и другие протоколы могут не совпасть с доменным списком. Это не VPN и не смена IP-адреса.</Callout>
      <Callout tone="muted">Набор совместимости создаёт различные TCP+QUIC и TCP-варианты из проверенных исходных профилей для ваших доменов. Повторы не добавляются. Никакая стратегия не гарантирует работу у всех провайдеров; проверяйте их на своём подключении.</Callout>
      <div className="kinq-split-actions">
        <Button onClick={() => {setAllow(info.defaultAllow);setExclude(info.defaultExclude);setResult(null);}}>Вернуть примеры</Button>
        <Button data-testid="split-create-pack" icon={ListFilter} disabled={busy || Boolean(ctx.state.operation) || !info.profiles.length || !lineCount(allow)} onClick={() => void create(true)}>Создать набор совместимости</Button>
        <Button kind="primary" icon={Split} busy={busy} disabled={busy || Boolean(ctx.state.operation) || !profile || !lineCount(allow)} onClick={() => void create(false)}>Создать отдельный профиль</Button>
      </div>
      {result && <div className="kinq-split-result">
        <CheckCircle2 size={22}/><div><strong>{result.profileIds ? "Готово: " + result.profileIds.length + " вариантов" : "Готово: " + result.profileId}</strong><p>Доменов для обработки: {result.allowCount} · исключений: {result.excludeCount}. Текущий профиль не менялся.</p><p>Остановите текущий профиль и отдельно запустите созданный на странице «Стратегии», когда это удобно. Изменение списков создаст новый профиль.</p></div>
        {result.profileIds && <p>Одинаковых команд пропущено: {result.equivalentVariants ?? 0}. Несовместимых исходников: {result.skipped?.length ?? 0}. Новый набор доступен в обычном тестировании стратегий.</p>}
        <Button icon={ArrowRight} onClick={() => ctx.navigate('profiles')}>Стратегии</Button>
      </div>}
      <p className="kinq-split-note">При создании проверяется SHA-256 исходных BAT, ядра и Lua. Из исходных правил берутся только доменные группы HTTP/TLS и QUIC; общие IPSet, GameFilter, голосовые IP-правила и сторонние списки не входят в новый профиль. Обновили ядро — создайте новый профиль из поддерживаемого релиза.</p>
    </>}
  </div>;
}
