import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import type { Account } from '../accounts/auth';
import { uploadPhoto, type Photo } from './api';
import { ModeratorPhotos } from './ModeratorPhotos';
import { PhotoGallery } from './PhotoGallery';

vi.mock('./api', async importOriginal => ({
  ...await importOriginal<typeof import('./api')>(),
  uploadPhoto: vi.fn(),
}));

const location = '/lekplats/vanersborg/parken';
const galleryUrl = '/api/places/place-1/photos';
const approved: Photo = {
  id: 'public', placeId: 'place-1', placeName: 'Parken', status: 'approved', owned: false, blurhash: null, width: 1600, height: 900,
  thumbnailUrl: 'https://img.example.test/th.webp', mediumUrl: 'https://img.example.test/md.webp',
  imageUrl: 'https://img.example.test/lg.webp', rejectionReason: null,
};
const pending: Photo = {
  ...approved, id: 'pending', owned: true, status: 'pending', thumbnailUrl: null, mediumUrl: null, imageUrl: null,
};

beforeEach(() => {
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: { configurable: true, value: function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
      this.querySelector('button')?.focus();
    } },
    close: { configurable: true, value: function (this: HTMLDialogElement) {
      this.removeAttribute('open');
    } },
  });
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.mocked(uploadPhoto).mockReset();
});

it('shows public thumbnails and own statuses, and navigates the lightbox by keyboard', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => Response.json([
    approved, { ...approved, id: 'second', imageUrl: '/media/second.webp' }, pending,
    { ...pending, id: 'rejected', status: 'rejected', rejectionReason: 'Välj ett foto av utrustningen.' },
  ])));
  renderWithQuery(<PhotoGallery placeId="place-1" placeName="Parken" signedIn />, location);
  const first = await screen.findByRole('button', { name: 'Visa foto 1 av 2' });
  expect(screen.getAllByRole('button', { name: /^Visa foto/ })).toHaveLength(2);
  expect(screen.getByText('Väntar på granskning')).toBeVisible();
  expect(screen.getByText('Välj ett foto av utrustningen.')).toBeVisible();

  first.focus();
  fireEvent.click(first);
  const dialog = screen.getByRole('dialog', { name: 'Foton från Parken' });
  expect(within(dialog).getByRole('img')).toHaveAttribute('src', approved.imageUrl);
  fireEvent.keyDown(dialog, { key: 'ArrowRight' });
  expect(within(dialog).getByRole('img', { name: 'Foto 2 från Parken' })).toHaveAttribute('src', '/media/second.webp');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Stäng' }));
  expect(first).toHaveFocus();
});

it('prompts visitors to log in and returns them to the place', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => Response.json([])));
  renderWithQuery(<PhotoGallery placeId="place-1" placeName="Parken" signedIn={false} />, location);
  fireEvent.click(screen.getByRole('button', { name: 'Lägg till foto' }));
  const link = screen.getByRole('link', { name: 'Logga in' });
  expect(new URL(link.getAttribute('href')!, 'https://example.test').searchParams.get('returnUrl')).toBe(location);
});

it('checks photo MIME, bytes and terms, shows progress and displays pending status after upload', async () => {
  let uploaded = false;
  let finish: () => void = () => undefined;
  vi.stubGlobal('fetch', vi.fn(async (path: string) => Response.json(
    path === '/api/photos/limits' ? { maxBytes: 32 } : uploaded ? [pending] : [],
  )));
  const close = vi.fn();
  vi.stubGlobal('createImageBitmap', vi.fn(async () => ({ width: 10, height: 10, close })));
  HTMLCanvasElement.prototype.getContext = vi.fn(() => ({ drawImage: vi.fn() })) as never;
  vi.mocked(uploadPhoto).mockImplementation(async (_placeId, _file, _signal, progress) => {
    progress(42);
    await new Promise<void>(resolve => { finish = resolve; });
    uploaded = true;
  });
  renderWithQuery(<PhotoGallery placeId="place-1" placeName="Parken" signedIn />, location);
  fireEvent.click(screen.getByRole('button', { name: 'Lägg till foto' }));
  await screen.findByText(/max 32 B/);
  const picker = screen.getByLabelText(/Välj bild/);
  const submit = screen.getByRole('button', { name: 'Ladda upp foto' });
  fireEvent.change(picker, { target: { files: [new File(['fake'], 'test.svg', { type: 'image/svg+xml' })] } });
  expect(screen.getByRole('alert')).toHaveTextContent('Välj en JPEG-, PNG- eller WebP-bild.');
  fireEvent.change(picker, { target: { files: [new File([new Uint8Array(33)], 'big.png', { type: 'image/png' })] } });
  expect(screen.getByRole('alert')).toHaveTextContent('Bilden måste innehålla data');
  const actual = new File(['mock-contents'], 'parken.png', { type: 'image/png' });
  fireEvent.change(picker, { target: { files: [actual] } });
  expect(screen.getByRole('img', { name: 'Förhandsvisning av vald bild' }).tagName).toBe('CANVAS');
  expect(screen.queryByRole('img', { name: 'Förhandsvisning av vald bild' })).not.toHaveAttribute('src');
  expect(submit).toBeDisabled();
  fireEvent.click(screen.getByRole('checkbox', { name: /inga identifierbara personer/ }));
  fireEvent.submit(submit.closest('form')!);
  expect(screen.getByRole('progressbar')).toHaveValue(42);
  expect(uploadPhoto).toHaveBeenCalledWith('place-1', actual, expect.any(AbortSignal), expect.any(Function));
  finish();
  expect(await screen.findByText('Väntar på granskning')).toBeVisible();
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
});

it('reports a child photo with CSRF protection and removes it from the gallery', async () => {
  let reported = false;
  const fetcher = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/csrf') return Response.json({ token: 'csrf' });
    if (url === '/api/reports') {
      expect(init?.body).toBe(JSON.stringify({ targetType: 'photo', targetId: 'public', reason: 'visar_barn', text: 'Titta på fotot.', email: '', contentUrl: '', declaration: true }));
      expect(new Headers(init?.headers).get('X-XSRF-TOKEN')).toBe('csrf');
      reported = true;
      return new Response(null, { status: 204 });
    }
    expect(url).toBe(galleryUrl);
    return Response.json(reported ? [] : [approved]);
  });
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<PhotoGallery placeId="place-1" placeName="Parken" signedIn={false} />, location);
  fireEvent.click(await screen.findByRole('button', { name: /Visa foto/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Rapportera foto' }));
  const dialog = screen.getByRole('dialog', { name: 'Rapportera foto' });
  fireEvent.change(within(dialog).getByLabelText('Anledning'), { target: { value: 'visar_barn' } });
  fireEvent.change(within(dialog).getByLabelText('Beskriv problemet'), { target: { value: 'Titta på fotot.' } });
  fireEvent.click(within(dialog).getByLabelText('Jag intygar i god tro att uppgifterna är korrekta'));
  fireEvent.click(within(dialog).getByRole('button', { name: 'Skicka rapport' }));
  expect(await screen.findByText('Rapporten skickades. Fotot har dolts.')).toBeVisible();
  expect(screen.queryByRole('button', { name: /Visa foto/ })).not.toBeInTheDocument();
});

const account: Account = {
  id: 'moderator', email: 'mod@example.test', roles: ['moderator'], displayName: 'Granskare',
  emailConfirmed: true, hasPassword: true, createdAt: '2026-01-01', externalLogins: [],
};

it('uses private previews and calls moderator blur, approve and reject actions', async () => {
  let rows = [
    { id: 'e743ab9b-f9d6-4cf5-b2e1-7f055bf21714', placeName: 'Parken', faceDetected: true, previewUrl: '/api/moderation/photos/e743ab9b-f9d6-4cf5-b2e1-7f055bf21714/preview', flags: {}, reports: [] },
    { id: 'c1c33097-a40a-49e1-902f-879ed261d651', placeName: 'Dungen', faceDetected: null, previewUrl: '/api/moderation/photos/c1c33097-a40a-49e1-902f-879ed261d651/preview', flags: {}, reports: [] },
  ];
  const fetcher = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/me') return Response.json(account);
    if (url.startsWith('/api/me/notifications')) return Response.json({ items: [], unread: 0 });
    if (url === '/api/auth/csrf') return Response.json({ token: 'moderator-csrf' });
    if (url === '/api/moderation/photos?status=pending') return Response.json(rows);
    expect(new Headers(init?.headers).get('X-XSRF-TOKEN')).toBe('moderator-csrf');
    if (url.endsWith('blur')) rows[0] = { ...rows[0], flags: { blurred: true } };
    else rows = rows.filter(row => !url.includes(`/${row.id}/`));
    return new Response(null, { status: 204 });
  });
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<ModeratorPhotos />, '/moderering/foton');
  const first = (await screen.findByRole('heading', { name: 'Parken' })).closest('li')!;
  expect(within(first).getByText('Ansikte upptäckt')).toBeVisible();
  expect(first.querySelector('img')).toHaveAttribute('src', '/api/moderation/photos/e743ab9b-f9d6-4cf5-b2e1-7f055bf21714/preview');
  const reason = 'Innehållet har granskats.';
  function submitDecision() {
    const dialog = screen.getByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText('Motivering (minst 10 tecken)'), { target: { value: reason } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Spara beslut' }));
  }
  fireEvent.click(within(first).getByRole('button', { name: 'Gör ansikten oskarpa' }));
  submitDecision();
  await waitFor(() => expect(within(first).getByRole('button', { name: 'Gör ansikten oskarpa' })).toBeDisabled());
  expect(await screen.findByText(/Ansikten gjorda oskarpa/)).toBeVisible();
  fireEvent.click(within(first).getByRole('button', { name: 'Godkänn' }));
  submitDecision();
  expect(await screen.findByText('Fotot godkändes.')).toBeVisible();
  const second = screen.getByRole('heading', { name: 'Dungen' }).closest('li')!;
  fireEvent.click(within(second).getByRole('button', { name: 'Avvisa' }));
  submitDecision();
  expect(await screen.findByText('Fotot avvisades.')).toBeVisible();
  expect(fetcher.mock.calls.find(([url]) => url.endsWith('/reject'))?.[1]?.body).toBe(JSON.stringify({ reason, statementOfReasons: '' }));
});
