import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useOfflineAccount } from '../pwa/offlineAccount';
import { useOffline } from '../pwa/useOffline';
import { placeLink } from '../community/moderationApi';
import { RoundCheckbox } from '../round/RoundSelection';
import { AccountLayout, SignedIn } from './AccountLayout';
import { useFavorites } from './auth';

export function FavoritesPage() {
  const { t } = useTranslation();
  const offline = useOffline();
  const offlineAccount = useOfflineAccount();
  return <AccountLayout title={t('account.favorites')}>
    {offline
      ? offlineAccount ? <FavoriteList userId={offlineAccount} offline /> : <p>{t('pwa.favoritesUnavailable')}</p>
      : <SignedIn>{user => <FavoriteList userId={user.id} />}</SignedIn>}
    <div className="round-actions">
      <Link className="button button-soft" to="/runda">{t('round.title')}</Link>
      <Link className="button button-quiet" to="/">{t('account.toMap')}</Link>
    </div>
  </AccountLayout>;
}

function FavoriteList({ userId, offline }: { userId: string; offline?: boolean }) {
  const { t } = useTranslation();
  const favorites = useFavorites(userId);
  if (favorites.isPending) return <p role="status">{t('account.favoriteLoading')}</p>;
  if (favorites.isError && !favorites.data) return <p role="alert">
    {t(offline ? 'pwa.favoritesUnavailable' : 'account.error')}
  </p>;
  return favorites.data?.length ? <ul className="account-favorites">
    {favorites.data.map(place => <li key={place.id} className="account-favorite-row">
      <Link to={placeLink(place.url) ?? `/?${new URLSearchParams({ place: place.id })}`}>
        <strong>{place.name}</strong>
        <span>{[t(`kinds.${place.kind}`), place.municipality || place.municipalityCode].filter(Boolean).join(' · ')}</span>
      </Link>
      <RoundCheckbox place={place} />
    </li>)}
  </ul> : <div className="empty-state"><p>{t('account.favoriteEmpty')}</p></div>;
}
