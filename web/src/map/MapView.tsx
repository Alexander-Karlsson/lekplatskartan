import { addProtocol, setWorkerUrl, type GeoJSONSource, type Map as LibreMap } from 'maplibre-gl';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { Protocol } from 'pmtiles';
import { useEffect, useImperativeHandle, useRef, useState, type Ref } from 'react';
import Map, { AttributionControl, Marker, type MapRef } from 'react-map-gl/maplibre';
import { MapPin } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import 'maplibre-gl/dist/maplibre-gl.css';
import { selectMapStyle } from './mapStyle';
import { PlaceLayers } from './PlaceLayers';
import { useMediaQuery } from '../useMediaQuery';
import type { Bounds, PlaceCollection, Position } from '../places';

interface Viewport { bounds: Bounds; centre: Position }
interface MapViewProps {
  ref?: Ref<MapActions>;
  initialBounds: Bounds;
  mobile: boolean;
  features: PlaceCollection;
  selectedId?: string;
  target: { position: Position; zoom: number } | null;
  onViewport: (viewport: Viewport) => void;
  onSelect: (id: string) => void;
  pick?: { position: Position | null; onPick: (position: Position) => void };
  compact?: boolean;
  onRotate: (bearing: number) => void;
}

export interface MapActions {
  zoomIn: () => void;
  zoomOut: () => void;
  resetNorth: () => void;
}

setWorkerUrl(workerUrl);
const basemaps = {
  light: selectMapStyle(import.meta.env, 'light'),
  dark: selectMapStyle(import.meta.env, 'dark'),
};

if (basemaps.light.usesPmtiles) {
  const protocol = new Protocol();
  addProtocol('pmtiles', protocol.tile);
}

export function MapView({ ref, initialBounds, features, selectedId, target, mobile, onViewport, onSelect, onRotate, pick, compact }: MapViewProps) {
  const { t } = useTranslation();
  const [map, setMap] = useState<MapRef | null>(null);
  const [pointer, setPointer] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const theme = useMediaQuery('(prefers-color-scheme: dark)') ? 'dark' : 'light';
  const reducedMotion = useMediaQuery('(prefers-reduced-motion: reduce)');
  const basemap = basemaps[theme];
  const [initialBasemap] = useState(basemap);
  const [initialTarget] = useState(target);
  const appliedStyle = useRef(initialBasemap.style);
  const [west, south, east, north] = initialBounds;
  const initialViewState = initialTarget ? {
    longitude: initialTarget.position[0],
    latitude: initialTarget.position[1],
    zoom: initialTarget.zoom,
  } : {
    bounds: [[west, south], [east, north]] as [Position, Position],
    fitBoundsOptions: { padding: compact ? 24 : mobile
      ? { top: 150, right: 44, bottom: 166, left: 28 }
      : { top: 124, right: 72, bottom: 52, left: 420 } },
  };

  useImperativeHandle(ref, () => ({
    zoomIn: () => map?.zoomIn(reducedMotion ? { duration: 0 } : undefined),
    zoomOut: () => map?.zoomOut(reducedMotion ? { duration: 0 } : undefined),
    resetNorth: () => map?.resetNorth(reducedMotion ? { duration: 0 } : undefined),
  }), [map, reducedMotion]);

  useEffect(() => {
    if (!map || appliedStyle.current === basemap.style) return;
    appliedStyle.current = basemap.style;
    const instance = map.getMap();
    // Cancel a pending style so its load event cannot hold up the new theme's transform.
    if (!instance.isStyleLoaded()) instance.setStyle(null, { transformStyle: undefined });
    instance.setStyle(basemap.style, { transformStyle: basemap.transformStyle, diff: false });
  }, [basemap, map]);

  useEffect(() => {
    if (!target || !loaded || !map) return;
    const { clientHeight } = map.getContainer();
    const offset: Position = mobile ? [0, -Math.round(clientHeight * 0.16)] : [176, 12];
    const options = { center: target.position, zoom: target.zoom, offset };
    if (reducedMotion || target === initialTarget) map.easeTo({ ...options, duration: 0 });
    else map.flyTo(options);
  }, [target, initialTarget, loaded, map, mobile, reducedMotion]);

  function reportViewport(instance: LibreMap) {
    const bounds = instance.getBounds();
    const centre = instance.getCenter();
    let west = bounds.getWest();
    let east = bounds.getEast();
    const wraps = Math.floor((centre.lng + 180) / 360);
    west -= wraps * 360;
    east -= wraps * 360;
    if (west < -180 || east > 180) {
      west = -180;
      east = 180;
    }
    onViewport({
      bounds: [west, Math.max(-90, bounds.getSouth()), east, Math.min(90, bounds.getNorth())],
      centre: [centre.lng, centre.lat],
    });
  }

  return (
    <section className="map" aria-label={t('map')}>
      <div className="map-canvas">
        <Map
          ref={setMap}
          initialViewState={initialViewState}
          mapStyle={initialBasemap.style}
          transformStyle={initialBasemap.transformStyle}
          pixelRatio={mobile ? Math.min(window.devicePixelRatio, 1.5) : undefined}
          {...(mobile || reducedMotion ? { fadeDuration: 0 } : {})}
          attributionControl={false}
          locale={t('mapControls', { returnObjects: true })}
          interactiveLayerIds={['place-clusters', 'place-pins']}
          onLoad={({ target: instance }) => {
            reportViewport(instance);
            setLoaded(true);
          }}
          onRotate={({ viewState }) => onRotate(viewState.bearing)}
          onMoveEnd={({ target: instance }) => reportViewport(instance)}
          onMouseMove={({ features }) => setPointer(Boolean(features?.length))}
          onMouseLeave={() => setPointer(false)}
          cursor={pick ? 'crosshair' : pointer ? 'pointer' : ''}
          onClick={async ({ features, target: instance, lngLat }) => {
            if (pick) {
              pick.onPick([lngLat.wrap().lng, lngLat.lat]);
              return;
            }
            const feature = features?.[0];
            if (feature?.geometry.type !== 'Point') return;
            if (feature.layer.id === 'place-pins') {
              onSelect(String(feature.properties.id));
              return;
            }

            const source = instance.getSource<GeoJSONSource>('places');
            if (!source) return;
            try {
              const zoom = await source.getClusterExpansionZoom(Number(feature.properties.cluster_id));
              const [lon, lat] = feature.geometry.coordinates;
              const nearestLon = lon + 360 * Math.round((instance.getCenter().lng - lon) / 360);
              instance.easeTo({ center: [nearestLon, lat], zoom, duration: reducedMotion ? 0 : 320 });
            } catch {
              // The source can change while the cluster lookup is in flight.
            }
          }}
        >
          <PlaceLayers features={features} selectedId={selectedId} theme={theme} clusterFont={basemap.clusterFont} />
          {pick?.position && <Marker longitude={pick.position[0]} latitude={pick.position[1]} anchor="bottom" draggable
            onDragEnd={({ lngLat }) => pick.onPick([lngLat.wrap().lng, lngLat.lat])}>
            <span className="community-pin" aria-hidden="true"><MapPin size={28} /></span>
          </Marker>}
          <AttributionControl position="bottom-right" compact={false} customAttribution={basemap.attribution} />
        </Map>
      </div>
    </section>
  );
}
