import { addProtocol, setWorkerUrl, type GeoJSONSource, type Map as LibreMap } from 'maplibre-gl';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { Protocol } from 'pmtiles';
import { useEffect, useRef, useState } from 'react';
import Map, { AttributionControl, Layer, NavigationControl, Source, type MapRef } from 'react-map-gl/maplibre';
import { useTranslation } from 'react-i18next';
import 'maplibre-gl/dist/maplibre-gl.css';
import { selectMapStyle } from './mapStyle';
import type { Bounds, PlaceCollection, Position } from '../places';

interface Viewport { bounds: Bounds; centre: Position }
interface MapViewProps {
  initialBounds: Bounds;
  features: PlaceCollection;
  selectedId?: string;
  target: { position: Position; zoom: number } | null;
  onViewport: (viewport: Viewport) => void;
  onSelect: (id: string) => void;
}

setWorkerUrl(workerUrl);
const basemap = selectMapStyle(import.meta.env);

if (basemap.usesPmtiles) {
  const protocol = new Protocol();
  addProtocol('pmtiles', protocol.tile);
}

export function MapView({ initialBounds, features, selectedId, target, onViewport, onSelect }: MapViewProps) {
  const { t } = useTranslation();
  const map = useRef<MapRef>(null);
  const [pointer, setPointer] = useState(false);
  const [west, south, east, north] = initialBounds;
  const initialViewState = {
    bounds: [[west, south], [east, north]] as [Position, Position],
    fitBoundsOptions: { padding: { top: 24, right: 24, bottom: 36, left: 24 } },
  };

  useEffect(() => {
    if (target) {
      map.current?.flyTo({ center: target.position, zoom: target.zoom });
    }
  }, [target]);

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
          ref={map}
          initialViewState={initialViewState}
          mapStyle={basemap.style}
          transformStyle={basemap.transformStyle}
          attributionControl={false}
          locale={t('mapControls', { returnObjects: true })}
          interactiveLayerIds={['place-clusters', 'place-pins']}
          onLoad={({ target: instance }) => reportViewport(instance)}
          onMoveEnd={({ target: instance }) => reportViewport(instance)}
          onMouseMove={({ features }) => setPointer(Boolean(features?.length))}
          onMouseLeave={() => setPointer(false)}
          cursor={pointer ? 'pointer' : ''}
          onClick={async ({ features, target: instance }) => {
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
              instance.easeTo({ center: [nearestLon, lat], zoom });
            } catch {
              // The source can change while the cluster lookup is in flight.
            }
          }}
        >
          <Source id="places" type="geojson" data={features} cluster clusterRadius={50} clusterMaxZoom={14}>
            <Layer id="place-clusters" type="circle" filter={['has', 'point_count']}
              paint={{ 'circle-color': '#237549', 'circle-radius': ['step', ['get', 'point_count'], 17, 25, 22, 100, 27], 'circle-stroke-width': 2, 'circle-stroke-color': '#fff' }} />
            <Layer id="place-cluster-count" type="symbol" filter={['has', 'point_count']}
              layout={{ 'text-field': '{point_count_abbreviated}', 'text-size': 13 }}
              paint={{ 'text-color': '#fff' }} />
            <Layer id="place-pins" type="circle" filter={['!', ['has', 'point_count']]}
              paint={{
                'circle-color': ['match', ['get', 'kind'], 'indoor_play', '#a04723', 'splash_pad', '#1866ad', '#237549'],
                'circle-radius': ['case', ['==', ['get', 'id'], selectedId ?? ''], 11, 7],
                'circle-stroke-width': ['case', ['==', ['get', 'id'], selectedId ?? ''], 3, 2],
                'circle-stroke-color': '#fff',
              }} />
          </Source>
          <NavigationControl position="top-right" />
          <AttributionControl position="bottom-right" compact={false} customAttribution={basemap.attribution} />
        </Map>
      </div>
    </section>
  );
}
