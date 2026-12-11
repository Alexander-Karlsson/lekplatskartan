import { addProtocol, setWorkerUrl, type LngLatBoundsLike } from 'maplibre-gl';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { Protocol } from 'pmtiles';
import Map, { AttributionControl, GeolocateControl, NavigationControl } from 'react-map-gl/maplibre';
import { useTranslation } from 'react-i18next';
import 'maplibre-gl/dist/maplibre-gl.css';
import { selectMapStyle } from './mapStyle';

interface MapViewport {
  center: { longitude: number; latitude: number };
  zoom: number;
}

type MapViewProps = ({ initialBounds: LngLatBoundsLike } | MapViewport) & {
  onMoveEnd?: (viewport: MapViewport) => void;
};

setWorkerUrl(workerUrl);

const basemap = selectMapStyle(import.meta.env);

if (basemap.usesPmtiles) {
  const protocol = new Protocol();
  addProtocol('pmtiles', protocol.tile);
}

export function MapView(props: MapViewProps) {
  const { t } = useTranslation();
  // The grid sizes the map separately from the header and places panel at both breakpoints.
  const initialViewState = 'initialBounds' in props
    ? { bounds: props.initialBounds, fitBoundsOptions: { padding: { top: 24, right: 24, bottom: 36, left: 24 } } }
    : { ...props.center, zoom: props.zoom };

  return (
    <section className="map" aria-label={t('map')}>
      <div className="map-canvas">
        <Map
          initialViewState={initialViewState}
          mapStyle={basemap.style}
          transformStyle={basemap.transformStyle}
          attributionControl={false}
          locale={t('mapControls', { returnObjects: true })}
          onMoveEnd={({ viewState: { longitude, latitude, zoom } }) =>
            props.onMoveEnd?.({ center: { longitude, latitude }, zoom })}
        >
          <NavigationControl position="top-right" />
          <GeolocateControl position="top-right" />
          <AttributionControl position="bottom-right" compact={false} customAttribution={basemap.attribution} />
        </Map>
      </div>
    </section>
  );
}
