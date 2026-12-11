import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { Kind } from '../places';
import { api, ApiError } from './api';

export interface Account {
  id: string;
  email: string;
  displayName: string;
  roles: ('user' | 'moderator' | 'admin')[];
  createdAt: string;
  emailConfirmed: boolean;
  hasPassword: boolean;
  externalLogins: { provider: string; name: string }[];
}

export function canModerate(user: Account) {
  return user.roles.includes('moderator') || user.roles.includes('admin');
}

export interface Favorite {
  url?: string;
  id: string;
  slug: string;
  name: string;
  kind: Kind;
  municipality: string | null;
  municipalityCode: string;
  lat: number;
  lon: number;
  createdAt: string;
}

const accountKey = ['account'] as const;
export const favoritesKey = (userId: string | undefined) => ['favorites', userId] as const;

export function useAuth() {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: accountKey,
    queryFn: async ({ signal }) => {
      try {
        return await api<Account>('/api/me', { signal });
      } catch (error) {
        if (error instanceof ApiError && error.status === 401) return null;
        throw error;
      }
    },
    staleTime: 30_000,
    retry: false,
  });
  async function setUser(user: Account | null) {
    const queryUserId = query.data?.id;
    await queryClient.cancelQueries({ queryKey: accountKey });
    queryClient.setQueryData(accountKey, user);
    if (!user || query.data?.id !== user.id) {
      queryClient.removeQueries({ queryKey: ['favorites'] });
      queryClient.removeQueries({ queryKey: ['photos'] });
      queryClient.removeQueries({ queryKey: ['my-photos'] });
      queryClient.removeQueries({ queryKey: ['photo-moderation'] });
      queryClient.removeQueries({ queryKey: ['notifications'] });
      queryClient.removeQueries({ queryKey: ['moderation-queue'] });
      queryClient.removeQueries({ queryKey: ['moderation-actions'] });
      queryClient.removeQueries({ queryKey: ['place'], predicate: query => query.queryKey[3] === queryUserId });
    }
  }
  return { user: query.data, isPending: query.isPending, isError: query.isError, setUser };
}

export function useProviders() {
  return useQuery({
    queryKey: ['auth-providers'],
    queryFn: ({ signal }) => api<{ google: boolean }>('/api/auth/providers', { signal }),
    staleTime: 60_000,
    retry: false,
  });
}

export function useFavorites(userId: string | undefined) {
  return useQuery({
    queryKey: favoritesKey(userId),
    queryFn: ({ signal }) => api<Favorite[]>('/api/me/favorites', { signal }),
    enabled: Boolean(userId),
    staleTime: 30_000,
    retry: false,
  });
}
