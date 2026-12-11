import { layers, namedFlavor } from '@protomaps/basemaps';
import type { StyleSpecification, TransformStyleFunction } from 'maplibre-gl';

export const openFreeMapStyles = {
  light: 'https://tiles.openfreemap.org/styles/positron',
  dark: 'https://tiles.openfreemap.org/styles/dark',
};
export type MapTheme = keyof typeof openFreeMapStyles;
export const osmAttribution = '© OpenStreetMap contributors';
const osmLink = `<a href="https://www.openstreetmap.org/copyright">${osmAttribution}</a>`;

const normalizeOpenFreeMapAttribution: TransformStyleFunction = (_previousStyle, style) => {
  const source = style.sources.openmaptiles;
  if (source?.type !== 'vector' || source.url !== 'https://tiles.openfreemap.org/planet') {
    return style;
  }

  // Source attribution overrides TileJSON. MapLibre drops the standalone OSM link
  // when the same HTML is already part of the source credit.
  const attribution = [
    '<a href="https://openfreemap.org">OpenFreeMap</a>',
    '<a href="https://www.openmaptiles.org/">© OpenMapTiles</a>',
    osmLink,
  ].join(' | ');

  return {
    ...style,
    sources: { ...style.sources, openmaptiles: { ...source, attribution } },
  };
};

const softenOpenFreeMapDark: TransformStyleFunction = (previous, next) => {
  const style = normalizeOpenFreeMapAttribution(previous, next);
  return {
    ...style,
    layers: style.layers.map(layer => {
      if (layer.type === 'background') {
        return { ...layer, paint: { ...layer.paint, 'background-color': '#1a1f21' } };
      }
      if (layer.type === 'fill') {
        switch (layer.id) {
          case 'water': return { ...layer, paint: { ...layer.paint, 'fill-color': '#253239' } };
          case 'landcover_wood': {
            const paint = { ...layer.paint, 'fill-color': '#2b3833' };
            delete paint['fill-pattern'];
            return { ...layer, paint };
          }
          case 'landuse_park': return { ...layer, paint: { ...layer.paint, 'fill-color': '#293430' } };
          case 'building':
            return { ...layer, paint: { ...layer.paint, 'fill-color': '#242b2d', 'fill-outline-color': '#344042' } };
        }
      }
      if (layer.type === 'line' && ['highway_minor', 'highway_path'].includes(layer.id)) {
        return { ...layer, paint: { ...layer.paint, 'line-color': '#384342' } };
      }
      if (layer.type === 'symbol' && (layer.id.startsWith('place_') || layer.id === 'water_name')) {
        return { ...layer, paint: { ...layer.paint, 'text-color': '#9aa9a6', 'text-halo-color': '#1a1f21' } };
      }
      return layer;
    }),
  };
};

interface StyleEnvironment {
  VITE_MAP_STYLE_URL?: string;
  VITE_PMTILES_URL?: string;
}

export function selectMapStyle(env: StyleEnvironment, theme: MapTheme = 'light'): {
  style: string | StyleSpecification;
  attribution: string[];
  transformStyle?: TransformStyleFunction;
  usesPmtiles: boolean;
  clusterFont?: string;
} {
  const pmtilesUrl = env.VITE_PMTILES_URL?.trim();
  const override = env.VITE_MAP_STYLE_URL?.trim();
  const styleUrl = override || openFreeMapStyles[theme];

  if (pmtilesUrl) {
    const assets = 'https://protomaps.github.io/basemaps-assets';
    return {
      style: {
        version: 8,
        glyphs: `${assets}/fonts/{fontstack}/{range}.pbf`,
        sprite: `${assets}/sprites/v4/${theme}`,
        sources: {
          protomaps: { type: 'vector', url: `pmtiles://${pmtilesUrl}` },
        },
        layers: layers('protomaps', namedFlavor(theme), { lang: 'sv' }),
      },
      attribution: [osmLink, '<a href="https://protomaps.com">Protomaps</a>'],
      usesPmtiles: true,
      clusterFont: 'Noto Sans Medium',
    };
  }

  const isOpenFreeMap = new URL(styleUrl, 'https://localhost').hostname === 'tiles.openfreemap.org';
  return {
    style: styleUrl,
    attribution: [osmLink],
    transformStyle: isOpenFreeMap
      ? (!override && theme === 'dark' ? softenOpenFreeMapDark : normalizeOpenFreeMapAttribution)
      : undefined,
    clusterFont: isOpenFreeMap ? 'Noto Sans Bold' : undefined,
    usesPmtiles: false,
  };
}
