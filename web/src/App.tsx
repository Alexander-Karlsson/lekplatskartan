import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router';
import { AccountNavigation } from './accounts/AccountNavigation';
import { FavoriteAction } from './accounts/Favorites';
import { useTranslation } from 'react-i18next';
import { PlaceCard } from './components/PlaceCard';
import { PlaceFilters, PlacesPanel } from './components/PlacesPanel';
import { MapView } from './map/MapView';
import { asFeature, emptyPlaces, useNearby, usePlace, usePlaces,
  type Bounds, type Filters, type PlaceFeature, type Position } from './places';

const pilotBounds: Bounds = [12.10, 58.20, 12.50, 58.46];

export function App() {
  const { t } = useTranslation();
  const [viewport, setViewport] = useState<{ bounds: Bounds; centre: Position }>({ bounds: pilotBounds, centre: [12.3, 58.33] });
  const [filters, setFilters] = useState<Filters>({ kinds: [], facts: [] });
  const [params, setParams] = useSearchParams();
  const selectedId = params.get('place') || undefined;
  const [focusId, setFocusId] = useState(selectedId);
  const [position, setPosition] = useState<Position | null>(null);
  const [target, setTarget] = useState<{ position: Position; zoom: number } | null>(null);
  const [locationStatus, setLocationStatus] = useState<'pending' | 'denied' | 'unavailable'>();
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);

  const updateViewport = useCallback((next: typeof viewport) => {
    clearTimeout(timer.current);
    timer.current = setTimeout(() => setViewport(next), 220);
  }, []);
  useEffect(() => () => clearTimeout(timer.current), []);

  const places = usePlaces(viewport.bounds, filters);
  const nearby = useNearby(position, filters);
  const detail = usePlace(selectedId);
  const mapTarget = useMemo(() => detail.data && selectedId === focusId
    ? { position: [detail.data.lon, detail.data.lat] as Position, zoom: 16 } : target, [detail.data, focusId, selectedId, target]);
  const mapPlaces = places.data ?? emptyPlaces;
  const list = position ? nearby.data?.map(asFeature) : mapPlaces.features;
  const distances = position ? new Map(nearby.data?.map(place => [place.id, place.distanceMeters])) : undefined;

  function setSelectedId(id?: string) {
    setFocusId(undefined);
    setParams(id ? { place: id } : {}, { replace: true });
  }

  function selectFromList(place: PlaceFeature) {
    setSelectedId(place.properties.id);
    const [lon, lat] = place.geometry.coordinates;
    setTarget({ position: [lon, lat], zoom: 16 });
  }

  function locate() {
    if (!navigator.geolocation) {
      setLocationStatus('unavailable');
      return;
    }
    setLocationStatus('pending');
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      const current: Position = [coords.longitude, coords.latitude];
      setPosition(current);
      setSelectedId(undefined);
      setTarget({ position: current, zoom: 14 });
      setLocationStatus(undefined);
    }, error => setLocationStatus(error.code === 1 ? 'denied' : 'unavailable'), { timeout: 10000 });
  }

  return (
    <div className="app">
      <header className="app-bar">
        <div className="brand">
          <span className="brand-mark" aria-hidden="true" />
          <h1>{t('title')}</h1>
        </div>
        <div className="search-field">
          <span className="search-icon" aria-hidden="true" />
          <input className="search" type="search" aria-label={t('search')} placeholder={t('search')} disabled />
        </div>
        <AccountNavigation />
      </header>
      <main className="workspace">
        <MapView initialBounds={pilotBounds} features={mapPlaces} selectedId={selectedId} target={mapTarget}
          onViewport={updateViewport} onSelect={setSelectedId} />
        <PlacesPanel places={list} centre={viewport.centre} distances={distances} truncated={!position && mapPlaces.truncated}
          status={position ? nearby.status : places.status} selectedId={selectedId} onSelect={selectFromList}>
          <div className="panel-actions">
            <button type="button" className="button button-primary" onClick={locate} disabled={locationStatus === 'pending'}>{t('nearMe')}</button>
            {position && <button type="button" className="button button-secondary" onClick={() => setPosition(null)}>{t('inView')}</button>}
          </div>
          {locationStatus && <p className="panel-note" role={locationStatus === 'pending' ? 'status' : 'alert'}>{t(`location.${locationStatus}`)}</p>}
          <PlaceFilters filters={filters} onChange={setFilters} />
          {selectedId && <div className="place-detail">
            <button type="button" className="button button-quiet close-card" onClick={() => setSelectedId(undefined)}>{t('closeDetails')}</button>
            {detail.isPending && <p className="panel-note" role="status">{t('detailLoading')}</p>}
            {detail.isError && <p className="panel-note" role="alert">{t('detailError')}</p>}
            {detail.data && <PlaceCard place={detail.data} favoriteAction={<FavoriteAction place={detail.data} />} />}
          </div>}
        </PlacesPanel>
      </main>
    </div>
  );
}
