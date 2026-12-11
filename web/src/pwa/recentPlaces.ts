import { useEffect, useRef, useSyncExternalStore } from 'react';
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

function subscribeCleared(onCleared: () => void) {
  function notifyIfEmpty() {
    if (readRecentPlaces().length === 0) onCleared();
  }
  function onStorage(event: StorageEvent) {
    if (event.key === storageKey || event.key === null) notifyIfEmpty();
  }
  window.addEventListener(changeEvent, notifyIfEmpty);
  window.addEventListener('storage', onStorage);
  return () => {
    window.removeEventListener(changeEvent, notifyIfEmpty);
    window.removeEventListener('storage', onStorage);
  };
}

// The open place is recorded again when its details reload. After logout that
// reload must not put the previous account's place back; a later selection may.
export function useRememberOpenPlace(place: RecentPlace | null, selectedId: string | undefined) {
  const blockedPath = useRef<string | null>(null);
  const path = place?.path ?? null;
  const id = place?.id;
  const name = place?.name;

  useEffect(() => {
    if (!selectedId) {
      blockedPath.current = null;
      return;
    }
    if (!path) return;
    if (blockedPath.current && blockedPath.current !== path) blockedPath.current = null;
    return subscribeCleared(() => { blockedPath.current = path; });
  }, [path, selectedId]);

  useEffect(() => {
    if (!selectedId || !id || !name || !path || blockedPath.current === path) return;
    rememberPlace({ id, name, path });
  }, [id, name, path, selectedId]);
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
