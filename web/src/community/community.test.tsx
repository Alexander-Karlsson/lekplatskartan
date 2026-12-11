import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { Route, Routes } from 'react-router';
import { expect, it, vi } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import type { Municipality, Review, TagRow } from './api';
import { MunicipalityPage } from './MunicipalityPage';
import { PlaceReviews, ReviewForm } from './PlaceReviews';
import { TagVote } from './PlaceTags';

const placePath = '/lekplats/trollhattan/solglantan';
const tag: TagRow = {
  key: 'fenced', labelSv: 'Inhägnad', group: 'Faciliteter', osm: 'yes',
  users: { yes: 7, no: 1, unknown: 2, total: 10, consensus: 'yes' },
};

it('shows vote provenance and the yes-of-answered count, then prompts anonymous voters to sign in', () => {
  const fetcher = vi.fn();
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<ul><TagVote placeId="place-1" row={tag} signedIn={false} /></ul>, placePath + '?tags=fenced');
  expect(screen.getByText('Enligt OSM: Ja')).toBeVisible();
  expect(screen.getByText('Enligt användare: 7 av 8 bekräftar')).toBeVisible();
  expect(screen.getByRole('meter')).toHaveAttribute('max', '8');
  expect(screen.getByText('2 svarade vet inte')).toBeVisible();

  const votes = screen.getByRole('group', { name: 'Inhägnad' });
  fireEvent.click(within(votes).getByRole('button', { name: 'Ja' }));
  const login = screen.getByRole('link', { name: 'Logga in för att rösta' });
  const target = new URL(login.getAttribute('href')!, 'https://lekplatser.example.test');
  expect(target.pathname).toBe('/logga-in');
  expect(target.searchParams.get('returnUrl')).toBe(placePath + '?tags=fenced');
  expect(fetcher).not.toHaveBeenCalled();
});

it('sends a changed vote with the signed-in CSRF token', async () => {
  const fetcher = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(async url => url === '/api/auth/csrf'
    ? Response.json({ token: 'signed-in-token' }) : Response.json(tag.users));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<ul><TagVote placeId="place-1" row={tag} signedIn current="yes" /></ul>, placePath);
  const votes = screen.getByRole('group', { name: 'Inhägnad' });
  expect(within(votes).getByRole('button', { name: 'Ja' })).toHaveAttribute('aria-pressed', 'true');
  const no = within(votes).getByRole('button', { name: 'Nej' });
  fireEvent.click(no);

  await waitFor(() => expect(no).toBeEnabled());
  expect(fetcher.mock.calls.map(([url]) => url)).toEqual([
    '/api/auth/csrf', '/api/places/place-1/tag-votes/fenced',
  ]);
  const request = fetcher.mock.calls[1][1]!;
  expect(request).toMatchObject({ method: 'PUT', credentials: 'same-origin', body: JSON.stringify({ value: 'no' }) });
  expect(new Headers(request.headers).get('X-XSRF-TOKEN')).toBe('signed-in-token');
});

it('validates review text, rating and visit date before saving', () => {
  const onSave = vi.fn();
  renderWithQuery(<ReviewForm onSave={onSave} onCancel={vi.fn()} />);
  const submit = screen.getByRole('button', { name: 'Spara recension' });
  fireEvent.click(submit);
  expect(screen.getByRole('alert')).toHaveTextContent('Välj ett betyg.');
  expect(screen.getByRole('alert')).toHaveTextContent('Skriv en recension på 1–2 000 tecken.');
  expect(onSave).not.toHaveBeenCalled();

  const stars = within(screen.getByRole('group', { name: 'Betyg' }));
  expect(stars.getAllByRole('radio')).toHaveLength(5);
  const fourthStar = stars.getByRole('radio', { name: '4 stjärnor' });
  fourthStar.focus();
  expect(fourthStar).toHaveFocus();
  fireEvent.click(fourthStar);
  expect(fourthStar).toBeChecked();
  const text = screen.getByRole('textbox', { name: 'Din recension' });
  expect(text).toHaveAttribute('maxlength', '2000');
  fireEvent.change(text, { target: { value: '  Bra gungor  ' } });
  expect(screen.getByText('14 av 2 000 tecken')).toBeVisible();
  const visit = screen.getByLabelText('Besöksdatum');
  fireEvent.change(visit, { target: { value: '9999-12-31' } });
  fireEvent.click(submit);
  expect(visit).toHaveAttribute('aria-invalid', 'true');
  expect(onSave).not.toHaveBeenCalled();

  fireEvent.change(visit, { target: { value: '2024-06-08' } });
  fireEvent.change(screen.getByLabelText('Barnets ålder'), { target: { value: '2_4' } });
  fireEvent.click(submit);
  expect(onSave).toHaveBeenCalledExactlyOnceWith({
    rating: 4, text: 'Bra gungor', visitedOn: '2024-06-08', childAgeGroup: '2_4',
  });
});

it('renders published reviews and loads older entries when available', async () => {
  const first: Review = {
    id: 'review-1', displayName: 'Testförälder', rating: 4, text: 'Bra gungor',
    status: 'published', createdAt: '2024-06-09T12:00:00Z', editedAt: null, visitedOn: '2024-06-08', childAgeGroup: '2_4',
  };
  const fetcher = vi.fn(async (url: string) => url.endsWith('?page=1')
    ? Response.json({ items: [first], hasMore: true })
    : Response.json({ items: [{ ...first, id: 'review-2', text: 'Gott om skugga' }], hasMore: false }));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<PlaceReviews id="place-1" signedIn={false} />, placePath);

  expect(await screen.findByText('Bra gungor')).toBeVisible();
  expect(screen.getByText('Testförälder')).toBeVisible();
  expect(screen.getByRole('button', { name: 'Rapportera recension' })).toBeVisible();
  expect(screen.getByText('4 av 5')).toBeVisible();
  expect(screen.getByText('2–4 år')).toBeVisible();
  expect(screen.getByText(/Besökte platsen/)).toHaveAttribute('datetime', '2024-06-08');
  fireEvent.click(screen.getByRole('button', { name: 'Äldre recensioner' }));
  expect(await screen.findByText('Gott om skugga')).toBeVisible();
  expect(screen.getByRole('button', { name: 'Nyare recensioner' })).toBeVisible();
  expect(fetcher.mock.calls.map(([url]) => url)).toEqual([
    '/api/places/place-1/reviews?page=1', '/api/places/place-1/reviews?page=2',
  ]);
});

it('renders the municipality count, place links and ratings returned by the API', async () => {
  const rated = { id: 'place-1', name: 'Solgläntan', kind: 'playground' as const, ratingAvg: 4.5, ratingCount: 2, url: placePath };
  const recent = { ...rated, id: 'place-2', name: 'Plaskdammen', url: '/lekplats/trollhattan/plaskdammen' };
  const municipality: Municipality = {
    name: 'Trollhättan', slug: 'trollhattan', placeCount: 2, topRated: [rated],
    recentlyReviewed: [recent], places: [rated, recent],
  };
  const fetcher = vi.fn(async (url: string) => url === '/api/municipalities/trollhattan'
    ? Response.json(municipality) : new Response(null, { status: 401 }));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<Routes><Route path="/lekplatser/:kommun" element={<MunicipalityPage />} /></Routes>, '/lekplatser/trollhattan');

  expect(await screen.findByRole('heading', { name: 'Lekplatser i Trollhättan' })).toBeVisible();
  expect(screen.getByText('2 platser i kommunen')).toBeVisible();
  expect(document.title).toBe('Lekplatser i Trollhättan | Lekplatskartan');
  const section = (name: string) => within(screen.getByRole('heading', { name }).closest('section')!);
  expect(section('Högst betygsatta').getByRole('link', { name: /Solgläntan.*4,5 av 5, 2 recensioner/ }))
    .toHaveAttribute('href', placePath);
  expect(section('Senast recenserade').getByRole('link', { name: /Plaskdammen/ })).toHaveAttribute('href', recent.url);
  expect(section('Alla platser').getAllByRole('link')).toHaveLength(2);
  expect(fetcher).toHaveBeenCalledWith('/api/municipalities/trollhattan', expect.any(Object));
});
