import { useSyncExternalStore } from 'react';
import { clearRound } from '../round/roundStore';
import { favoritesCache, favoritesCacheKey, favoritesPath } from './cache';
import { clearRecentPlaces } from './recentPlaces';

const storageKey = 'lekplatskartan:offline-account';

function getOfflineAccount() {
  try {
    return localStorage.getItem(storageKey);
  } catch {
    return null;
  }
}

export function rememberOfflineAccount(accountId: string | null) {
  if (!('serviceWorker' in navigator)) return;
  const previous = getOfflineAccount();
  if (previous === accountId) return;

  try {
    if (accountId) localStorage.setItem(storageKey, accountId);
    else localStorage.removeItem(storageKey);
  } catch {
    return;
  }
  window.dispatchEvent(new Event(storageKey));
  if (!previous) return;
  // Same account change that deletes the favorites cache: this browser history is not scoped per account.
  clearRecentPlaces();
  clearRound();
  if ('caches' in window) {
    const key = favoritesCacheKey(new URL(favoritesPath, location.origin).href, previous);
    void caches.open(favoritesCache).then(cache => cache.delete(key)).catch(() => undefined);
  }
}

function subscribe(onChange: () => void) {
  window.addEventListener(storageKey, onChange);
  window.addEventListener('storage', onChange);
  return () => {
    window.removeEventListener(storageKey, onChange);
    window.removeEventListener('storage', onChange);
  };
}

export function useOfflineAccount() {
  return useSyncExternalStore(subscribe, getOfflineAccount);
}
