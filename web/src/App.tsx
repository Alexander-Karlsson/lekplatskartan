import { useTranslation } from 'react-i18next';
import { PlacesPanel } from './components/PlacesPanel';
import { MapView } from './map/MapView';
import type { LngLatBoundsLike } from 'maplibre-gl';

const pilotBounds: LngLatBoundsLike = [[12.10, 58.20], [12.50, 58.46]];

export function App() {
  const { t } = useTranslation();

  return (
    <div className="app">
      <header className="app-bar">
        <h1>{t('title')}</h1>
        <input type="search" aria-label={t('search')} placeholder={t('search')} disabled />
      </header>
      <main className="workspace">
        <MapView initialBounds={pilotBounds} />
        <PlacesPanel />
      </main>
    </div>
  );
}
