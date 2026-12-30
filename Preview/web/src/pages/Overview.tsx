import {
  ArrowDownToLine, ArrowRight, Clock3, FileText, Play, Send, ServerCog, ShieldCheck, ShieldOff, Layers3, RadioTower, Cpu,
  ShieldX, Square, WandSparkles,
} from 'lucide-react';
import type { BackendRequest } from '../contract';
import { componentNames, defaultTargets } from '../demo';
import { activeProbe } from '../probe';
import { availableUpdates } from '../releases';
import type { Tone } from '../model';
import { Button, Callout, PageHeader, Progress, Status } from '../ui/primitives';
import { confirm, installService, openReport, useWorkspace } from '../workspace';
import { isCardVisible } from '../interface-layout';
import { useInterfaceLayout } from '../ui/InterfaceLayoutSettings';

export function Overview() {
  const ctx = useWorkspace();
  const { layout } = useInterfaceLayout();
  const show = (card: Parameters<typeof isCardVisible>[1]) => isCardVisible(layout, card);
  const { state, dispatch, navigate } = ctx;
  const { components, service, telegramRunning, operation } = state;
  const run = activeProbe(state);
  const installation = components.zapret.installation;
  const installed = installation?.version;
  const running = state.zapret === 'running' || state.zapret === 'service';
  const error = state.zapret === 'error';
  const current = installation?.profiles.find(profile => profile.id === state.activeProfile);
  const updates = availableUpdates(state);
  const tone: Tone = error ? 'error' : running ? 'ok' : 'muted';
  const ShieldIcon = error ? ShieldX : running ? ShieldCheck : ShieldOff;
  const headline = !installed ? 'Zapret не установлен' : error ? 'Zapret не запустился' : running ? 'Zapret работает' : 'Zapret остановлен';
  const details = !installed ? 'Установите компонент или запустите автоматический подбор.'
    : error ? 'Проверьте результаты диагностики запуска.'
      : running ? state.zapret === 'service' ? 'Профиль запущен как служба Windows.' : 'Профиль запущен вручную.'
        : 'Запустите выбранный профиль или подберите другой.';
  const send = (request: BackendRequest) => () => dispatch(request);
  const candidateIds = installation?.profiles.filter(profile => !state.hidden.includes(profile.id)).map(profile => profile.id) ?? [];
  function auto() {
    if (!ctx.preview) {
      const description = !installed
        ? 'Менеджер автоматически найдёт или установит актуальный Zapret, подготовит IPSet и hosts, проверит профили и установит службу только при 100% прохождении основных целей.'
        : 'Менеджер подготовит IPSet и hosts, проверит видимые профили и установит службу только при 100% прохождении основных целей.';
      confirm(ctx, 'Запустить автоматический подбор?', description,
        !installed ? 'Установить и подобрать' : 'Начать подбор', () => {
          dispatch({ operation: 'runProbe', payload: { mode: 'connectivity', ids: candidateIds, targets: [], targetGroup: 'all', auto: true } });
          navigate('profiles');
        });
      return;
    }
    if (!installed) {
      confirm(ctx, 'Начать автоматическую настройку?',
        'В демонстрации Zapret будет установлен, а лучший профиль запустится после проверки.',
        'Установить и подобрать', () => {
          dispatch({ operation: 'runProbe', payload: { mode: 'connectivity', ids: candidateIds, targets: defaultTargets, auto: true } });
          navigate('profiles');
        });
      return;
    }
    dispatch({ operation: 'runProbe', payload: { mode: 'connectivity', ids: candidateIds, targets: defaultTargets, auto: true } });
    navigate('profiles');
  }

  return <div className="page overview-page">
    <PageHeader title="Центр управления" description="Твоя сеть. Твои правила. Управляй подключением из одного места.">
      {show('logButton') && <Button data-layout-card="logButton" icon={FileText} onClick={() => openReport(ctx, 'Журнал приложения', state.logs.join('\n') || 'Журнал пока пуст.')}>Журнал</Button>}
    </PageHeader>
    <section className="overview-primary" aria-label="Состояние Zapret">
      <div className="overview-signal" data-tone={tone}><ShieldIcon size={28} strokeWidth={1.5} aria-hidden /></div>
      <div className="overview-head">
        <div className="kinq-eyebrow"><span className="kinq-live" data-tone={tone}/> {running ? 'АКТИВНО' : error ? 'ТРЕБУЕТСЯ ВНИМАНИЕ' : 'ОЖИДАНИЕ'}</div>
        <div className="overview-title-row">
          <h2>{headline}</h2>
          <div className="hero-version"><span>Zapret</span>{installed && <code>{installed}</code>}</div>
        </div>
        <p>{details}</p>
        <div className="actions">
          {!installed ? <Button kind="primary" icon={ArrowDownToLine} onClick={() => navigate('components')}>Установить Zapret</Button>
            : running ? <Button kind="primary" icon={Square} disabled={!!operation}
              onClick={send({ operation: 'stopZapret', payload: {} })}>Остановить</Button>
              : <Button kind="primary" icon={Play} busy={operation === 'Запуск Zapret'} disabled={!!operation}
                onClick={send({ operation: 'startZapret', payload: {} })}>Запустить</Button>}
          <Button icon={WandSparkles} disabled={!!operation || !!run || (installed ? !candidateIds.length : ctx.preview && !components.zapret.available)} onClick={auto}>Автоподбор профиля</Button>
        </div>
      </div>
      {installation && current && <div className="profile-summary">
        <span>Выбранный профиль</span>
        <strong title={current.name}>{current.name}</strong>
        <small>{installation.engine.executable} · {current.format}</small>
        <Button kind="quiet" icon={ArrowRight} onClick={() => navigate('profiles')}>Стратегии</Button>
      </div>}
    </section>
    {show('shortcuts') && <div className="kinq-smart-links" data-layout-card="shortcuts">
      <button onClick={()=>navigate('split')}><span>01</span><strong>Smart Split</strong><small>Раздельный трафик</small></button>
      <button onClick={()=>navigate('memory')}><span>02</span><strong>Память сетей</strong><small>Сохранённые стратегии</small></button>
      <button onClick={()=>navigate('game')}><span>03</span><strong>Game Guard</strong><small>Защита подключения</small></button>
      <button onClick={()=>navigate('health')}><span>04</span><strong>Health & Rollback</strong><small>Контроль и откат</small></button>
    </div>}
    {show('technicalMetrics') && <div className="kinq-metrics" data-layout-card="technicalMetrics" aria-label="Сведения о подключении">
      <button className="kinq-metric" onClick={() => navigate('profiles')}><Layers3 size={21}/><span>ДОСТУПНЫЕ СТРАТЕГИИ</span><strong>{candidateIds.length}</strong><small>Из установленного пакета</small></button>
      <button className="kinq-metric" onClick={() => navigate('components')}><Cpu size={21}/><span>СЕТЕВОЙ ДВИЖОК</span><strong>{installation?.engine.generation ? 'v'+installation.engine.generation : '—'}</strong><small>{installation?.engine.executable ?? 'Не установлен'}</small></button>
      <button className="kinq-metric" onClick={() => navigate('diagnostics')}><RadioTower size={21}/><span>СЛУЖБА WINDOWS</span><strong>{service ? 'Есть' : 'Нет'}</strong><small>Управление и диагностика</small></button>
    </div>}
    {run && <div className="overview-progress">
      <div><strong>Проверка профилей</strong><span>{run.done} из {run.ids.length}</span></div>
      <Progress done={run.done} total={run.ids.length} label="Проверка профилей" />
      <Button onClick={send({ operation: 'cancelProbe', payload: {} })}>Отменить</Button>
    </div>}
    {error && <Callout tone="error"><strong>Ошибка запуска {installation?.engine.executable ?? 'Zapret'}</strong><p>Причину можно уточнить по журналу и результатам диагностики.</p>
      <div className="actions"><Button kind="quiet" icon={ArrowRight} onClick={() => navigate('diagnostics')}>Открыть диагностику</Button>
        <Button kind="quiet" onClick={() => navigate('health')}>Контроль и откат</Button></div></Callout>}
    <div className="interface-quick-actions actions"><Button icon={ArrowDownToLine} onClick={() => navigate('components')}>Обновление KINQ NOIR</Button>
      <Button onClick={() => navigate('settings')}>Настроить интерфейс</Button></div>
    <div className={`overview-grid${show('recentActivity') ? '' : ' overview-grid-single'}`}>
      <section className="overview-services">
        <div className="section-title"><h2>{show('services') ? 'Службы и компоненты' : 'Обновления компонентов'}</h2></div>
        {show('services') && <div data-layout-card="services"><div className="service-row">
          <ServerCog size={18} aria-hidden /><div><strong>Служба Windows</strong>
            <small>{service ? 'Профиль доступен для автозапуска' : 'Запуск Zapret в фоне'}</small></div>
          <Status tone={service ? 'ok' : 'muted'}>{service ? 'Установлена' : 'Не установлена'}</Status>
          <Button kind="quiet" disabled={!installed || !!operation} onClick={() => service
            ? confirm(ctx, 'Удалить службу Windows?', 'Служба Zapret будет остановлена и удалена.',
              'Удалить службу', send({ operation: 'setService', payload: { enabled: false } }), true)
            : installService(ctx, state.activeProfile)}>{service ? 'Удалить' : 'Установить'}</Button>
        </div>
        <div className="service-row">
          <Send size={18} aria-hidden /><div><strong>Telegram Proxy</strong>
            <small>{components.telegram.installed ? `TG WS Proxy ${components.telegram.installed}` : 'Компонент не установлен'}</small></div>
          <Status tone={telegramRunning ? 'ok' : 'muted'}>{telegramRunning ? 'Работает' : 'Остановлен'}</Status>
          <Button kind="quiet" disabled={!!operation} onClick={components.telegram.installed && !telegramRunning
            ? send({ operation: 'toggleTelegram', payload: { action: 'start' } }) : () => navigate('telegram')}>
            {components.telegram.installed && !telegramRunning ? 'Запустить' : 'Открыть'}</Button>
        </div></div>}
        <div className="service-row">
          <ArrowDownToLine size={18} aria-hidden /><div><strong>Проверка компонентов</strong>
            <small>{updates.length ? updates.map(({ id }) => componentNames[id]).join(', ') : 'Текущий канал · ' + (state.general.channel === 'stable' ? 'стабильный' : 'предварительный')}</small></div>
          {(() => {
            const statuses = [components.zapret.comparisonStatus, components.telegram.comparisonStatus, components.manager.comparisonStatus];
            const hasError = statuses.some(s => s === 'error' || s === 'incompatible');
            const anyChecked = ctx.preview
              || statuses.some(s => s && s !== 'unchecked' && s !== 'not-installed')
              || !!(components.zapret.available || components.manager.available || components.telegram.available);
            const label = updates.length ? `Доступно: ${updates.length}`
              : hasError ? 'Ошибка проверки'
                : anyChecked ? 'Нет обновлений' : 'Не проверены';
            const statusTone: Tone = updates.length || hasError ? 'warn' : 'muted';
            return <Status tone={statusTone}>{label}</Status>;
          })()}
          <Button kind="quiet" disabled={!!operation} onClick={updates.length ? () => navigate('components') : send({ operation: 'checkUpdates', payload: {} })}>
            {updates.length ? 'Открыть' : 'Проверить'}</Button>
        </div>
      </section>
      {show('recentActivity') && <section className="activity-section" data-layout-card="recentActivity">
        <div className="section-title"><h2>Недавние события</h2><Clock3 size={15} aria-hidden /></div>
        {state.activity.length ? <ol className="activity-list">
          {state.activity.slice(0, 4).map((item, index) => <li key={index}>
            <span className="timeline-dot" data-tone={item.tone} /><span>{item.text}</span><time>{item.time}</time>
          </li>)}
        </ol> : <p className="muted quiet-empty">Здесь появятся первые действия.</p>}
      </section>}
    </div>
  </div>;
}
