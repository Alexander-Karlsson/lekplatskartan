import { Layer, Source } from 'react-map-gl/maplibre';
import type { PlaceCollection } from '../places';
import type { MapTheme } from './mapStyle';

export function PlaceLayers({ features, selectedId, theme, clusterFont }: {
  features: PlaceCollection; selectedId?: string; theme: MapTheme; clusterFont?: string;
}) {
  const marker = theme === 'dark' ? '#3cc6a0' : '#14866d';
  const cluster = theme === 'dark' ? '#16735f' : '#11725d';

  return <Source id="places" type="geojson" data={features} cluster clusterRadius={50} clusterMaxZoom={14}>
    <Layer id="place-pin-halo" type="circle" filter={['!', ['has', 'point_count']]}
      paint={{
        'circle-color': marker,
        'circle-radius': ['case', ['==', ['get', 'id'], selectedId ?? ''], 18, 12],
        'circle-opacity': 0.28,
        'circle-blur': 0.55,
      }} />
    <Layer id="place-cluster-halo" type="circle" filter={['has', 'point_count']}
      paint={{
        'circle-color': marker,
        'circle-radius': ['step', ['get', 'point_count'], 22, 25, 28, 100, 34],
        'circle-opacity': 0.28,
        'circle-blur': 0.55,
      }} />
    <Layer id="place-clusters" type="circle" filter={['has', 'point_count']}
      paint={{
        'circle-color': cluster,
        'circle-radius': ['step', ['get', 'point_count'], 15, 25, 20, 100, 25],
        'circle-stroke-width': 2,
        'circle-stroke-color': theme === 'dark' ? '#79dbc2' : '#f7fffc',
      }} />
    <Layer id="place-cluster-count" type="symbol" filter={['has', 'point_count']}
      layout={{
        'text-field': '{point_count_abbreviated}',
        'text-size': ['step', ['get', 'point_count'], 12, 25, 14, 100, 16],
        'text-allow-overlap': true,
        ...(clusterFont && { 'text-font': [clusterFont] }),
      }}
      paint={{ 'text-color': '#fff' }} />
    <Layer id="place-pins" type="circle" filter={['!', ['has', 'point_count']]}
      paint={{
        'circle-color': marker,
        'circle-radius': ['case', ['==', ['get', 'id'], selectedId ?? ''], 11, 6],
        'circle-stroke-width': ['case', ['==', ['get', 'id'], selectedId ?? ''], 3, 2],
        'circle-stroke-color': ['case', ['==', ['get', 'id'], selectedId ?? ''], '#104437', '#f7fffc'],
      }} />
  </Source>;
}
