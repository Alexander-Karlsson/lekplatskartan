import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { PropsWithChildren, Ref } from 'react';
import Map from 'react-map-gl/maplibre';
import { expect, it, vi } from 'vitest';
import { App } from './App';
import { renderWithQuery } from './test/renderWithQuery';

const camera = vi.hoisted(() => ({ zoomIn: vi.fn(), zoomOut: vi.fn(), resetNorth: vi.fn() }));

vi.mock('maplibre-gl', () => ({ addProtocol: vi.fn(), setWorkerUrl: vi.fn() }));
vi.mock('react-map-gl/maplibre', async () => {
  const { useImperativeHandle } = await import('react');
  return {
    default: vi.fn(({ children, ref }: PropsWithChildren<{ ref: Ref<typeof camera> }>) => {
      useImperativeHandle(ref, () => camera);
      return <div>{children}</div>;
    }),
    Source: ({ children }: PropsWithChildren) => <>{children}</>,
    Layer: () => null,
    AttributionControl: ({ customAttribution }: { customAttribution: string[] }) => (
      <div dangerouslySetInnerHTML={{ __html: customAttribution.join(' · ') }} />
    ),
  };
});

it('renders a Swedish app bar, empty places panel and visible map attribution', async () => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => url === '/api/me' ? new Response(null, { status: 401 })
    : url === '/api/municipalities' ? Response.json([])
      : Response.json({ type: 'FeatureCollection', features: [], truncated: false })));
  renderWithQuery(<App />);

  const header = screen.getByRole('banner');
  expect(within(header).getByRole('heading', { name: 'Lekplatskartan' })).toBeVisible();
  expect(within(header).getByRole('searchbox', { name: 'Sök lekplats eller ort – kommer snart' })).toBeDisabled();
  expect(await screen.findByText('Inga lekplatser i kartvyn')).toBeVisible();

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

it('sorts visible places by distance to the map centre and applies filter chips', async () => {
  const fetcher = vi.fn(async (url: string) => {
    if (url === '/api/me') return new Response(null, { status: 401 });
    if (url === '/health') return new Response();
    if (url === '/api/municipalities') return Response.json([{ code: '1488', name: 'Trollhättan' }]);
    return Response.json({
      type: 'FeatureCollection', truncated: false, features: [
        feature('far', 'Längre bort', 12.45, 58.35),
        feature('near', 'Nära centrum', 12.3, 58.33),
      ],
    });
  });
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<App />);
  const list = await screen.findByRole('list');
  await within(list).findByRole('button', { name: /Nära centrum.*Trollhättan/ });
  expect(within(list).getAllByRole('button').map(button => button.textContent)).toEqual([
    'Nära centrumLekplats · Trollhättan', 'Längre bortLekplats · Trollhättan',
  ]);

  fireEvent.click(screen.getByRole('button', { name: 'Innelek' }));
  fireEvent.click(screen.getByRole('button', { name: 'Belysning (OSM)' }));
  await waitFor(() => {
    const urls = fetcher.mock.calls.map(([url]) => String(url));
    expect(urls.some(url => url.includes('kinds=indoor_play') && url.includes('facts=lit'))).toBe(true);
  });
});

it('requests geolocation on press and displays nearby results and distances', async () => {
  const locate = vi.fn((success: PositionCallback) => success({
    coords: { longitude: 12.22, latitude: 58.31 } as GeolocationCoordinates, timestamp: 0, toJSON: () => ({}),
  }));
  vi.stubGlobal('navigator', { geolocation: { getCurrentPosition: locate } });
  const fetcher = vi.fn(async (url: string) => url === '/api/me' ? new Response(null, { status: 401 })
    : url === '/api/municipalities' ? Response.json([])
    : url.startsWith('/api/places/nearby')
    ? Response.json([{ ...feature('near', 'Lek i närheten', 12.22, 58.31).properties, lon: 12.22, lat: 58.31, distanceMeters: 12.5 }])
    : Response.json({ type: 'FeatureCollection', features: [], truncated: false }));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<App />);
  expect(locate).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Nära mig' }));
  expect(await screen.findByRole('button', { name: /Lek i närheten.*13 m/ })).toBeVisible();
  expect(fetcher.mock.calls.map(([url]) => url)).toContain('/api/places/nearby?lat=58.31&lon=12.22');
});

it('displays a location denial and leaves the map list available', async () => {
  const locate = vi.fn((_success: PositionCallback, failure: PositionErrorCallback) =>
    failure({ code: 1 } as GeolocationPositionError));
  vi.stubGlobal('navigator', { geolocation: { getCurrentPosition: locate } });
  const fetcher = vi.fn(async (url: string) => url === '/api/me' ? new Response(null, { status: 401 })
    : url === '/api/municipalities' ? Response.json([])
    : Response.json(url.startsWith('/api/places') ? { type: 'FeatureCollection', features: [], truncated: false } : {}));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<App />);
  fireEvent.click(screen.getByRole('button', { name: 'Visa min position' }));
  expect(screen.getByRole('alert')).toHaveTextContent('Platsåtkomst nekades');
  expect(await screen.findByText('Inga lekplatser i kartvyn')).toBeVisible();
  expect(fetcher.mock.calls.some(([url]) => url.includes('/nearby'))).toBe(false);
});

it('routes custom zoom and compass buttons to the map camera', async () => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url === '/api/me') return new Response(null, { status: 401 });
    return Response.json(url.startsWith('/api/places') ? { features: [], truncated: false } : []);
  }));
  renderWithQuery(<App />);
  const controls = screen.getByRole('group', { name: 'Kartverktyg' });
  fireEvent.click(within(controls).getByRole('button', { name: 'Zooma in' }));
  fireEvent.click(within(controls).getByRole('button', { name: 'Zooma ut' }));
  expect(camera.zoomIn).toHaveBeenCalledOnce();
  expect(camera.zoomOut).toHaveBeenCalledOnce();
  expect(within(controls).queryByRole('button', { name: 'Vänd kartan mot norr' })).toBeNull();

  const mapProps = vi.mocked(Map).mock.lastCall?.[0];
  act(() => mapProps?.onRotate?.({ viewState: { bearing: 25 } } as Parameters<NonNullable<typeof mapProps.onRotate>>[0]));
  fireEvent.click(within(controls).getByRole('button', { name: 'Vänd kartan mot norr' }));
  expect(camera.resetNorth).toHaveBeenCalledOnce();
  await screen.findByText('Inga lekplatser i kartvyn');
});

function feature(id: string, name: string, lon: number, lat: number) {
  return {
    type: 'Feature', id, geometry: { type: 'Point', coordinates: [lon, lat] },
    properties: { id, slug: id, name, kind: 'playground', municipalityCode: '1488', source: 'osm' },
  };
}
