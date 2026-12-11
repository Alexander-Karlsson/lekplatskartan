import { useSyncExternalStore } from 'react';
import { isPlacePage } from './cache';

const storageKey = 'lekplatskartan:recent-places';
const changeEvent = 'lekplatskartan:recent-places-changed';
const maxPlaces = 20;

type RecentPlace = { id: string; name: string; path: string };
let snapshot: RecentPlace[] = [];
let stored: string | null | undefined;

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
    const raw = localStorage.getItem(storageKey);
    if (raw !== stored) {
      const entries: unknown = JSON.parse(raw ?? '[]');
      snapshot = Array.isArray(entries) ? entries.filter(isRecentPlace).slice(0, maxPlaces) : [];
      stored = raw;
    }
  } catch {
    // Browsers can disable local storage.
  }
  return snapshot;
}

function subscribe(notify: () => void) {
  function onStorage(event: StorageEvent) {
    if (event.key === storageKey || event.key === null) notify();
  }
  window.addEventListener(changeEvent, notify);
  window.addEventListener('storage', onStorage);
  return () => {
    window.removeEventListener(changeEvent, notify);
    window.removeEventListener('storage', onStorage);
  };
}

export function useRecentPlaces() {
  return useSyncExternalStore(subscribe, readRecentPlaces);
}

export function rememberPlace(place: RecentPlace) {
  try {
    const entries = readRecentPlaces().filter(entry => entry.id !== place.id);
    localStorage.setItem(storageKey, JSON.stringify([place, ...entries].slice(0, maxPlaces)));
  } catch {
    // Browsers can disable local storage.
    return;
  }
  window.dispatchEvent(new Event(changeEvent));
}

export function clearRecentPlaces() {
  snapshot = [];
  try {
    localStorage.removeItem(storageKey);
    stored = null;
  } catch {
    // Drop the in-memory list even when storage cannot be updated.
    stored = undefined;
  }
  window.dispatchEvent(new Event(changeEvent));
}
