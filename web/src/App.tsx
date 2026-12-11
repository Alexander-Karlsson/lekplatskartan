import { addTransitionType, startTransition, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useMatch, useNavigate, useSearchParams } from 'react-router';
import { AppBar } from './components/AppBar';
import { ErrorPage } from './components/ErrorPage';
import { FavoriteAction } from './accounts/FavoriteAction';
import { useAuth } from './accounts/auth';
import { AddPlace, AddPlaceButton, coordinatePair } from './community/AddPlace';
import { PhotoDialog } from './photos/PhotoDialog';
import { ApiError, withReturnUrl } from './accounts/api';
import { PlaceFilters } from './community/PlaceFilters';
import { useDocumentTitle } from './community/useDocumentTitle';
import { useTranslation } from 'react-i18next';
import { PlaceCard } from './components/PlaceCard';
import { PlaceSearch } from './components/PlaceSearch';
import { PlacesPanel } from './components/PlacesPanel';
import { LazyMapView } from './map/LazyMapView';
import type { MapActions } from './map/MapView';
import { MapControls } from './map/MapControls';
import { RecentPlaces } from './pwa/RecentPlaces';
import { rememberPlace } from './pwa/recentPlaces';
import { useOffline } from './pwa/useOffline';
import { useMediaQuery } from './useMediaQuery';
import type { SheetSnap } from './components/sheetSnap';
import { asFeature, emptyPlaces, filterParams, noFilters, placeUrl, readFilters, useMunicipalities, useNearby, usePlace, usePlaces,
  type Bounds, type Filters, type PlaceFeature, type Position } from './places';

const pilotBounds: Bounds = [12.10, 58.20, 12.50, 58.46];

export function App() {
  const { t } = useTranslation();
  const [viewport, setViewport] = useState<{ bounds: Bounds; centre: Position }>({ bounds: pilotBounds, centre: [12.3, 58.33] });
  const route = useMatch('/lekplats/:kommun/:slug');
  const location = useLocation();
  const navigate = useNavigate();
  const offline = useOffline();
  const { user, isPending: authPending } = useAuth();
  const [params, setParams] = useSearchParams();
  const filters = readFilters(params);
  const hasFilters = filterParams(filters).size > 0;
  const selectedId = route?.params.slug || params.get('place') || undefined;
  const [focusId, setFocusId] = useState(selectedId);
  const [snap, setSnap] = useState<SheetSnap>(selectedId || offline ? 'half' : 'peek');
  const mobile = useMediaQuery('(width < 900px)');
  const map = useRef<MapActions>(null);
  const [bearing, setBearing] = useState(0);
  const [position, setPosition] = useState<Position | null>(null);
  const [target, setTarget] = useState<{ position: Position; zoom: number } | null>(null);
  const [locationStatus, setLocationStatus] = useState<'pending' | 'denied' | 'unavailable'>();
  const [addMode, setAddMode] = useState(false);
  const [addLogin, setAddLogin] = useState(false);
  const [draftLat, setDraftLat] = useState('');
  const [draftLon, setDraftLon] = useState('');
  const [draftLocationError, setDraftLocationError] = useState(false);
  const [draftTarget, setDraftTarget] = useState<{ position: Position; zoom: number } | null>(null);
  const addControl = useRef<HTMLDivElement>(null);
  const addSession = useRef(0);

  function pickPosition([x, y]: Position) {
    setDraftLon(x.toFixed(6));
    setDraftLat(y.toFixed(6));
  }

  function locateDraft() {
    setDraftLocationError(false);
    if (!navigator.geolocation) { setDraftLocationError(true); return; }
    const session = addSession.current;
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      if (session !== addSession.current) return;
      const point: Position = [coords.longitude, coords.latitude];
      pickPosition(point);
      setDraftTarget({ position: point, zoom: 16 });
    }, () => { if (session === addSession.current) setDraftLocationError(true); }, { timeout: 10000 });
  }

  function closeAdd() {
    addSession.current++;
    setAddMode(false);
    setDraftTarget(null);
    requestAnimationFrame(() => addControl.current?.querySelector('button')?.focus());
  }

  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);

  const updateViewport = useCallback((next: typeof viewport) => {
    clearTimeout(timer.current);
    timer.current = setTimeout(() => setViewport(next), 220);
  }, []);
  useEffect(() => () => clearTimeout(timer.current), []);

  const places = usePlaces(viewport.bounds, filters);
  const nearby = useNearby(position, filters);
  const detail = usePlace(selectedId, route?.params.kommun, user?.id);
  const municipality = route?.params.kommun;
  useEffect(() => {
    if (!selectedId || !detail.data) return;
    const path = municipality
      ? `/lekplats/${encodeURIComponent(municipality)}/${encodeURIComponent(selectedId)}`
      : `/?${new URLSearchParams({ place: selectedId })}`;
    rememberPlace({ id: detail.data.id, name: detail.data.name, path });
  }, [detail.data, municipality, selectedId]);
  const detailStatus = detail.error instanceof ApiError ? detail.error.status : undefined;
  const detailPageError = selectedId && !detail.data && (detailStatus === 404 ? 'place'
    : !offline && detailStatus !== undefined && detailStatus >= 500 ? 'server' : undefined);
  const title = detail.data
    ? [detail.data.name, detail.data.municipalityName].filter(Boolean).join(' · ')
    : detail.isError && !detailPageError ? t('detailError') : undefined;
  useDocumentTitle(title, location.pathname, !selectedId);
  const municipalities = useMunicipalities();
  const { lat, lon } = detail.data ?? {};
  const mapTarget = useMemo(() => lat != null && lon != null && selectedId === focusId
    ? { position: [lon, lat] as Position, zoom: 16 } : target, [lat, lon, focusId, selectedId, target]);
  const mapPlaces = places.data ?? emptyPlaces;
  const list = position ? nearby.data?.map(asFeature) : mapPlaces.features;
  const distances = position ? new Map(nearby.data?.map(place => [place.id, place.distanceMeters])) : undefined;

  function setFilters(next: Filters) {
    const updated = filterParams(next);
    const legacy = params.get('place');
    if (legacy) updated.set('place', legacy);
    setParams(updated, { replace: true });
  }

  function selectPlace(place?: PlaceFeature, cameraTarget?: NonNullable<typeof target>) {
    const properties = place?.properties;
    const updated = filterParams(filters);
    if (properties && !properties.municipalitySlug) updated.set('place', properties.id);
    const pathname = properties?.municipalitySlug ? placeUrl(properties) : '/';
    startTransition(() => {
      if (pathname !== location.pathname || updated.get('place') !== params.get('place')) addTransitionType('place-panel');
      setFocusId(undefined);
      if (place) setSnap('half');
      if (cameraTarget) setTarget(cameraTarget);
      navigate({ pathname, search: updated.toString() }, { replace: !place });
    });
  }

  function selectFromList(place: PlaceFeature) {
    const [lon, lat] = place.geometry.coordinates;
    selectPlace(place, { position: [lon, lat], zoom: 16 });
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
      selectPlace(undefined, { position: current, zoom: 14 });
      setLocationStatus(undefined);
    }, error => setLocationStatus(error.code === 1 ? 'denied' : 'unavailable'), { timeout: 10000 });
  }

  if (detailPageError) return <ErrorPage kind={detailPageError} />;

  return (
    <div className="app">
      <AppBar search={<PlaceSearch disabled={offline || addMode} onSelect={slug => {
        setFocusId(slug);
        setSnap('half');
      }} />} />
      <main className="workspace" data-snap={snap}>
        {offline ? <div className="map" aria-hidden="true" /> :
        <LazyMapView ref={map} initialBounds={pilotBounds} features={mapPlaces} selectedId={detail.data?.id ?? selectedId}
          mobile={mobile} target={addMode ? draftTarget : mapTarget}
          pick={addMode ? { position: coordinatePair(draftLon, draftLat), onPick: pickPosition } : undefined} onViewport={updateViewport} onSelect={id => {
            const place = mapPlaces.features.find(feature => feature.properties.id === id);
            if (place) selectPlace(place);
          }} onRotate={setBearing} />}
        {addMode ? <AddPlace lat={draftLat} lon={draftLon}
          onChange={(x, y) => { setDraftLon(x); setDraftLat(y); }} onLocate={locateDraft}
          locationError={draftLocationError} onClose={closeAdd} /> : <>
        {!offline && <div className="add-place-control" ref={addControl}><AddPlaceButton onClick={() => {
          if (!user) { setAddLogin(true); return; }
          setDraftLat('');
          setDraftLon('');
          setDraftLocationError(false);
          setAddMode(true);
        }} /></div>}
        {!offline && <PlaceFilters filters={filters} onChange={setFilters} />}
        <PlacesPanel places={list} centre={viewport.centre} distances={distances} municipalities={municipalities.data}
          truncated={!position && mapPlaces.truncated} status={position ? nearby.status : places.status}
          snap={snap} onSnap={mobile ? setSnap : undefined} onSelect={selectFromList} onClose={() => selectPlace()}
          onLocate={offline ? undefined : locate} onResetLocation={position ? () => setPosition(null) : undefined} locationStatus={locationStatus}
          onClearFilters={hasFilters ? () => setFilters(noFilters) : undefined} onZoomOut={() => map.current?.zoomOut()}
          savedPlaces={offline ? <RecentPlaces /> : undefined}
          detail={selectedId && <>
            {detail.isPending && <p className="panel-note" role="status">{t('detailLoading')}</p>}
            {detail.isError && <p className="panel-note" role="alert">{t('detailError')}</p>}
            {detail.data && <PlaceCard key={`${detail.data.id}/${user?.id ?? ''}`} place={detail.data} signedIn={Boolean(user)}
              authPending={authPending} favoriteAction={<FavoriteAction place={detail.data} />} />}
          </>} />
        {!offline && <MapControls onZoomIn={() => map.current?.zoomIn()} onZoomOut={() => map.current?.zoomOut()}
          onResetNorth={() => map.current?.resetNorth()} onLocate={locate} bearing={bearing}
          locating={locationStatus === 'pending'} />}
        </>}
        {addLogin && <PhotoDialog title={t('moderation.add')} onClose={() => setAddLogin(false)}>
          <p>{t('moderation.addLogin')}</p>
          <Link className="button moderation-primary"
            to={withReturnUrl('/logga-in', location.pathname + location.search)}>{t('account.login')}</Link>
        </PhotoDialog>}
      </main>
    </div>
  );
}
