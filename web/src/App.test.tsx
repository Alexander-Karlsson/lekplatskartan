import { screen, within } from '@testing-library/react';
import type { PropsWithChildren } from 'react';
import Map from 'react-map-gl/maplibre';
import { expect, it, vi } from 'vitest';
import { App } from './App';
import { renderWithQuery } from './test/renderWithQuery';

vi.mock('maplibre-gl', () => ({ addProtocol: vi.fn(), setWorkerUrl: vi.fn() }));
vi.mock('react-map-gl/maplibre', () => ({
  default: vi.fn(({ children }: PropsWithChildren) => <div>{children}</div>),
  NavigationControl: () => null,
  GeolocateControl: () => null,
  AttributionControl: ({ customAttribution }: { customAttribution: string[] }) => (
    <div dangerouslySetInnerHTML={{ __html: customAttribution.join(' · ') }} />
  ),
}));

it('renders a Swedish app bar, empty places panel and visible map attribution', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response()));
  renderWithQuery(<App />);

  const header = screen.getByRole('banner');
  expect(within(header).getByRole('heading', { name: 'Lekplatskartan' })).toBeVisible();
  expect(within(header).getByRole('searchbox', { name: 'Sök lekplats eller ort – kommer snart' })).toBeDisabled();
  expect(screen.getByText('Inga lekplatser ännu – dataimporten kommer i nästa steg')).toBeVisible();

  const map = screen.getByRole('region', { name: 'Karta över Trollhättan och Vänersborg' });
  const osmCredit = within(map).getByRole('link', { name: '© OpenStreetMap contributors' });
  expect(osmCredit).toBeVisible();
  expect(osmCredit).toHaveAttribute('href', 'https://www.openstreetmap.org/copyright');
  expect(vi.mocked(Map).mock.lastCall?.[0].initialViewState).toMatchObject({
    bounds: [[12.10, 58.20], [12.50, 58.46]],
    fitBoundsOptions: { padding: expect.any(Object) },
  });
  expect(await screen.findByText('API:t är online')).toBeVisible();
});
