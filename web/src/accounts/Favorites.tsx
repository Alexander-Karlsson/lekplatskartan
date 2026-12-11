import { Heart } from 'lucide-react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import type { PlaceDetails } from '../places';
import { AccountLayout, SignedIn } from './AccountLayout';
import { mutate, withReturnUrl } from './api';
import { favoritesKey, useAuth, useFavorites, type Favorite } from './auth';

export function FavoritesPage() {
  const { t } = useTranslation();
  return <AccountLayout title={t('account.favorites')}>
    <SignedIn>{user => <FavoriteList userId={user.id} />}</SignedIn>
    <Link to="/">{t('account.toMap')}</Link>
  </AccountLayout>;
}

function FavoriteList({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const favorites = useFavorites(userId);
  if (favorites.isPending) return <p role="status">{t('account.favoriteLoading')}</p>;
  if (favorites.isError) return <p role="alert">{t('account.error')}</p>;
  return favorites.data.length ? <ul className="account-favorites">
    {favorites.data.map(place => <li key={place.id}>
      <Link to={place.url ?? `/?${new URLSearchParams({ place: place.id })}`}>
        <strong>{place.name}</strong>
        <span>{[t(`kinds.${place.kind}`), place.municipality || place.municipalityCode].filter(Boolean).join(' · ')}</span>
      </Link>
    </li>)}
  </ul> : <p>{t('account.favoriteEmpty')}</p>;
}

export function FavoriteAction({ place }: { place: PlaceDetails }) {
  const { t } = useTranslation();
  const location = useLocation();
  const { user, isPending, isError } = useAuth();
  if (isPending) return null;
  if (isError) return <p role="status">{t('account.error')}</p>;
  return user ? <FavoriteToggle key={`${user.id}/${place.id}`} place={place} userId={user.id} />
    : <Link className="button button-quiet favorite-login" to={withReturnUrl('/logga-in', location.pathname + location.search)}><Heart size={17} aria-hidden="true" />{t('account.favoriteLogin')}</Link>;
}

function FavoriteToggle({ place, userId }: { place: PlaceDetails; userId: string }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const favorites = useFavorites(userId);
  const key = favoritesKey(userId);
  const saved = favorites.data?.some(item => item.id === place.id) ?? false;
  const toggle = useMutation({
    mutationFn: (next: boolean) => mutate(`/api/me/favorites/${encodeURIComponent(place.id)}`, next ? 'PUT' : 'DELETE'),
    onMutate: async next => {
      await client.cancelQueries({ queryKey: key });
      const previous = client.getQueryData<Favorite[]>(key)?.find(item => item.id === place.id);
      client.setQueryData<Favorite[]>(key, current => {
        const rest = current?.filter(item => item.id !== place.id) ?? [];
        return next ? [{ ...place, municipality: place.municipalityName, createdAt: new Date().toISOString() }, ...rest] : rest;
      });
      return previous;
    },
    onError: (_error, _next, previous) => {
      client.setQueryData<Favorite[]>(key, current => {
        if (!current) return current;
        const rest = current.filter(item => item.id !== place.id);
        return previous ? [previous, ...rest] : rest;
      });
    },
    onSettled: () => client.invalidateQueries({ queryKey: key }),
  });

  return <div>
    <button type="button" className="button button-soft account-favorite-toggle" aria-pressed={saved}
      disabled={favorites.isPending || favorites.isError || toggle.isPending} onClick={() => toggle.mutate(!saved)}>
      <Heart size={17} fill={saved ? 'currentColor' : 'none'} aria-hidden="true" /> {t(saved ? 'account.unfavorite' : 'account.favorite')}
    </button>
    {(toggle.isError || favorites.isError) && <p role="alert">{t('account.favoriteError')}</p>}
  </div>;
}
