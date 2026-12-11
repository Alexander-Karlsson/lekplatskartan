import { layers, namedFlavor } from '@protomaps/basemaps';
import type { StyleSpecification, TransformStyleFunction } from 'maplibre-gl';

export const openFreeMapStyle = 'https://tiles.openfreemap.org/styles/liberty';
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

interface StyleEnvironment {
  VITE_MAP_STYLE_URL?: string;
  VITE_PMTILES_URL?: string;
}

export function selectMapStyle(env: StyleEnvironment): {
  style: string | StyleSpecification;
  attribution: string[];
  transformStyle?: TransformStyleFunction;
  usesPmtiles: boolean;
} {
  const pmtilesUrl = env.VITE_PMTILES_URL?.trim();
  const styleUrl = env.VITE_MAP_STYLE_URL?.trim() || openFreeMapStyle;

  if (pmtilesUrl) {
    const assets = 'https://protomaps.github.io/basemaps-assets';
    return {
      style: {
        version: 8,
        glyphs: `${assets}/fonts/{fontstack}/{range}.pbf`,
        sprite: `${assets}/sprites/v4/light`,
        sources: {
          protomaps: { type: 'vector', url: `pmtiles://${pmtilesUrl}` },
        },
        layers: layers('protomaps', namedFlavor('light'), { lang: 'sv' }),
      },
      attribution: [osmLink, '<a href="https://protomaps.com">Protomaps</a>'],
      usesPmtiles: true,
    };
  }

  return {
    style: styleUrl,
    attribution: [osmLink],
    transformStyle: new URL(styleUrl, 'https://localhost').hostname === 'tiles.openfreemap.org'
      ? normalizeOpenFreeMapAttribution
      : undefined,
    usesPmtiles: false,
  };
}
