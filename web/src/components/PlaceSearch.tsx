import { useQuery } from '@tanstack/react-query';
import { Search } from 'lucide-react';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { api } from '../accounts/api';
import { placeLink } from '../community/moderationApi';
import '../styles/search.css';

type SearchHit = { id: string; slug: string; name: string; municipality?: string; url: string };

export function PlaceSearch({ disabled, onSelect }: { disabled?: boolean; onSelect?: (slug: string) => void }) {
  const { t } = useTranslation();
  const [value, setValue] = useState('');
  const [term, setTerm] = useState('');
  const input = useRef<HTMLInputElement>(null);
  const results = useQuery({
    queryKey: ['place-search', term],
    queryFn: ({ signal }) => api<SearchHit[]>(`/api/places/search?${new URLSearchParams({ q: term })}`, { signal }),
    enabled: !disabled && term.length >= 2,
  });
  const matches = results.data?.flatMap(hit => {
    const path = placeLink(hit.url);
    return path ? [{ ...hit, path }] : [];
  });

  function clearSearch() {
    setValue('');
    setTerm('');
    input.current?.focus();
  }

  return <div className="search-field place-search" onKeyDown={event => {
    if (event.key === 'Escape' && term) {
      event.preventDefault();
      clearSearch();
    }
  }}>
    <form className="place-search-form" role="search" onSubmit={event => {
      event.preventDefault();
      setTerm(value.trim());
    }}>
      <input ref={input} className="search" type="search" aria-label={t('search')} placeholder={t('search')}
        minLength={2} maxLength={120} required value={value} disabled={disabled}
        onChange={event => { setValue(event.target.value); setTerm(''); }} />
      <button className="button button-quiet" type="submit" aria-label={t('submitSearch')} disabled={disabled}>
        <Search size={17} aria-hidden="true" />
      </button>
    </form>
    {!disabled && term.length >= 2 && <div className="place-search-results glass glass-strong">
      {results.isPending && <p role="status">{t('loading')}</p>}
      {results.isError && <p role="alert">{t('error')}</p>}
      {matches?.length ? <ul>
        {matches.map(hit => <li key={hit.id}>
          <Link className="button button-quiet" to={hit.path} onClick={() => {
            onSelect?.(hit.slug);
            setValue('');
            setTerm('');
          }}>{[hit.name, hit.municipality].filter(Boolean).join(' · ')}</Link>
        </li>)}
      </ul> : results.isSuccess && <>
        <p role="status">{t('searchEmpty')}</p>
        <button className="button button-soft" type="button" onClick={clearSearch}>{t('searchClear')}</button>
      </>}
    </div>}
  </div>;
}
