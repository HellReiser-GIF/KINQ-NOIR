import type { Page } from './model';

// Presentation data only. Do not mix with Snapshot.hidden (hidden strategies),
// GeneralSettings, device/network settings, or any native operation payload.
export const layoutStorageKey = 'kinq-noir.interface-layout.v1';
export const layoutModes = ['simple', 'advanced', 'custom'] as const;
export type LayoutMode = typeof layoutModes[number];
export const requiredPages = ['overview', 'profiles', 'components', 'settings'] as const;
export const optionalPages = ['split', 'memory', 'game', 'health', 'telegram', 'network', 'diagnostics'] as const;
export type OptionalPage = typeof optionalPages[number];
export const optionalCards = ['shortcuts', 'technicalMetrics', 'services', 'recentActivity', 'logButton'] as const;
export type OptionalCard = typeof optionalCards[number];
export type InterfaceLayout = { schema: 1; mode: LayoutMode; pages: OptionalPage[]; cards: OptionalCard[] };
type LayoutStorage = Pick<Storage, 'getItem' | 'setItem'>;
const maxChars = 4096;

export function defaultLayout(): InterfaceLayout {
  return { schema: 1, mode: 'simple', pages: [], cards: [] };
}

// Stable order, deduplication and allow-lists make corrupted/old preferences harmless.
function known<T extends string>(input: unknown, allowed: readonly T[]): T[] {
  return Array.isArray(input) ? allowed.filter(value => input.includes(value)) : [];
}

export function sanitizeLayout(input: unknown): InterfaceLayout {
  if (!input || typeof input !== 'object' || Array.isArray(input)) return defaultLayout();
  const value = input as Record<string, unknown>;
  if (value.schema !== 1 || !layoutModes.includes(value.mode as LayoutMode) ||
      !Array.isArray(value.pages) || !Array.isArray(value.cards)) return defaultLayout();
  return { schema: 1, mode: value.mode as LayoutMode, pages: known(value.pages, optionalPages), cards: known(value.cards, optionalCards) };
}

export function readLayout(storage: LayoutStorage): { layout: InterfaceLayout; available: boolean } {
  try {
    const raw = storage.getItem(layoutStorageKey);
    if (raw === null || raw.length > maxChars) return { layout: defaultLayout(), available: true };
    try { return { layout: sanitizeLayout(JSON.parse(raw)), available: true }; }
    catch { return { layout: defaultLayout(), available: true }; }
  } catch { return { layout: defaultLayout(), available: false }; }
}

export function persistLayout(storage: LayoutStorage, layout: InterfaceLayout): boolean {
  try { storage.setItem(layoutStorageKey, JSON.stringify(sanitizeLayout(layout))); return true; }
  catch { return false; }
}

export function isPageVisible(layout: InterfaceLayout, page: Page, needsDiagnostics = false): boolean {
  if (requiredPages.some(id => id === page)) return true;
  if (page === 'diagnostics' && needsDiagnostics) return true;
  if (!optionalPages.some(id => id === page)) return false;
  return layout.mode === 'advanced' || (layout.mode === 'custom' && layout.pages.some(id => id === page));
}

export function isCardVisible(layout: InterfaceLayout, card: OptionalCard): boolean {
  return optionalCards.includes(card) && (layout.mode === 'advanced' || (layout.mode === 'custom' && layout.cards.includes(card)));
}

export function setPageVisibility(layout: InterfaceLayout, id: OptionalPage, visible: boolean): InterfaceLayout {
  return sanitizeLayout({ ...layout, pages: visible ? [...layout.pages, id] : layout.pages.filter(value => value !== id) });
}

export function setCardVisibility(layout: InterfaceLayout, id: OptionalCard, visible: boolean): InterfaceLayout {
  return sanitizeLayout({ ...layout, cards: visible ? [...layout.cards, id] : layout.cards.filter(value => value !== id) });
}
