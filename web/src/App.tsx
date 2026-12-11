import { addTransitionType, startTransition, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router';
import { AppBar } from './components/AppBar';
import { FavoriteAction } from './accounts/Favorites';
import { useTranslation } from 'react-i18next';
import { PlaceCard } from './components/PlaceCard';
import { PlaceFilters, PlacesPanel } from './components/PlacesPanel';
import { MapView, type MapActions } from './map/MapView';
import { MapControls } from './map/MapControls';
import { useMediaQuery } from './useMediaQuery';
import type { SheetSnap } from './components/sheetSnap';
import { asFeature, emptyPlaces, useMunicipalities, useNearby, usePlace, usePlaces,
  type Bounds, type Filters, type PlaceFeature, type Position } from './places';

const pilotBounds: Bounds = [12.10, 58.20, 12.50, 58.46];

export function App() {
  const { t } = useTranslation();
  const [viewport, setViewport] = useState<{ bounds: Bounds; centre: Position }>({ bounds: pilotBounds, centre: [12.3, 58.33] });
  const [filters, setFilters] = useState<Filters>({ kinds: [], facts: [] });
  const [params, setParams] = useSearchParams();
  const selectedId = params.get('place') || undefined;
  const [focusId, setFocusId] = useState(selectedId);
  const [snap, setSnap] = useState<SheetSnap>(selectedId ? 'half' : 'peek');
  const mobile = useMediaQuery('(width < 900px)');
  const map = useRef<MapActions>(null);
  const [bearing, setBearing] = useState(0);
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
  const municipalities = useMunicipalities();
  const mapTarget = useMemo(() => detail.data && selectedId === focusId
    ? { position: [detail.data.lon, detail.data.lat] as Position, zoom: 16 } : target, [detail.data, focusId, selectedId, target]);
  const mapPlaces = places.data ?? emptyPlaces;
  const list = position ? nearby.data?.map(asFeature) : mapPlaces.features;
  const distances = position ? new Map(nearby.data?.map(place => [place.id, place.distanceMeters])) : undefined;

  function setSelectedId(id?: string, cameraTarget?: NonNullable<typeof target>) {
    startTransition(() => {
      if (id !== selectedId) addTransitionType('place-panel');
      setFocusId(undefined);
      if (id) setSnap('half');
      if (cameraTarget) setTarget(cameraTarget);
      setParams(id ? { place: id } : {}, { replace: true });
    });
  }

  function selectFromList(place: PlaceFeature) {
    const [lon, lat] = place.geometry.coordinates;
    setSelectedId(place.properties.id, { position: [lon, lat], zoom: 16 });
  }

  function locate() {
    if (mobile && (snap === 'peek' || selectedId)) setSnap('half');
    if (!navigator.geolocation) {
      setLocationStatus('unavailable');
      return;
    }
    setLocationStatus('pending');
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      const current: Position = [coords.longitude, coords.latitude];
      setPosition(current);
      setSelectedId(undefined, { position: current, zoom: 14 });
      setLocationStatus(undefined);
    }, error => setLocationStatus(error.code === 1 ? 'denied' : 'unavailable'), { timeout: 10000 });
  }

  return (
    <div className="app">
      <AppBar showSearch />
      <main className="workspace" data-snap={snap}>
        <MapView ref={map} initialBounds={pilotBounds} features={mapPlaces} selectedId={selectedId}
          mobile={mobile} target={mapTarget} onViewport={updateViewport} onSelect={setSelectedId} onRotate={setBearing} />
        <PlaceFilters filters={filters} onChange={setFilters} />
        <PlacesPanel places={list} centre={viewport.centre} distances={distances} municipalities={municipalities.data}
          truncated={!position && mapPlaces.truncated} status={position ? nearby.status : places.status}
          snap={snap} onSnap={mobile ? setSnap : undefined} onSelect={selectFromList} onClose={() => setSelectedId(undefined)}
          onLocate={locate} onResetLocation={position ? () => setPosition(null) : undefined} locationStatus={locationStatus}
          detail={selectedId && <>
            {detail.isPending && <p className="panel-note" role="status">{t('detailLoading')}</p>}
            {detail.isError && <p className="panel-note" role="alert">{t('detailError')}</p>}
            {detail.data && <PlaceCard place={detail.data} favoriteAction={<FavoriteAction place={detail.data} />} />}
          </>} />
        <MapControls onZoomIn={() => map.current?.zoomIn()} onZoomOut={() => map.current?.zoomOut()}
          onResetNorth={() => map.current?.resetNorth()} onLocate={locate} bearing={bearing}
          locating={locationStatus === 'pending'} />
      </main>
    </div>
  );
}
