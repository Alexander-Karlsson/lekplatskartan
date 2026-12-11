import { useQueryClient } from '@tanstack/react-query';
import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { afterEach, expect, it, vi } from 'vitest';
import { AccountNavigation } from '../accounts/AccountNavigation';
import { LoginPage } from '../accounts/AuthPages';
import type { Account } from '../accounts/auth';
import { RoundPage } from '../round/RoundPage';
import { setRoundStop, useRoundStops } from '../round/roundStore';
import { renderWithQuery } from '../test/renderWithQuery';
import { rememberOfflineAccount, resetRememberedAccountForTests } from './offlineAccount';
import { RecentPlaces } from './RecentPlaces';
import { readRecentPlaces, rememberPlace, useRememberOpenPlace } from './recentPlaces';

const place = { id: 'park', name: 'Testparken', path: '/lekplats/trollhattan/testparken' };
const stop = { id: 'park', name: 'Testparken', lat: 58.31, lon: 12.32 };
const user: Account = {
  id: 'first-account', email: 'alex@example.test', displayName: 'Alex Test', roles: ['user'],
  createdAt: '2026-12-11T00:00:00Z', emailConfirmed: true, hasPassword: true, externalLogins: [],
};
const other: Account = { ...user, id: 'second-account', email: 'kim@example.test', displayName: 'Kim Test' };
const roundEmpty = 'Rundan är tom. Välj lekplatser från kartan eller bland dina favoriter.';

function enableServiceWorker() {
  if ('serviceWorker' in navigator) return;
  Object.defineProperty(navigator, 'serviceWorker', { configurable: true, value: {} });
}

function seedLocalState() {
  rememberPlace(place);
  setRoundStop(stop, true);
}

function mockApi(account: Account | null, extra?: (path: string, init?: RequestInit) => Response | undefined) {
  vi.stubGlobal('fetch', vi.fn(async (path: string, init?: RequestInit) => {
    const response = extra?.(path, init);
    if (response) return response;
    if (path === '/api/me') return account ? Response.json(account) : new Response(null, { status: 401 });
    if (path === '/api/auth/providers') return Response.json({ google: false });
    if (path === '/api/auth/csrf') return Response.json({ token: 'test-antiforgery' });
    if (path === '/api/me/notifications?page=1') return Response.json({ items: [], unread: 0, hasMore: false });
    throw new Error(`Unexpected request for ${path}`);
  }));
}

function RoundStops() {
  const { t } = useTranslation();
  const stops = useRoundStops();
  return stops.length
    ? <ul>{stops.map(item => <li key={item.id}>{item.name}</li>)}</ul>
    : <p>{t('round.empty')}</p>;
}

afterEach(() => {
  localStorage.clear();
  resetRememberedAccountForTests();
  Reflect.deleteProperty(navigator, 'serviceWorker');
});

function expectLocalHistoryCleared() {
  expect(readRecentPlaces()).toEqual([]);
  expect(localStorage.getItem('lekplatskartan:recent-places')).toBeNull();
  expect(localStorage.getItem('lekplatskartan:round')).toBeNull();
}

function failOfflineAccountWrite() {
  const setItem = Storage.prototype.setItem;
  const removeItem = Storage.prototype.removeItem;
  const rejectAccountKey = (key: string) => {
    if (key === 'lekplatskartan:offline-account') throw new Error('storage disabled');
  };
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(function (this: Storage, key: string, value: string) {
    rejectAccountKey(key);
    return setItem.call(this, key, value);
  });
  vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(function (this: Storage, key: string) {
    rejectAccountKey(key);
    return removeItem.call(this, key);
  });
}

it('keeps anonymous recently viewed places and the round, including after a first login', () => {
  enableServiceWorker();
  seedLocalState();

  rememberOfflineAccount(null);
  rememberOfflineAccount(user.id);
  rememberOfflineAccount(user.id);

  expect(readRecentPlaces()).toEqual([place]);
  expect(localStorage.getItem('lekplatskartan:round')).toContain(place.name);
});

it('clears recently viewed places and the round from the screen on logout', async () => {
  enableServiceWorker();
  mockApi(user, path => path === '/api/auth/logout' ? new Response(null, { status: 204 }) : undefined);
  renderWithQuery(<>
    <RecentPlaces />
    <RoundPage />
  </>);

  expect(await screen.findByLabelText('Kontomeny för Alex Test')).toBeVisible();
  seedLocalState();
  expect(await screen.findAllByText(place.name)).toHaveLength(2);

  fireEvent.click(screen.getByLabelText('Kontomeny för Alex Test'));
  fireEvent.click(screen.getByRole('button', { name: 'Logga ut' }));

  expect(await screen.findByRole('link', { name: 'Logga in' })).toBeVisible();
  expect(screen.getByText('Inga senast visade platser.')).toBeVisible();
  expect(screen.getByText(roundEmpty)).toBeVisible();
  expect(screen.queryByText(place.name)).toBeNull();
  expect(localStorage.getItem('lekplatskartan:recent-places')).toBeNull();
  expect(localStorage.getItem('lekplatskartan:round')).toBeNull();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBeNull();
});

it('clears recently viewed places and the round when signing directly into another account', async () => {
  enableServiceWorker();
  mockApi(user, path => path === '/api/auth/login' ? Response.json(other) : undefined);
  renderWithQuery(<>
    <RecentPlaces />
    <RoundStops />
    <LoginPage />
  </>, '/logga-in');

  expect(await screen.findByLabelText('Kontomeny för Alex Test')).toBeVisible();
  seedLocalState();
  expect(await screen.findAllByText(place.name)).toHaveLength(2);
  expect(screen.queryByText(roundEmpty)).toBeNull();

  fireEvent.change(screen.getByLabelText('E-postadress'), { target: { value: other.email } });
  fireEvent.change(screen.getByLabelText('Lösenord'), { target: { value: 'Lekplats!2026' } });
  fireEvent.click(screen.getByRole('button', { name: 'Logga in' }));

  await waitFor(() => {
    expect(screen.getByLabelText('Kontomeny för Kim Test')).toBeVisible();
    expect(screen.queryByText(place.name)).toBeNull();
  });
  expect(screen.getByText('Inga senast visade platser.')).toBeVisible();
  expect(screen.getByText(roundEmpty)).toBeVisible();
  expect(localStorage.getItem('lekplatskartan:recent-places')).toBeNull();
  expect(localStorage.getItem('lekplatskartan:round')).toBeNull();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBe(other.id);
});

it('clears recently viewed places and the round on logout without a service worker', async () => {
  expect('serviceWorker' in navigator).toBe(false);
  mockApi(user, path => path === '/api/auth/logout' ? new Response(null, { status: 204 }) : undefined);
  renderWithQuery(<>
    <RecentPlaces />
    <RoundPage />
  </>);

  expect(await screen.findByLabelText('Kontomeny för Alex Test')).toBeVisible();
  seedLocalState();
  expect(await screen.findAllByText(place.name)).toHaveLength(2);
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBeNull();

  fireEvent.click(screen.getByLabelText('Kontomeny för Alex Test'));
  fireEvent.click(screen.getByRole('button', { name: 'Logga ut' }));

  expect(await screen.findByRole('link', { name: 'Logga in' })).toBeVisible();
  expect(screen.getByText('Inga senast visade platser.')).toBeVisible();
  expect(screen.getByText(roundEmpty)).toBeVisible();
  expect(screen.queryByText(place.name)).toBeNull();
  expectLocalHistoryCleared();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBeNull();
});

it('clears recently viewed places and the round on an account switch without a service worker', () => {
  expect('serviceWorker' in navigator).toBe(false);
  rememberOfflineAccount(user.id);
  seedLocalState();
  expect(readRecentPlaces()).toEqual([place]);

  rememberOfflineAccount(other.id);

  expectLocalHistoryCleared();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBeNull();
});

it('still clears local history when storing the account id throws, and leaves the favorites cache untouched', () => {
  enableServiceWorker();
  const cache = { delete: vi.fn<(key: string) => Promise<boolean>>(async () => true) };
  vi.stubGlobal('caches', { open: vi.fn(async () => cache) });
  rememberOfflineAccount(user.id);
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBe(user.id);
  expect(caches.open).not.toHaveBeenCalled();
  seedLocalState();
  failOfflineAccountWrite();

  expect(() => rememberOfflineAccount(null)).not.toThrow();

  expectLocalHistoryCleared();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBe(user.id);
  expect(caches.open).not.toHaveBeenCalled();
  vi.restoreAllMocks();

  rememberOfflineAccount(user.id);
  seedLocalState();
  failOfflineAccountWrite();
  expect(() => rememberOfflineAccount(other.id)).not.toThrow();
  expectLocalHistoryCleared();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBe(user.id);
  expect(caches.open).not.toHaveBeenCalled();
  vi.restoreAllMocks();
});

it('still deletes the previous favorites cache entry when the account id is stored', async () => {
  enableServiceWorker();
  const cache = { delete: vi.fn<(key: string) => Promise<boolean>>(async () => true) };
  vi.stubGlobal('caches', { open: vi.fn(async () => cache) });
  rememberOfflineAccount(user.id);
  seedLocalState();

  rememberOfflineAccount(null);

  expectLocalHistoryCleared();
  expect(localStorage.getItem('lekplatskartan:offline-account')).toBeNull();
  expect(caches.open).toHaveBeenCalledOnce();
  await vi.waitFor(() => expect(cache.delete).toHaveBeenCalledWith(expect.stringContaining(user.id)));
});

const otherPlace = { id: 'pool', name: 'Plaskdammen', path: '/lekplats/vanersborg/plaskdammen' };

function OpenPlaceProbe() {
  const [mode, setMode] = useState<'place' | 'place-loading' | 'other' | 'other-loading'>('place');
  const selectedId = mode.startsWith('other') ? otherPlace.id : place.id;
  const current = mode === 'place' ? place : mode === 'other' ? otherPlace : null;
  useRememberOpenPlace(current, selectedId);
  return <>
    <button type="button" onClick={() => setMode(mode.startsWith('other') ? 'other-loading' : 'place-loading')}>Laddar plats</button>
    <button type="button" onClick={() => setMode('place')}>Visa plats</button>
    <button type="button" onClick={() => setMode('other')}>Visa annan plats</button>
  </>;
}

function ExpireSession() {
  const client = useQueryClient();
  return <button type="button" onClick={() => void client.invalidateQueries({ queryKey: ['account'] })}>Utgången session</button>;
}

it('does not write the open place back after logout, including from another tab', async () => {
  enableServiceWorker();
  rememberOfflineAccount(user.id);
  renderWithQuery(<OpenPlaceProbe />);
  await waitFor(() => expect(readRecentPlaces()).toEqual([place]));

  rememberOfflineAccount(null);
  expectLocalHistoryCleared();
  fireEvent.click(screen.getByRole('button', { name: 'Laddar plats' }));
  fireEvent.click(screen.getByRole('button', { name: 'Visa plats' }));
  expect(readRecentPlaces()).toEqual([]);

  fireEvent.click(screen.getByRole('button', { name: 'Visa annan plats' }));
  await waitFor(() => expect(readRecentPlaces()).toEqual([otherPlace]));

  localStorage.removeItem('lekplatskartan:recent-places');
  window.dispatchEvent(new StorageEvent('storage', { key: 'lekplatskartan:recent-places', newValue: null }));
  expect(readRecentPlaces()).toEqual([]);
  fireEvent.click(screen.getByRole('button', { name: 'Laddar plats' }));
  fireEvent.click(screen.getByRole('button', { name: 'Visa annan plats' }));
  expect(readRecentPlaces()).toEqual([]);
});

it('clears recently viewed places and the round when the session expires', async () => {
  enableServiceWorker();
  let expired = false;
  vi.stubGlobal('fetch', vi.fn(async (path: string) => {
    if (path === '/api/me') return expired ? new Response(null, { status: 401 }) : Response.json(user);
    if (path === '/api/me/notifications?page=1') return Response.json({ items: [], unread: 0, hasMore: false });
    throw new Error(`Unexpected request for ${path}`);
  }));
  renderWithQuery(<>
    <ExpireSession />
    <AccountNavigation />
    <RecentPlaces />
    <RoundStops />
  </>);

  expect(await screen.findByLabelText('Kontomeny för Alex Test')).toBeVisible();
  seedLocalState();
  expect(await screen.findAllByText(place.name)).toHaveLength(2);
  expired = true;
  fireEvent.click(screen.getByRole('button', { name: 'Utgången session' }));

  expect(await screen.findByRole('link', { name: 'Logga in' })).toBeVisible();
  expect(screen.getByText('Inga senast visade platser.')).toBeVisible();
  expect(screen.getByText(roundEmpty)).toBeVisible();
  expect(screen.queryByText(place.name)).toBeNull();
  expectLocalHistoryCleared();
});
