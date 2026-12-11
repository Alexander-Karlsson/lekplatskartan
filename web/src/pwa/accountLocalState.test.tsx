import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useTranslation } from 'react-i18next';
import { afterEach, expect, it, vi } from 'vitest';
import { LoginPage } from '../accounts/AuthPages';
import type { Account } from '../accounts/auth';
import { RoundPage } from '../round/RoundPage';
import { setRoundStop, useRoundStops } from '../round/roundStore';
import { renderWithQuery } from '../test/renderWithQuery';
import { rememberOfflineAccount } from './offlineAccount';
import { RecentPlaces } from './RecentPlaces';
import { readRecentPlaces, rememberPlace } from './recentPlaces';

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
  Reflect.deleteProperty(navigator, 'serviceWorker');
});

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
