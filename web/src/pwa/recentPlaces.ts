import { isPlacePage } from './cache';

const storageKey = 'lekplatskartan:recent-places';
const maxPlaces = 20;

type RecentPlace = { id: string; name: string; path: string };

function isRecentPlace(entry: unknown): entry is RecentPlace {
  if (!entry || typeof entry !== 'object') return false;
  const { id, name, path } = entry as Partial<RecentPlace>;
  if (typeof id !== 'string' || typeof name !== 'string' || typeof path !== 'string') return false;
  if (!/^\/(?:lekplats\/|\?place=)/.test(path)) return false;
  const url = new URL(path, location.origin);
  return url.origin === location.origin && (isPlacePage(url) || url.pathname === '/' && url.searchParams.has('place'));
}

export function readRecentPlaces(): RecentPlace[] {
  try {
    const entries: unknown = JSON.parse(localStorage.getItem(storageKey) ?? '[]');
    return Array.isArray(entries) ? entries.filter(isRecentPlace).slice(0, maxPlaces) : [];
  } catch {
    return [];
  }
}

export function rememberPlace(place: RecentPlace) {
  try {
    const entries = readRecentPlaces().filter(entry => entry.id !== place.id);
    localStorage.setItem(storageKey, JSON.stringify([place, ...entries].slice(0, maxPlaces)));
  } catch {
    // Browsers can disable local storage.
  }
}
