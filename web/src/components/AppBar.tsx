import { MapPin, Search } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AccountNavigation } from '../accounts/AccountNavigation';

export function AppBar({ showSearch = false }: { showSearch?: boolean }) {
  const { t } = useTranslation();
  const mark = <span className="brand-mark"><MapPin size={19} aria-hidden="true" /></span>;

  return (
    <header className="app-bar glass glass-strong">
      {showSearch
        ? <h1 className="brand">{mark}<span className="brand-name">{t('title')}</span></h1>
        : <Link className="brand" to="/">{mark}<span className="brand-name">{t('title')}</span></Link>}
      {showSearch && <div className="search-field">
        <Search size={16} aria-hidden="true" />
        <input className="search" type="search" aria-label={t('search')} placeholder={t('search')} disabled />
        <span className="search-hint" aria-hidden="true">
          {t('searchPrompt')} <small>{t('searchSoon')}</small>
        </span>
      </div>}
      <AccountNavigation />
    </header>
  );
}
