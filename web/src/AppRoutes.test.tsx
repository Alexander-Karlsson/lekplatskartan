import { fireEvent, screen, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import type { Account } from './accounts/auth';
import { AppRoutes } from './AppRoutes';
import { renderWithQuery } from './test/renderWithQuery';

const user: Account = {
  id: 'visitor', email: 'alex@example.test', displayName: 'Alex Test', roles: ['user'],
  createdAt: '2026-01-01', emailConfirmed: true, hasPassword: true, externalLogins: [],
};
const moderator: Account = { ...user, id: 'moderator', roles: ['moderator'] };
const createdAt = '2026-12-11T12:00:00Z';

function renderRoute(path: string, account: Account | null, responses: Record<string, unknown> = {}) {
  const fetcher = vi.fn(async (url: string) => {
    if (url === '/api/me') return account ? Response.json(account) : new Response(null, { status: 401 });
    if (Object.hasOwn(responses, url)) return Response.json(responses[url]);
    if (url === '/api/me/notifications?page=1') return Response.json({ items: [], unread: 0, hasMore: false });
    throw new Error(`Unexpected request for ${url}`);
  });
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<AppRoutes />, path);
  return fetcher;
}

it('shows a 404 with a way back to the map for an unknown route', async () => {
  const fetcher = renderRoute('/okand-sida', null);

  expect(await screen.findByRole('heading', { name: 'Sidan hittades inte' })).toBeVisible();
  expect(screen.getByText('404')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Tillbaka till kartan' })).toHaveAttribute('href', '/');
  expect(fetcher).not.toHaveBeenCalled();
});

it('plans a round from favorites and updates the walking link when stops move', async () => {
  const first = { id: 'first', name: 'Ängens lekplats', kind: 'playground', lat: 58.31, lon: 12.32 };
  const second = { id: 'second', name: 'Plaskdammen', kind: 'splash_pad', lat: 58.38, lon: 12.33 };
  renderRoute('/favoriter', user, { '/api/me/favorites': [first, second] });

  try {
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Ta med Ängens lekplats i rundan' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Ta med Plaskdammen i rundan' }));
    fireEvent.click(screen.getByRole('link', { name: 'Lekplatsrunda' }));

    const directions = await screen.findByRole('link', { name: 'Öppna i Google Maps' });
    expect(new URL((directions as HTMLAnchorElement).href).searchParams.get('origin')).toBe('58.31,12.32');
    fireEvent.click(screen.getByRole('button', { name: 'Flytta upp Plaskdammen' }));
    expect(new URL((directions as HTMLAnchorElement).href).searchParams.get('origin')).toBe('58.38,12.33');
    expect(JSON.parse(localStorage.getItem('lekplatskartan:round')!)).toMatchObject([{ id: 'second' }, { id: 'first' }]);
    fireEvent.click(screen.getByRole('button', { name: 'Ta bort Ängens lekplats' }));
    expect(screen.getByRole('button', { name: 'Öppna i Google Maps' })).toBeDisabled();
  } finally {
    localStorage.removeItem('lekplatskartan:round');
  }
});

it('renders the public reporting form and contact point at /rapportera', async () => {
  renderRoute('/rapportera', null, { '/api/reports/contact': { email: 'reports@example.test' } });

  expect(await screen.findByRole('heading', { name: 'Rapportera innehåll' })).toBeVisible();
  expect(await screen.findByText('reports@example.test')).toBeVisible();
  expect(await screen.findByLabelText('Länk till innehållet')).toBeRequired();
  expect(screen.getByRole('checkbox', { name: 'Jag intygar i god tro att uppgifterna är korrekta' })).toBeRequired();
});

it('renders notifications and the unread count for a signed-in user at /notiser', async () => {
  renderRoute('/notiser', user, {
    '/api/me/notifications?page=1': {
      unread: 1, hasMore: false, items: [{ id: 'notice', title: 'Ditt innehåll har dolts', body: 'En motivering.', readAt: null, createdAt }],
    },
  });

  expect(await screen.findByRole('heading', { name: 'Notiser' })).toBeVisible();
  expect(await screen.findByRole('heading', { name: 'Ditt innehåll har dolts' })).toBeVisible();
  expect(screen.getByRole('button', { name: 'Markera som läst' })).toBeVisible();
  expect(within(screen.getByRole('contentinfo')).getByRole('link', { name: 'Rapportera innehåll' }))
    .toHaveAttribute('href', '/rapportera');
  fireEvent.click(screen.getByLabelText('Kontomeny för Alex Test'));
  expect(screen.getByRole('link', { name: 'Notiser, 1 olästa' })).toHaveAttribute('href', '/notiser');
  expect(screen.queryByRole('link', { name: 'Moderering' })).toBeNull();
});

it('requires sign-in at /notiser before requesting notifications', async () => {
  const fetcher = renderRoute('/notiser', null);

  expect(await screen.findAllByRole('link', { name: 'Logga in' })).toHaveLength(2);
  expect(within(screen.getByRole('main')).getByRole('link', { name: 'Logga in' }))
    .toHaveAttribute('href', '/logga-in?returnUrl=%2Fnotiser');
  expect(fetcher.mock.calls.map(([url]) => url)).toEqual(['/api/me']);
});

it('lists the signed-in user’s submissions and suggestions at /mina-bidrag', async () => {
  renderRoute('/mina-bidrag', user, {
    '/api/me/contributions': {
      places: [{ id: 'submission', name: 'Nya lekplatsen', status: 'pending' }],
      suggestions: [{ id: 'suggestion', name: 'Plaskdammen', kind: 'name', status: 'accepted' }],
    },
  });

  expect(await screen.findByRole('heading', { name: 'Mina bidrag' })).toBeVisible();
  const submission = await screen.findByRole('heading', { name: 'Nya lekplatsen' });
  const suggestion = await screen.findByRole('heading', { name: 'Plaskdammen' });
  expect(within(submission.closest('li')!).getByText('Väntar på granskning')).toBeVisible();
  expect(within(suggestion.closest('li')!).getByText('Godkänd')).toBeVisible();
});

it('renders the unified queue at /moderering and navigates to the audit log', async () => {
  renderRoute('/moderering', moderator, {
    '/api/moderation/queue?status=open&page=1': {
      items: [{ id: 'place', type: 'place', status: 'pending', title: 'Nya lekplatsen', createdAt, reportCount: 0, reports: [] }],
      hasMore: false,
    },
    '/api/moderation/actions?page=1': {
      items: [{ id: 'entry', targetType: 'place', targetId: 'place', action: 'approve', actorId: moderator.id, reason: 'Platsen har granskats.', createdAt }],
      hasMore: false,
    },
  });

  expect(await screen.findByRole('heading', { name: 'Nya lekplatsen' })).toBeVisible();
  fireEvent.click(screen.getByLabelText('Kontomeny för Alex Test'));
  expect(screen.getByRole('link', { name: 'Moderering' })).toHaveAttribute('href', '/moderering');
  fireEvent.click(screen.getByRole('link', { name: 'Logg' }));
  expect(await screen.findByText('Platsen har granskats.')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Logg' })).toHaveAttribute('aria-current', 'page');
});

it('renders photo moderation at /moderering/foton with links to the other moderation views', async () => {
  renderRoute('/moderering/foton', moderator, { '/api/moderation/photos?status=pending': [] });

  expect(await screen.findByRole('heading', { name: 'Fotogranskning' })).toBeVisible();
  expect(await screen.findByText('Inga foton att granska.')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Foton' })).toHaveAttribute('aria-current', 'page');
  expect(screen.getByRole('link', { name: 'Kö' })).toHaveAttribute('href', '/moderering');
  expect(screen.getByRole('link', { name: 'Logg' })).toHaveAttribute('href', '/moderering/logg');
});

it.each(['/moderering', '/moderering/logg', '/moderering/foton'])('denies access to %s for a regular user', async path => {
  const fetcher = renderRoute(path, user);

  expect(await screen.findByText(/Du har inte behörighet/)).toBeVisible();
  expect(fetcher.mock.calls.every(([url]) => !url.startsWith('/api/moderation/'))).toBe(true);
});
