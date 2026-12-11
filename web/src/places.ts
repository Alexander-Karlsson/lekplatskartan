import { useQuery } from '@tanstack/react-query';
import { api } from './accounts/api';
import type { TagRow, Review, Rating } from './community/api';
import type { Feature, FeatureCollection, Point } from 'geojson';

export type Bounds = [number, number, number, number];
export type Position = [number, number];
export type Kind = 'playground' | 'indoor_play' | 'splash_pad' | 'activity';
export type FactFilter = 'wheelchair' | 'lit';
export interface Filters { kinds: Kind[]; facts: FactFilter[]; tags?: string[]; minRating?: number }
export const noFilters: Filters = { kinds: [], facts: [] };

export function readFilters(params: URLSearchParams): Filters {
  const values = (key: string) => [...new Set((params.get(key) ?? '').split(',').map(value => value.trim()).filter(Boolean))];
  const rating = Number(params.get('minRating'));
  return {
    kinds: values('kinds').filter((kind): kind is Kind => ['playground', 'indoor_play', 'splash_pad', 'activity'].includes(kind)),
    facts: values('facts').filter((fact): fact is FactFilter => fact === 'wheelchair' || fact === 'lit'),
    tags: values('tags'),
    minRating: rating >= 1 && rating <= 5 ? rating : undefined,
  };
}
export interface Place extends Partial<Rating> {
  id: string;
  slug: string;
  name: string;
  kind: Kind;
  municipalityCode: string;
  municipalitySlug?: string;
  tagMatches?: Record<string, { osm: boolean; users: boolean }>;
  source: string;
}
export type PlaceFeature = Feature<Point, Place>;
export type PlaceCollection = FeatureCollection<Point, Place> & { truncated: boolean };
export type NearbyPlace = Place & { lat: number; lon: number; distanceMeters: number };
export interface FactGroup {
  source: string;
  sourceRef: string;
  license: string;
  attribution: string;
  importedAt: string;
  values: { key: string; value: string; importedAt: string }[];
}
export type PlaceDetails = Place & {
  description?: string | null;
  lat: number;
  lon: number;
  municipalityName: string | null;
  sourceLicense: string;
  sourceAttribution: string;
  directionsUrl: string;
  facts: FactGroup[];
  url?: string;
  tags?: TagRow[];
  myVotes?: Record<string, import('./community/api').VoteValue> | null;
  myReview?: Review | null;
};

export const emptyPlaces: PlaceCollection = { type: 'FeatureCollection', features: [], truncated: false };

export function filterParams(filters: Filters) {
  const params = new URLSearchParams();
  if (filters.kinds.length) params.set('kinds', [...filters.kinds].sort().join(','));
  if (filters.facts.length) params.set('facts', [...filters.facts].sort().join(','));
  if (filters.tags?.length) params.set('tags', [...filters.tags].sort().join(','));
  if (filters.minRating) params.set('minRating', String(filters.minRating));
  return params;
}

export function roundedBounds(bounds: Bounds) {
  // Round outward to keep all visible points and avoid zero-width boxes at high zoom.
  return bounds.map((value, i) => (i < 2 ? Math.floor(value * 10000) : Math.ceil(value * 10000)) / 10000).join(',');
}

async function get<T>(path: string, signal: AbortSignal): Promise<T> {
  const response = await fetch(path, { signal });
  if (!response.ok) throw new Error(String(response.status));
  return response.json();
}

export function usePlaces(bounds: Bounds, filters: Filters) {
  const params = filterParams(filters);
  params.set('bbox', roundedBounds(bounds));
  const query = params.toString();
  return useQuery({
    queryKey: ['places', query],
    queryFn: ({ signal }) => get<PlaceCollection>(`/api/places?${query}`, signal),
  });
}

export type MunicipalitySummary = { code: string; name: string; slug: string };

export function useMunicipalities() {
  return useQuery({
    queryKey: ['municipalities'],
    queryFn: ({ signal }) => get<MunicipalitySummary[]>('/api/municipalities', signal),
    staleTime: 60 * 60 * 1000,
  });
}

export function useNearby(position: Position | null, filters: Filters) {
  const params = filterParams(filters);
  if (position) {
    params.set('lat', String(position[1]));
    params.set('lon', String(position[0]));
  }
  const query = params.toString();
  return useQuery({
    queryKey: ['nearby', query],
    queryFn: ({ signal }) => get<NearbyPlace[]>(`/api/places/nearby?${query}`, signal),
    enabled: position !== null,
  });
}

export function placeUrl(place: Pick<Place, 'municipalitySlug' | 'slug'>) {
  return `/lekplats/${encodeURIComponent(place.municipalitySlug ?? 'okand')}/${encodeURIComponent(place.slug)}`;
}

export function usePlace(id: string | undefined, municipality: string | undefined, userId: string | undefined) {
  const suffix = municipality ? `?${new URLSearchParams({ municipality })}` : '';
  return useQuery({
    queryKey: ['place', id, municipality, userId],
    queryFn: ({ signal }) => api<PlaceDetails>(`/api/places/${encodeURIComponent(id!)}${suffix}`, { signal }),
    retry: false,
    networkMode: 'offlineFirst',
    enabled: id !== undefined,
  });
}

export function asFeature(place: NearbyPlace): PlaceFeature {
  return { type: 'Feature', id: place.id, properties: place, geometry: { type: 'Point', coordinates: [place.lon, place.lat] } };
}

export function distanceTo(coordinates: number[], centre: Position) {
  const radians = Math.PI / 180;
  const [lon, lat] = coordinates;
  return Math.sin((lat - centre[1]) * radians / 2) ** 2 +
    Math.cos(lat * radians) * Math.cos(centre[1] * radians) * Math.sin((lon - centre[0]) * radians / 2) ** 2;
}
