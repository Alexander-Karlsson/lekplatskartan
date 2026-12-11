import type { PropsWithChildren } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { AppBar } from '../components/AppBar';
import { withReturnUrl } from './api';
import { useAuth, type Account } from './auth';

export function AccountLayout({ title, children }: PropsWithChildren<{ title: string }>) {
  const { t } = useTranslation();
  return <div className="account-page">
    <AppBar />
    <main className="account-main glass glass-strong">
      <h1>{title}</h1>
      {children}
    </main>
    <footer className="account-footer">
      <Link to="/integritet">{t('account.privacy')}</Link>
      <Link to="/villkor">{t('account.terms')}</Link>
      <Link to="/rapportera">{t('moderation.reportPage')}</Link>
    </footer>
  </div>;
}

export function SignedIn({ children }: { children: (user: Account) => React.ReactNode }) {
  const { t } = useTranslation();
  const { user, isPending, isError } = useAuth();
  const location = useLocation();
  if (isPending) return <p role="status">{t('account.accountLoading')}</p>;
  if (isError) return <p role="alert">{t('account.error')}</p>;
  return user ? children(user) : <>
    <p>{t('account.signInRequired')}</p>
    <Link to={withReturnUrl('/logga-in', location.pathname + location.search)}>{t('account.login')}</Link>
  </>;
}
