import { Bell, Heart, LogOut, Shield, UserRound } from 'lucide-react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Link, useLocation, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { notificationsQuery } from '../community/moderationApi';
import { canModerate, useAuth } from './auth';
import { mutate, withReturnUrl } from './api';
export function AccountNavigation() {
  const { t } = useTranslation();
  const { user, isPending, setUser } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const loginUrl = ['/', '/profil', '/favoriter', '/notiser', '/moderering', '/moderering/logg', '/moderering/foton', '/rapportera'].includes(location.pathname)
    || location.pathname.startsWith('/lekplats/')
    ? withReturnUrl('/logga-in', location.pathname + location.search) : '/logga-in';
  const { data: notifications } = useQuery(notificationsQuery(user?.id));
  const unread = notifications?.unread ?? 0;
  const unreadLabel = unread ? t('moderation.unread', { count: unread }) : undefined;
  const logout = useMutation({
    mutationFn: () => mutate('/api/auth/logout', 'POST'),
    onSuccess: async () => {
      await setUser(null);
      navigate('/', { replace: true });
    },
  });
  const initials = user?.displayName.split(/\s+/).slice(0, 2).map(word => Array.from(word)[0]?.toLocaleUpperCase('sv')).join('');

  if (!user && (isPending || location.pathname === '/logga-in')) return null;

  return <nav className="account-nav" aria-label={t('account.profile')}>
    {user ? <details className="account-menu" key={location.pathname} onKeyDown={event => {
      if (event.key === 'Escape' && event.currentTarget.open) {
        event.currentTarget.open = false;
        event.currentTarget.querySelector('summary')?.focus();
      }
    }}>
      <summary aria-label={t('account.accountMenu', { name: user.displayName })} title={unreadLabel}>
        {initials}
        {unread > 0 && <span className="notification-badge" aria-hidden="true">{unread}</span>}
      </summary>
      <div className="account-menu-links glass glass-strong">
        <Link to="/profil"><UserRound size={17} aria-hidden="true" />{t('account.profile')}</Link>
        <Link to="/favoriter"><Heart size={17} aria-hidden="true" />{t('account.favorites')}</Link>
        <Link to="/notiser" aria-label={unreadLabel && `${t('moderation.notifications')}, ${unreadLabel}`}>
          <Bell size={17} aria-hidden="true" />{t('moderation.notifications')}
          {unread > 0 && <span className="notification-badge" aria-hidden="true">{unread}</span>}
        </Link>
        {canModerate(user) && <Link to="/moderering"><Shield size={17} aria-hidden="true" />{t('moderation.title')}</Link>}
        <button type="button" disabled={logout.isPending} onClick={() => logout.mutate()}><LogOut size={17} aria-hidden="true" />{t('account.logout')}</button>
        {logout.isError && <p role="alert">{t('account.error')}</p>}
      </div>
    </details> : <Link className="account-button"
      to={loginUrl}><UserRound size={16} aria-hidden="true" />{t('account.login')}</Link>}
  </nav>;
}
