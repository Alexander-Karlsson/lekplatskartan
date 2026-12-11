import { ArrowLeft, LocateFixed, Map as MapIcon } from 'lucide-react';
import { ViewTransition, useEffect, useRef, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { RatingSummary } from '../community/RatingSummary';
import { distanceTo, type MunicipalitySummary, type PlaceFeature, type Position } from '../places';
import { ApiStatus } from './ApiStatus';
import { PlaceIcon } from './PlaceIcon';
import { SheetHandle } from './SheetHandle';
import type { SheetSnap } from './sheetSnap';

interface PanelProps {
  places?: PlaceFeature[];
  centre?: Position;
  distances?: Map<string, number>;
  municipalities?: MunicipalitySummary[];
  truncated?: boolean;
  status?: 'pending' | 'error' | 'success';
  onSelect?: (place: PlaceFeature) => void;
  onClose?: () => void;
  onLocate?: () => void;
  onResetLocation?: () => void;
  onClearFilters?: () => void;
  onZoomOut?: () => void;
  locationStatus?: 'pending' | 'denied' | 'unavailable';
  snap?: SheetSnap;
  onSnap?: (snap: SheetSnap) => void;
  detail?: ReactNode;
  savedPlaces?: ReactNode;
}

export function PlacesPanel({ places = [], centre, distances, municipalities, truncated, status = 'success',
  onSelect, onClose, onLocate, onResetLocation, onClearFilters, onZoomOut, locationStatus, snap = 'peek', onSnap, detail, savedPlaces }: PanelProps) {
  const { t } = useTranslation();
  const panel = useRef<HTMLElement>(null);
  const content = useRef<HTMLDivElement>(null);
  const back = useRef<HTMLButtonElement>(null);
  const nearby = useRef<HTMLButtonElement>(null);
  const restoringFocus = useRef(false);
  const returnId = useRef<string>(null);
  const rows = useRef(new Map<string, HTMLButtonElement>());
  const isDetail = Boolean(detail);
  const names = new Map(municipalities?.map(({ code, name }) => [code, name]));
  const sorted = centre && !distances ? [...places].sort((a, b) =>
    distanceTo(a.geometry.coordinates, centre) - distanceTo(b.geometry.coordinates, centre)) : places;

  useEffect(() => {
    if (content.current) content.current.scrollTop = 0;
    if (isDetail && returnId.current) back.current?.focus();
    if (!isDetail && (returnId.current || restoringFocus.current)) {
      const row = returnId.current ? rows.current.get(returnId.current) : undefined;
      (row && getComputedStyle(row).visibility === 'visible' ? row : nearby.current)?.focus();
      returnId.current = null;
      restoringFocus.current = false;
    }
  }, [isDetail]);

  return (
    <div className="places-frame">
      <section ref={panel} className="places-panel glass glass-strong" data-snap={snap} aria-labelledby="places-title">
        {onSnap && <SheetHandle panel={panel} snap={snap} setSnap={onSnap} />}
        <div className="panel-heading">
          {isDetail ? <>
            <h2 className="visually-hidden" id="places-title">{t('placeDetails')}</h2>
            <button type="button" ref={back} className="button button-quiet close-card"
              aria-label={t('closeDetails')} onClick={() => {
                restoringFocus.current = true;
                onClose?.();
              }}><ArrowLeft size={17} aria-hidden="true" />{t('backToPlaces')}</button>
          </> : <>
            <div className="panel-title">
              <h2 id="places-title">{t('places')}</h2>
              {!savedPlaces && <p className="result-count" role="status">{status === 'success'
                ? t(truncated ? 'countMore' : 'count', { count: places.length })
                : status === 'pending' ? t('loading') : ''}</p>}
            </div>
            {onLocate && <button ref={nearby} type="button" className="button button-soft nearby-button" onClick={onLocate}
              disabled={locationStatus === 'pending'}><LocateFixed size={17} aria-hidden="true" />{t('nearMe')}</button>}
          </>}
        </div>
        {locationStatus && <p className="panel-note location-note" role={locationStatus === 'pending' ? 'status' : 'alert'}>
          {t(`location.${locationStatus}`)}
        </p>}
        <ViewTransition default="none" update={{ default: 'none', 'place-panel': 'place-panel-fade' }}>
          <div id="places-content" ref={content} className="panel-scroll">
            {isDetail ? <div className="panel-content place-detail">{detail}</div> : savedPlaces
              ? <div className="panel-content">{savedPlaces}</div> :
              <div className="panel-content">
                {onResetLocation && <button type="button" className="button button-quiet" onClick={onResetLocation}>
                  <MapIcon size={16} aria-hidden="true" />{t('inView')}
                </button>}
                {truncated && status === 'success' && <p className="panel-note">{t('zoomForMore')}</p>}
                {status === 'error' && <p className="panel-note" role="alert">{t('error')}</p>}
                {status === 'success' && (places.length === 0
                  ? <div className="empty-state">
                    <PlaceIcon kind="playground" />
                    <div className="empty-state-content">
                      <p>{t(onClearFilters ? 'filterEmpty' : distances ? 'nearbyEmpty' : 'empty')}</p>
                      {onClearFilters
                        ? <button className="button button-soft" type="button" onClick={onClearFilters}>{t('filterEmptyAction')}</button>
                        : !distances && onZoomOut && <button className="button button-soft" type="button" onClick={onZoomOut}>
                          {t('broadenMap')}
                        </button>}
                    </div>
                  </div>
                  : <ul className="place-list">
                    {sorted.slice(0, 50).map(place => {
                      const { id, name, kind, municipalityCode } = place.properties;
                      const distance = distances?.get(id);
                      return <li key={id}><button type="button" className="place-button"
                        ref={element => { if (element) rows.current.set(id, element); else rows.current.delete(id); }}
                        onClick={() => { returnId.current = id; onSelect?.(place); }}>
                        <PlaceIcon kind={kind} />
                        <span className="place-copy">
                          <strong>{name}</strong>
                          <span>{[t(`kinds.${kind}`), names.get(municipalityCode)].filter(Boolean).join(' · ')}</span>
                        </span>
                        <RatingSummary average={place.properties.rating_avg} count={place.properties.rating_count} />
                        {distance !== undefined && <span className="place-distance">{t('meters', { meters: Math.round(distance) })}</span>}
                      </button></li>;
                    })}
                  </ul>)}
                {municipalities?.some(municipality => municipality.slug) &&
                  <nav className="municipality-links" aria-label={t('community.browseMunicipalities')}>
                    {municipalities.filter(municipality => municipality.slug).map(municipality =>
                      <Link key={municipality.code} className="button button-quiet" to={`/lekplatser/${encodeURIComponent(municipality.slug)}`}>
                        {municipality.name}
                      </Link>)}
                  </nav>}
                <ApiStatus />
              </div>}
            <footer className="account-footer">
              <Link to="/runda">{t('round.title')}</Link>
              <Link to="/rapportera">{t('moderation.reportPage')}</Link>
            </footer>
          </div>
        </ViewTransition>
      </section>
    </div>
  );
}
