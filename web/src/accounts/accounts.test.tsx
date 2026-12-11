import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import type { PlaceDetails } from '../places';
import { renderWithQuery } from '../test/renderWithQuery';
import { AccountNavigation } from './AccountNavigation';
import { LoginPage, RegisterPage } from './AuthPages';
import { FavoriteAction } from './FavoriteAction';
import { ProfilePage } from './ProfilePage';
import type { Account } from './auth';

const user: Account = {
  id: 'test-account', email: 'alex@example.test', displayName: 'Alex Test', roles: ['user'],
  createdAt: '2026-12-11T00:00:00Z', emailConfirmed: true, hasPassword: true, externalLogins: [],
};
const place: PlaceDetails = {
  id: 'park', slug: 'testparken', name: 'Testparken', kind: 'playground', municipalityCode: '1488',
  source: 'osm', lat: 58.31, lon: 12.22, municipalityName: 'Trollhättan', sourceLicense: 'ODbL',
  sourceAttribution: 'OpenStreetMap', directionsUrl: 'https://example.test', facts: [],
};

function mockApi(account: Account | null, extra?: (path: string, init?: RequestInit) => Response | undefined) {
  const fetcher = vi.fn(async (path: string, init?: RequestInit) => {
    const response = extra?.(path, init);
    if (response) return response;
    if (path === '/api/me') return account ? Response.json(account) : new Response(null, { status: 401 });
    if (path === '/api/auth/providers') return Response.json({ google: false });
    if (path === '/api/auth/csrf') return Response.json({ token: 'test-antiforgery' });
    if (path === '/api/me/favorites') return Response.json([]);
    if (path === '/api/me/notifications?page=1') return Response.json({ items: [], unread: 0, hasMore: false });
    throw new Error(`Unexpected request for ${path}`);
  });
  vi.stubGlobal('fetch', fetcher);
  return fetcher;
}

it('validates login fields and displays a rejected login in Swedish', async () => {
  const fetcher = mockApi(null, path => path === '/api/auth/login' ? new Response(null, { status: 401 }) : undefined);
  renderWithQuery(<LoginPage />, '/logga-in');
  const submit = screen.getByRole('button', { name: 'Logga in' });
  fireEvent.click(submit);
  expect(screen.getByRole('alert')).toHaveTextContent('Kontrollera att alla fält');
  expect(fetcher.mock.calls.some(([path]) => path === '/api/auth/login')).toBe(false);

  fireEvent.change(screen.getByLabelText('E-postadress'), { target: { value: user.email } });
  fireEvent.change(screen.getByLabelText('Lösenord'), { target: { value: 'incorrect' } });
  fireEvent.click(submit);
  expect(await screen.findByText('E-postadressen eller lösenordet är fel.')).toHaveAttribute('role', 'alert');
});

it('requires both registration confirmations before sending the request', async () => {
  const fetcher = mockApi(null, path => path === '/api/auth/register'
    ? Response.json({ email: user.email }, { status: 201 }) : undefined);
  renderWithQuery(<RegisterPage />, '/registrera');
  fireEvent.change(screen.getByLabelText('Visningsnamn'), { target: { value: user.displayName } });
  fireEvent.change(screen.getByLabelText('E-postadress'), { target: { value: user.email } });
  fireEvent.change(screen.getByLabelText('Nytt lösenord'), { target: { value: 'Lekplats!2026' } });
  const register = screen.getByRole('button', { name: 'Skapa konto' });
  fireEvent.click(register);
  expect(screen.getByRole('alert')).toHaveTextContent('Du måste bekräfta att du fyllt 18 år');
  fireEvent.click(screen.getByLabelText('Jag har fyllt 18 år'));
  fireEvent.click(register);
  expect(fetcher.mock.calls.some(([path]) => path === '/api/auth/register')).toBe(false);
  fireEvent.click(screen.getByLabelText('Jag godkänner villkoren'));
  fireEvent.click(register);
  await waitFor(() => {
    const request = fetcher.mock.calls.find(([path]) => path === '/api/auth/register')?.[1];
    expect(JSON.parse(String(request?.body))).toMatchObject({ acceptTerms: true, confirmAdult: true });
  });
});

it('explains why Google sign-in is disabled', async () => {
  mockApi(null);
  renderWithQuery(<LoginPage />);
  const button = screen.getByRole('button', { name: 'Fortsätt med Google' });
  expect(button).toBeDisabled();
  expect(await screen.findByText('Google-inloggning är inte konfigurerad ännu')).toBeVisible();
  expect(button).toHaveAccessibleDescription('Google-inloggning är inte konfigurerad ännu');
});

it('shows a login link in the anonymous app bar', async () => {
  mockApi(null);
  renderWithQuery(<AccountNavigation />);
  expect(await screen.findByRole('link', { name: 'Logga in' })).toHaveAttribute('href', '/logga-in?returnUrl=%2F');
});

it('shows profile, favorites and logout for a signed-in user', async () => {
  mockApi(user, path => path === '/api/auth/logout' ? new Response(null, { status: 204 }) : undefined);
  renderWithQuery(<AccountNavigation />);
  const menu = await screen.findByLabelText('Kontomeny för Alex Test');
  expect(menu).toHaveTextContent('AT');
  fireEvent.click(menu);
  expect(screen.getByRole('link', { name: 'Profil' })).toHaveAttribute('href', '/profil');
  expect(screen.getByRole('link', { name: 'Mina favoriter' })).toHaveAttribute('href', '/favoriter');
  fireEvent.click(screen.getByRole('button', { name: 'Logga ut' }));
  expect(await screen.findByRole('link', { name: 'Logga in' })).toBeVisible();
});

it('sends an anonymous visitor to login with a return URL for the selected place', async () => {
  mockApi(null);
  renderWithQuery(<FavoriteAction place={place} />, '/?place=park');
  expect(await screen.findByRole('link', { name: 'Logga in för att spara som favorit' }))
    .toHaveAttribute('href', '/logga-in?returnUrl=%2F%3Fplace%3Dpark');
});

it('optimistically saves a favorite and sends credentials and antiforgery', async () => {
  let saved = false;
  let complete!: () => void;
  const response = new Promise<Response>(resolve => {
    complete = () => resolve(new Response(null, { status: 204 }));
  });
  const fetcher = mockApi(user, path => {
    if (path === '/api/me/favorites/park') {
      saved = true;
      // The response is held until the optimistic UI state has been observed.
      return Response.json({});
    }
    if (path === '/api/me/favorites' && saved) return Response.json([{ ...place, createdAt: user.createdAt }]);
  });
  const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation(async (path, init) => {
    const result = await original(path, init);
    return path === '/api/me/favorites/park' ? response : result;
  });
  renderWithQuery(<FavoriteAction place={place} />);
  const button = await screen.findByRole('button', { name: 'Spara som favorit' });
  await waitFor(() => expect(button).toBeEnabled());
  fireEvent.click(button);
  expect(await screen.findByRole('button', { name: 'Ta bort favorit' })).toHaveAttribute('aria-pressed', 'true');
  await waitFor(() => {
    const request = fetcher.mock.calls.find(([path]) => path === '/api/me/favorites/park')?.[1];
    expect(request?.method).toBe('PUT');
    expect(request?.credentials).toBe('same-origin');
    expect(new Headers(request?.headers).get('X-XSRF-TOKEN')).toBe('test-antiforgery');
  });
  complete();
  await waitFor(() => expect(button).toBeEnabled());
});

it('links to the data download and requests confirmation before deleting an account', async () => {
  const fetcher = mockApi(user, (path, init) => path === '/api/me' && init?.method === 'DELETE'
    ? new Response(null, { status: 204 }) : undefined);
  renderWithQuery(<ProfilePage />, '/profil');
  const download = await screen.findByRole('link', { name: 'Ladda ner mina data' });
  expect(download).toHaveAttribute('href', '/api/me/export');
  expect(download).toHaveAttribute('download');
  const dialogElement = document.querySelector('dialog')!;
  Object.assign(dialogElement, {
    showModal: () => { dialogElement.open = true; },
    close: () => { dialogElement.open = false; },
  });
  fireEvent.click(screen.getByRole('button', { name: 'Radera konto' }));
  const dialog = screen.getByRole('dialog', { name: 'Radera konto' });
  expect(dialog).toBeVisible();
  expect(fetcher.mock.calls.some(([, init]) => init?.method === 'DELETE')).toBe(false);
  fireEvent.change(within(dialog).getByLabelText('Nuvarande lösenord'), { target: { value: 'Lekplats!2026' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Radera konto' }));
  await waitFor(() => {
    const request = fetcher.mock.calls.find(([, init]) => init?.method === 'DELETE')?.[1];
    expect(JSON.parse(String(request?.body))).toEqual({ password: 'Lekplats!2026' });
  });
});
