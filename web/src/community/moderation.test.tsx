import { fireEvent, screen, within } from '@testing-library/react';
import { beforeEach, expect, it, vi } from 'vitest';
import type { Account } from '../accounts/auth';
import type { PlaceDetails } from '../places';
import { renderWithQuery } from '../test/renderWithQuery';
import { NotificationsPage } from './CommunityPages';
import { ModeratorPage } from './ModeratorPage';
import { ReportDialog } from './ReportDialog';
import { ReportPage } from './ReportPage';
import { SuggestionButton } from './SuggestionDialog';

const account: Account = {
  id: 'moderator', email: 'alex@example.test', displayName: 'Alex Test', roles: ['moderator'],
  createdAt: '2026-12-11T00:00:00Z', emailConfirmed: true, hasPassword: true, externalLogins: [],
};
const placePath = '/lekplats/vanersborg/parken';
const place: PlaceDetails = {
  id: 'place-1', slug: 'parken', name: 'Parken', kind: 'playground', municipalityCode: '1487',
  source: 'osm', lat: 58.38, lon: 12.32, municipalityName: 'Vänersborg', sourceLicense: 'ODbL',
  sourceAttribution: 'OpenStreetMap', directionsUrl: 'https://example.test', facts: [],
};

beforeEach(() => {
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: { configurable: true, value: function (this: HTMLDialogElement) { this.open = true; } },
    close: { configurable: true, value: function (this: HTMLDialogElement) { this.open = false; } },
  });
});

function mockApi(extra: (path: string, init?: RequestInit) => Response | undefined, user: Account | null = account) {
  const fetcher = vi.fn(async (path: string, init?: RequestInit) => {
    const response = extra(path, init);
    if (response) return response;
    if (path === '/api/me') return user ? Response.json(user) : new Response(null, { status: 401 });
    if (path === '/api/auth/csrf') return Response.json({ token: 'test-token' });
    if (path === '/api/me/notifications?page=1') return Response.json({ items: [], unread: 0, hasMore: false });
    if (path === '/api/tags') return Response.json([]);
    throw new Error(`Unexpected request for ${path}`);
  });
  vi.stubGlobal('fetch', fetcher);
  return fetcher;
}

function requestBody(fetcher: ReturnType<typeof mockApi>, path: string) {
  const [request] = fetcher.mock.calls.filter(([url]) => url === path);
  expect(request?.[1]?.method).toBe('POST');
  return JSON.parse(String(request?.[1]?.body));
}

it('validates a name correction and sends the selected kind, name and comment', async () => {
  const path = '/api/places/place-1/suggestions';
  const fetcher = mockApi(url => url === path ? Response.json({ status: 'pending' }, { status: 201 }) : undefined);
  renderWithQuery(<SuggestionButton place={place} signedIn />, placePath);

  fireEvent.click(screen.getByRole('button', { name: 'Föreslå ändring' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Föreslå ändring' }));
  expect(dialog.getByRole('radio', { name: 'Fel namn' })).toBeChecked();
  const submit = dialog.getByRole('button', { name: 'Skicka förslag' });
  fireEvent.click(submit);
  expect(dialog.getByRole('alert')).toHaveTextContent('Fyll i uppgifterna för ändringen.');
  expect(fetcher.mock.calls.some(([url]) => url === path)).toBe(false);

  fireEvent.change(dialog.getByLabelText('Nytt namn'), { target: { value: '  Ängsparken  ' } });
  fireEvent.change(dialog.getByLabelText('Kommentar (valfri)'), { target: { value: 'Namnet står på skylten.' } });
  fireEvent.click(submit);
  expect(await dialog.findByRole('status')).toHaveTextContent('Ändringsförslaget har skickats.');
  expect(requestBody(fetcher, path)).toEqual({
    kind: 'name', payload: { name: 'Ängsparken' }, comment: 'Namnet står på skylten.',
  });
});

it.each([
  ['place', 'Rapportera plats'],
  ['review', 'Rapportera recension'],
  ['photo', 'Rapportera foto'],
  ['user', 'Rapportera användare'],
] as const)('validates and sends a report for %s', async (targetType, title) => {
  const fetcher = mockApi(url => url === '/api/reports' ? new Response(null, { status: 204 }) : undefined);
  const onReported = vi.fn();
  renderWithQuery(<ReportDialog targetType={targetType} targetId="target-id" signedIn
    onClose={vi.fn()} onReported={onReported} />, placePath);

  const dialog = within(screen.getByRole('dialog', { name: title }));
  expect(dialog.getByRole('link', { name: 'Rapportera innehåll' })).toHaveAttribute('href', '/rapportera');
  const submit = dialog.getByRole('button', { name: 'Skicka rapport' });
  fireEvent.click(submit);
  expect(dialog.getByRole('alert')).toHaveTextContent('välj en anledning');
  expect(fetcher.mock.calls.some(([url]) => url === '/api/reports')).toBe(false);

  fireEvent.change(dialog.getByLabelText('Anledning'), { target: { value: 'spam' } });
  fireEvent.click(submit);
  expect(await dialog.findByRole('status')).toHaveTextContent('Rapporten skickades.');
  expect(onReported).toHaveBeenCalledExactlyOnceWith('spam');
  expect(requestBody(fetcher, '/api/reports')).toMatchObject({ targetType, targetId: 'target-id', reason: 'spam' });
});

it('filters the moderation queue and requires a reason before submitting a decision', async () => {
  const decisionPath = '/api/moderation/place/place-1/decision';
  let decided = false;
  const fetcher = mockApi(url => {
    if (url === decisionPath) {
      decided = true;
      return new Response(null, { status: 204 });
    }
    if (url === '/api/moderation/queue?status=open&page=1' || url === '/api/moderation/queue?type=place&status=open&page=1') {
      return Response.json({ hasMore: false, items: decided ? [] : [{
        id: 'place-1', type: 'place', title: 'Ängsparken', status: 'pending', createdAt: account.createdAt,
        preview: 'Gungor vid stigen', reportCount: 0, reports: [],
      }] });
    }
  });
  renderWithQuery(<ModeratorPage />, '/moderering');

  expect(await screen.findByText('Gungor vid stigen')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Logg' })).toHaveAttribute('href', '/moderering/logg');
  const type = screen.getByRole('button', { name: 'Plats' });
  fireEvent.click(type);
  expect(type).toHaveAttribute('aria-pressed', 'true');
  await screen.findByRole('heading', { name: 'Ängsparken' });
  expect(fetcher).toHaveBeenCalledWith('/api/moderation/queue?type=place&status=open&page=1', expect.any(Object));

  fireEvent.click(screen.getByRole('button', { name: 'Godkänn' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Godkänn' }));
  const reason = dialog.getByLabelText('Motivering (minst 10 tecken)');
  const save = dialog.getByRole('button', { name: 'Spara beslut' });
  fireEvent.change(reason, { target: { value: 'Kort' } });
  fireEvent.click(save);
  expect(dialog.getByRole('alert')).toHaveTextContent('Skriv en motivering på minst 10 tecken.');
  expect(fetcher.mock.calls.some(([url]) => url === decisionPath)).toBe(false);

  fireEvent.change(reason, { target: { value: 'Platsen finns vid stigen.' } });
  fireEvent.click(save);
  expect(await screen.findByText('Beslutet har sparats.')).toBeVisible();
  expect(await screen.findByText('Inga ärenden matchar det här urvalet.')).toBeVisible();
  expect(screen.getByRole('button', { name: 'Rensa filter' })).toBeVisible();
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(requestBody(fetcher, decisionPath)).toEqual({
    decision: 'approve', reason: 'Platsen finns vid stigen.', statementOfReasons: '',
  });
});

it('shows unread notifications in the account menu and clears the badge after marking one read', async () => {
  let readAt: string | null = null;
  const readPath = '/api/me/notifications/notice-1/read';
  const fetcher = mockApi(url => {
    if (url === readPath) {
      readAt = account.createdAt;
      return new Response(null, { status: 204 });
    }
    if (url === '/api/me/notifications?page=1') return Response.json({
      unread: readAt ? 0 : 1, hasMore: false, items: [{
        id: 'notice-1', title: 'Ditt innehåll har dolts', body: 'Recensionen innehöll reklam.',
        createdAt: account.createdAt, readAt,
      }],
    });
  });
  renderWithQuery(<NotificationsPage />, '/notiser');

  expect(await screen.findByRole('heading', { name: 'Ditt innehåll har dolts' })).toBeVisible();
  const menu = screen.getByLabelText('Kontomeny för Alex Test');
  expect(menu).toHaveAttribute('title', '1 olästa');
  expect(within(menu).getByText('1')).toBeVisible();
  expect(screen.getByText('Recensionen innehöll reklam.')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Kontakt och omprövning' })).toHaveAttribute('href', '/rapportera');
  fireEvent.click(screen.getByRole('button', { name: 'Markera som läst' }));
  await screen.findByRole('heading', { name: 'Ditt innehåll har dolts' });
  await vi.waitFor(() => {
    expect(menu).not.toHaveAttribute('title');
    expect(screen.queryByRole('button', { name: 'Markera som läst' })).not.toBeInTheDocument();
  });
  expect(fetcher).toHaveBeenCalledWith(readPath, expect.objectContaining({ method: 'POST' }));
});

it('requires a valid link, description and good-faith declaration on the public report page', async () => {
  const fetcher = mockApi(url => {
    if (url === '/api/reports/contact') return Response.json({ email: 'kontakt@example.test' });
    if (url === '/api/reports') return new Response(null, { status: 204 });
  }, null);
  renderWithQuery(<ReportPage />, '/rapportera');

  expect(screen.getByRole('heading', { name: 'Rapportera innehåll' })).toBeVisible();
  expect(await screen.findByText('kontakt@example.test')).toBeVisible();
  const link = screen.getByLabelText('Länk till innehållet');
  const submit = screen.getByRole('button', { name: 'Skicka rapport' });
  fireEvent.change(screen.getByLabelText('Anledning'), { target: { value: 'olagligt' } });
  fireEvent.change(link, { target: { value: 'ftp://example.test/parken' } });
  fireEvent.click(submit);
  expect(screen.getByRole('alert')).toHaveTextContent('Kontrollera länken');
  expect(fetcher.mock.calls.some(([url]) => url === '/api/reports')).toBe(false);

  const contentUrl = 'https://example.test' + placePath;
  fireEvent.change(link, { target: { value: contentUrl } });
  fireEvent.change(screen.getByLabelText('Beskriv problemet'), { target: { value: 'Sidan innehåller personuppgifter.' } });
  fireEvent.click(submit);
  expect(screen.getByRole('alert')).toBeVisible();
  expect(fetcher.mock.calls.some(([url]) => url === '/api/reports')).toBe(false);

  fireEvent.click(screen.getByLabelText('Jag intygar i god tro att uppgifterna är korrekta'));
  fireEvent.change(screen.getByLabelText('E-post för återkoppling (valfri)'), { target: { value: 'besokare@example.test' } });
  fireEvent.click(submit);
  expect(await screen.findByText('Rapporten skickades.')).toBeVisible();
  expect(requestBody(fetcher, '/api/reports')).toEqual({
    contentUrl, reason: 'olagligt', text: 'Sidan innehåller personuppgifter.', email: 'besokare@example.test', declaration: true,
  });
});
