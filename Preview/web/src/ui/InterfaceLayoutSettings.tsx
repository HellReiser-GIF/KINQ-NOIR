import { createContext, useContext } from 'react';
import type { InterfaceLayout, OptionalCard, OptionalPage } from '../interface-layout';
import { defaultLayout, setCardVisibility, setPageVisibility } from '../interface-layout';
import { Button, Callout, Section, Segmented, Setting, Switch } from './primitives';

export const InterfaceLayoutContext = createContext<{
  layout: InterfaceLayout; available: boolean; change: (layout: InterfaceLayout) => void;
}>({ layout: defaultLayout(), available: true, change: () => {} });
export function useInterfaceLayout() { return useContext(InterfaceLayoutContext); }

const pageLabels: Record<OptionalPage, string> = {
  split: 'Smart Split', memory: 'Память сетей', game: 'Игровая защита', health: 'Контроль и откат',
  telegram: 'Telegram', network: 'Сеть', diagnostics: 'Диагностика',
};
const cardLabels: Record<OptionalCard, string> = {
  shortcuts: 'Быстрые ссылки Smart', technicalMetrics: 'Технические показатели', services: 'Служба и Telegram Proxy',
  recentActivity: 'Недавние события', logButton: 'Кнопка «Журнал»',
};

export function InterfaceLayoutSettings() {
  const { layout, available, change } = useInterfaceLayout();
  return <Section id="interface-layout-settings" title="Интерфейс" hint="Выберите, сколько информации показывать. Настройки сети, стратегии и журнал не меняются.">
    <div className="interface-layout-options" data-testid="interface-layout-settings">
      <div className="interface-mode-actions"><Segmented label="Режим интерфейса" value={layout.mode} items={[
        { value: 'simple', label: 'Простой' }, { value: 'advanced', label: 'Расширенный' }, { value: 'custom', label: 'Свой' },
      ]} onChange={mode => change({ ...layout, mode: mode as InterfaceLayout['mode'] })} />
        <Button onClick={() => change(defaultLayout())}>Сбросить интерфейс</Button></div>
      <p className="muted">Обзор, стратегии, компоненты и обновления, настройки и «Ещё» доступны всегда. Скрытые разделы открываются через «Ещё» или поиск. При ошибке диагностика показывается независимо от режима.</p>
      <p className="muted">Сброс возвращает простой режим и очищает только выбранные разделы и карточки.</p>
      {layout.mode === 'custom' && <>
        <h3>Разделы в боковом меню</h3>
        <div className="interface-toggle-grid">{Object.entries(pageLabels).map(([id, label]) => <Setting key={id} label={label}>
          <Switch label={`Раздел: ${label}`} checked={layout.pages.includes(id as OptionalPage)}
            onChange={visible => change(setPageVisibility(layout, id as OptionalPage, visible))} />
        </Setting>)}</div>
        <h3>Карточки обзора</h3>
        <div className="interface-toggle-grid">{Object.entries(cardLabels).map(([id, label]) => <Setting key={id} label={label}>
          <Switch label={`Карточка: ${label}`} checked={layout.cards.includes(id as OptionalCard)}
            onChange={visible => change(setCardVisibility(layout, id as OptionalCard, visible))} />
        </Setting>)}</div>
      </>}
      {!available && <div role="alert"><Callout tone="warn"><strong>Не удалось сохранить вид интерфейса</strong><p>Выбор действует в текущем сеансе. После перезапуска он может сброситься; повторите изменение, чтобы попробовать сохранить снова.</p></Callout></div>}
    </div>
  </Section>;
}
