import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { readRecentPlaces } from './recentPlaces';

export function RecentPlaces() {
  const { t } = useTranslation();
  const [places] = useState(readRecentPlaces);
  return <section className="recent-places">
    <h3>{t('pwa.recent')}</h3>
    {places.length ? <ul>
      {places.map(place => <li key={place.id}><Link to={place.path}>{place.name}</Link></li>)}
    </ul> : <p>{t('pwa.recentEmpty')}</p>}
  </section>;
}
