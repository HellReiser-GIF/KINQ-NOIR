/** Local, display-only section search. Does not read settings or invoke actions. */
export type NavigationEntry<T extends string = string> = {
  id: T; label: string; keywords: string;
};

function normalize(text: string): string {
  return text.toLocaleLowerCase('ru-RU').replaceAll('ё', 'е').trim();
}

export function searchNavigation<T extends NavigationEntry>(entries: readonly T[], query: string): T[] {
  const tokens = normalize(query.slice(0, 120)).split(/\s+/).filter(Boolean);
  return entries.filter(entry => {
    const haystack = normalize(entry.label + ' ' + entry.keywords);
    return tokens.every(token => haystack.includes(token));
  });
}
