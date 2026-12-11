import { describe, expect, it } from 'vitest';
import type { StyleSpecification } from 'maplibre-gl';
import { openFreeMapStyle, osmAttribution, selectMapStyle } from './mapStyle';

const osmLink = `<a href="https://www.openstreetmap.org/copyright">${osmAttribution}</a>`;

describe('selectMapStyle', () => {
  it('uses OpenFreeMap Liberty and credits its sources by default', () => {
    const result = selectMapStyle({});
    expect(result.style).toBe(openFreeMapStyle);
    expect(result.attribution).toEqual([osmLink]);
    const style: StyleSpecification = {
      version: 8,
      sources: { openmaptiles: { type: 'vector', url: 'https://tiles.openfreemap.org/planet' } },
      layers: [],
    };
    expect(result.transformStyle?.(undefined, style).sources.openmaptiles).toMatchObject({
      attribution: '<a href="https://openfreemap.org">OpenFreeMap</a> | ' +
        `<a href="https://www.openmaptiles.org/">© OpenMapTiles</a> | ${osmLink}`,
    });
    expect(result.usesPmtiles).toBe(false);
  });

  it('honors a custom style URL', () => {
    const result = selectMapStyle({ VITE_MAP_STYLE_URL: '/maps/custom.json' });
    expect(result.style).toBe('/maps/custom.json');
    expect(result.attribution).toEqual([osmLink]);
    expect(result.transformStyle).toBeUndefined();
  });

  it('treats blank settings as unset', () => {
    expect(selectMapStyle({ VITE_MAP_STYLE_URL: ' ', VITE_PMTILES_URL: ' ' }).style).toBe(openFreeMapStyle);
  });

  it('prioritizes PMTiles and returns a Protomaps vector style with hosted assets', () => {
    const result = selectMapStyle({
      VITE_MAP_STYLE_URL: openFreeMapStyle,
      VITE_PMTILES_URL: 'https://example.org/sweden.pmtiles',
    });

    expect(result.usesPmtiles).toBe(true);
    expect(result.style).toMatchObject({
      version: 8,
      sources: { protomaps: { type: 'vector', url: 'pmtiles://https://example.org/sweden.pmtiles' } },
      sprite: 'https://protomaps.github.io/basemaps-assets/sprites/v4/light',
      glyphs: 'https://protomaps.github.io/basemaps-assets/fonts/{fontstack}/{range}.pbf',
      layers: expect.arrayContaining([expect.objectContaining({ source: 'protomaps' })]),
    });
    expect(result.attribution).toEqual([osmLink, '<a href="https://protomaps.com">Protomaps</a>']);
  });
});
