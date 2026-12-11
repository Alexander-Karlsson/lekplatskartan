import { useMutation } from '@tanstack/react-query';
import { Link, useLocation, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useAuth } from './auth';
import { mutate, withReturnUrl } from './api';
import './accounts.css';

export function AccountNavigation() {
  const { t } = useTranslation();
  const { user, isPending, setUser } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const loginUrl = ['/', '/profil', '/favoriter'].includes(location.pathname)
    ? withReturnUrl('/logga-in', location.pathname + location.search) : '/logga-in';
  const logout = useMutation({
    mutationFn: () => mutate('/api/auth/logout', 'POST'),
    onSuccess: async () => {
      await setUser(null);
      navigate('/', { replace: true });
    },
  });
  const initials = user?.displayName.split(/\s+/).slice(0, 2).map(word => Array.from(word)[0]?.toLocaleUpperCase('sv')).join('');

  return <nav className="account-nav" aria-label={t('account.profile')}>
    {user ? <details className="account-menu" key={location.pathname}>
      <summary aria-label={t('account.accountMenu', { name: user.displayName })}>{initials}</summary>
      <div className="account-menu-links">
        <Link to="/profil">{t('account.profile')}</Link>
        <Link to="/favoriter">{t('account.favorites')}</Link>
        <button type="button" disabled={logout.isPending} onClick={() => logout.mutate()}>{t('account.logout')}</button>
        {logout.isError && <p role="alert">{t('account.error')}</p>}
      </div>
    </details> : !isPending && <Link className="account-button"
      to={loginUrl}>{t('account.login')}</Link>}
  </nav>;
}
