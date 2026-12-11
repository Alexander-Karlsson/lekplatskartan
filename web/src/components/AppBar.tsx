import { MapPin } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AccountNavigation } from '../accounts/AccountNavigation';

export function AppBar({ search }: { search?: ReactNode }) {
  const { t } = useTranslation();
  const mark = <span className="brand-mark"><MapPin size={19} aria-hidden="true" /></span>;

  return (
    <header className="app-bar glass glass-strong">
      {search
        ? <h1 className="brand">{mark}<span className="brand-name">{t('title')}</span></h1>
        : <Link className="brand" to="/">{mark}<span className="brand-name">{t('title')}</span></Link>}
      {search}
      <AccountNavigation />
    </header>
  );
}
