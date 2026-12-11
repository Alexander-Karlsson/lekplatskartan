import { useQuery, type QueryClient } from '@tanstack/react-query';
import { api, mutate } from '../accounts/api';
import type { Kind } from '../places';

export type VoteValue = 'yes' | 'no' | 'unknown';
export interface Consensus {
  yes: number;
  no: number;
  unknown: number;
  total: number;
  consensus: 'yes' | 'no' | 'mixed' | 'none';
}
export interface Tag {
  key: string;
  labelSv: string;
  group: string;
}
export interface TagRow extends Tag {
  osm: 'yes' | 'no' | null;
  users: Consensus;
}
export interface Rating {
  rating_avg: number | null;
  rating_count: number;
}
export type Age = '0_2' | '2_4' | '5_plus' | 'mixed';
export interface ReviewInput {
  rating: number;
  text: string;
  visitedOn: string | null;
  childAgeGroup: Age | null;
}
export interface Review extends ReviewInput {
  id: string;
  displayName: string;
  userId?: string | null;
  status: 'published' | 'hidden' | 'temporarily_hidden';
  createdAt: string;
  editedAt: string | null;
}
interface ReviewPage {
  items: Review[];
  hasMore: boolean;
}
interface MunicipalityPlace {
  id: string;
  name: string;
  kind: Kind;
  ratingAvg: number | null;
  ratingCount: number;
  url: string;
}
export interface Municipality {
  name: string;
  slug: string;
  placeCount: number;
  topRated: MunicipalityPlace[];
  recentlyReviewed: MunicipalityPlace[];
  places: MunicipalityPlace[];
}

export function useTags() {
  return useQuery({
    queryKey: ['tags'],
    queryFn: ({ signal }) => api<Tag[]>('/api/tags', { signal }),
    staleTime: 60 * 60 * 1000,
  });
}

function reviewsUrl(id: string) {
  return `/api/places/${encodeURIComponent(id)}/reviews`;
}

export function useReviews(id: string, page: number) {
  return useQuery({
    queryKey: ['reviews', id, page],
    queryFn: ({ signal }) => api<ReviewPage>(`${reviewsUrl(id)}?page=${page}`, { signal }),
  });
}

export function setVote(id: string, tag: string, vote: VoteValue | null) {
  const url = `/api/places/${encodeURIComponent(id)}/tag-votes/${encodeURIComponent(tag)}`;
  return vote ? mutate<Consensus>(url, 'PUT', { value: vote }) : mutate<Consensus>(url, 'DELETE');
}

export function saveReview(id: string, input: ReviewInput, reviewId?: string) {
  return reviewId
    ? mutate<Review>(`${reviewsUrl(id)}/${encodeURIComponent(reviewId)}`, 'PUT', input)
    : mutate<Review>(reviewsUrl(id), 'POST', input);
}

export function removeReview(id: string, reviewId: string) {
  return mutate(`${reviewsUrl(id)}/${encodeURIComponent(reviewId)}`, 'DELETE');
}

export function useMunicipality(slug: string) {
  return useQuery({
    queryKey: ['municipality', slug],
    queryFn: ({ signal }) => api<Municipality>(`/api/municipalities/${encodeURIComponent(slug)}`, { signal }),
    retry: false,
  });
}

export async function refreshContributions(client: QueryClient, id: string) {
  await Promise.all([
    client.invalidateQueries({ queryKey: ['place'] }),
    client.invalidateQueries({ queryKey: ['places'] }),
    client.invalidateQueries({ queryKey: ['nearby'] }),
    client.invalidateQueries({ queryKey: ['reviews', id] }),
    client.invalidateQueries({ queryKey: ['municipality'] }),
  ]);
}
