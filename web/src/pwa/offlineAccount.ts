import { useSyncExternalStore } from 'react';
import { clearRound } from '../round/roundStore';
import { favoritesCache, favoritesCacheKey, favoritesPath } from './cache';
import { clearRecentPlaces } from './recentPlaces';

const storageKey = 'lekplatskartan:offline-account';

// Last account observed in this page, including when it could not be stored.
let observedAccountId: string | null | undefined;

function getOfflineAccount() {
  try {
    return localStorage.getItem(storageKey);
  } catch {
    return null;
  }
}

export function resetRememberedAccountForTests() {
  observedAccountId = undefined;
}

export function rememberOfflineAccount(accountId: string | null) {
  const previous = observedAccountId !== undefined ? observedAccountId : getOfflineAccount();
  observedAccountId = accountId;
  // Recently viewed places and the round are not scoped per account. Clear them on
  // logout and account switch even when this browser has no service worker, and even
  // when the offline-account id itself cannot be written.
  if (previous && previous !== accountId) {
    clearRecentPlaces();
    clearRound();
  }

  if (!('serviceWorker' in navigator)) return;
  const stored = getOfflineAccount();
  if (stored === accountId) return;

  try {
    if (accountId) localStorage.setItem(storageKey, accountId);
    else localStorage.removeItem(storageKey);
  } catch {
    return;
  }
  window.dispatchEvent(new Event(storageKey));
  if (stored && 'caches' in window) {
    const key = favoritesCacheKey(new URL(favoritesPath, location.origin).href, stored);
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
