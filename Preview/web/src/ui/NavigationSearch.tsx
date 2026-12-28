import { useEffect, useRef, useState } from 'react';
import { Search } from 'lucide-react';
import type { Page } from '../model';
import { searchNavigation, type NavigationEntry } from '../navigation-search';
import { Button, Input } from './primitives';

export function NavigationSearch({ entries, current, onChoose }: {
  entries: readonly NavigationEntry<Page>[];
  current: Page;
  onChoose: (id: Page) => void;
}) {
  const [query, setQuery] = useState('');
  const inputRef = useRef<HTMLDivElement>(null);
  const matches = searchNavigation(entries, query);
  useEffect(() => { inputRef.current?.querySelector('input')?.focus(); }, []);

  return <div className="dialog-content navigation-search">
    <div ref={inputRef}>
      <Input label="Найти раздел" placeholder="Например: обновления, Telegram, откат"
        value={query} maxLength={120} onChange={event => setQuery(event.target.value)}
        onKeyDown={event => {
          if (event.key === 'Enter' && !event.nativeEvent.isComposing && matches.length === 1) {
            event.preventDefault();
            onChoose(matches[0].id);
          }
        }} />
    </div>
    <p className="muted" role="status">{matches.length ? `Найдено разделов: ${matches.length}` : 'Разделы не найдены. Попробуйте другое слово.'}</p>
    <div className="navigation-search-results" role="group" aria-label="Найденные разделы">
      {matches.map(entry => <Button key={entry.id} icon={Search} aria-current={entry.id === current ? 'page' : undefined}
        onClick={() => onChoose(entry.id)}>{entry.label}{entry.id === current && <small>Текущий раздел</small>}</Button>)}
    </div>
  </div>;
}
