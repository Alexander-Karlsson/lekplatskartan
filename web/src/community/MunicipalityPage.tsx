import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { ApiError } from '../accounts/api';
import { AppBar } from '../components/AppBar';
import { PlaceIcon } from '../components/PlaceIcon';
import { useMunicipality, type Municipality } from './api';
import { RatingSummary } from './RatingSummary';
import { useDocumentTitle } from './useDocumentTitle';

export function MunicipalityPage() {
  const { kommun = '' } = useParams();
  const { pathname } = useLocation();
  const { t } = useTranslation();
  const result = useMunicipality(kommun);
  const municipality = result.data;
  const error = result.error instanceof ApiError && result.error.status === 404
    ? t('community.municipalityMissing') : t('community.municipalityError');
  const title = municipality ? t('community.municipalityTitle', { name: municipality.name }) : undefined;
  useDocumentTitle(title ?? (result.isError ? error : undefined), pathname);

  return <div className="municipality-page">
    <AppBar />
    <main className="municipality-main">
      <header className="glass glass-strong municipality-section">
        <Link className="button button-quiet" to="/">{t('account.toMap')}</Link>
        {result.isPending && <p role="status">{t('community.municipalityLoading')}</p>}
        {result.isError && <h1 role="alert">{error}</h1>}
        {municipality && <>
          <h1>{title}</h1>
          <p>{t('community.municipalityCount', { count: municipality.placeCount })}</p>
        </>}
      </header>
      {municipality && <div className="municipality-results">
        <MunicipalityList title={t('community.topRated')} empty={t('community.topRatedEmpty')} places={municipality.topRated} />
        <MunicipalityList title={t('community.recentlyReviewed')} empty={t('community.recentlyReviewedEmpty')} places={municipality.recentlyReviewed} />
        <MunicipalityList title={t('community.allPlaces')} empty={t('community.municipalityEmpty')} places={municipality.places} />
      </div>}
    </main>
  </div>;
}

function MunicipalityList({ title, empty, places }: { title: string; empty: string; places: Municipality['places'] }) {
  const { t } = useTranslation();
  return <section className="glass glass-strong municipality-section">
    <h2>{title}</h2>
    {places.length ? <ul className="place-list">
      {places.map(place => <li key={place.id}>
        <Link className="place-button" to={place.url}>
          <PlaceIcon kind={place.kind} />
          <span className="place-copy"><strong>{place.name}</strong><span>{t(`kinds.${place.kind}`)}</span></span>
          <RatingSummary average={place.ratingAvg} count={place.ratingCount} />
        </Link>
      </li>)}
    </ul> : <p className="panel-note">{empty}</p>}
  </section>;
}
