import { describe, expect, it } from 'vitest';
import type { StyleSpecification } from 'maplibre-gl';
import { openFreeMapStyles, osmAttribution, selectMapStyle } from './mapStyle';

const osmLink = `<a href="https://www.openstreetmap.org/copyright">${osmAttribution}</a>`;

describe('selectMapStyle', () => {
  it('uses the dark OpenFreeMap style with an available cluster font', () => {
    expect(selectMapStyle({}, 'dark')).toMatchObject({
      style: openFreeMapStyles.dark, clusterFont: 'Noto Sans Bold',
    });
  });

  it('applies the dark palette while preserving the basemap tile and asset URLs', () => {
    const dark = selectMapStyle({}, 'dark');
    const light = selectMapStyle({}, 'light');
    const style: StyleSpecification = {
      version: 8,
      sources: { openmaptiles: { type: 'vector', url: 'https://tiles.openfreemap.org/planet' } },
      glyphs: 'https://tiles.openfreemap.org/fonts/{fontstack}/{range}.pbf',
      sprite: 'https://tiles.openfreemap.org/sprites/ofm/ofm',
      layers: [
        { id: 'background', type: 'background', paint: { 'background-color': '#0c0c0c' } },
        { id: 'water', type: 'fill', source: 'openmaptiles', 'source-layer': 'water' },
      ],
    };
    expect(dark.style).not.toBe(light.style);
    expect(dark.transformStyle?.(undefined, style)).toMatchObject({
      glyphs: style.glyphs,
      sprite: style.sprite,
      sources: style.sources,
      layers: [
        { id: 'background', paint: { 'background-color': '#1a1f21' } },
        { id: 'water', source: 'openmaptiles', 'source-layer': 'water', paint: { 'fill-color': '#253239' } },
      ],
    });
    expect(light.transformStyle?.(undefined, style).layers).toEqual(style.layers);
  });

  it('keeps a custom style URL across themes', () => {
    const env = { VITE_MAP_STYLE_URL: ' https://example.org/style.json ' };
    expect(selectMapStyle(env).style).toBe('https://example.org/style.json');
    expect(selectMapStyle(env, 'dark').style).toBe(selectMapStyle(env).style);
    expect(selectMapStyle(env).clusterFont).toBeUndefined();
  });

  it('uses dark PMTiles layers and sprites in dark mode', () => {
    const env = { VITE_PMTILES_URL: '/sweden.pmtiles' };
    const dark = selectMapStyle(env, 'dark');
    expect(dark.style).toMatchObject({
      sprite: 'https://protomaps.github.io/basemaps-assets/sprites/v4/dark',
      sources: { protomaps: { url: 'pmtiles:///sweden.pmtiles' } },
    });
    expect(dark.style).not.toEqual(selectMapStyle(env).style);
  });

  it('uses OpenFreeMap Positron and credits its sources by default', () => {
    const result = selectMapStyle({});
    expect(result.style).toBe(openFreeMapStyles.light);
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
    expect(selectMapStyle({ VITE_MAP_STYLE_URL: ' ', VITE_PMTILES_URL: ' ' }).style).toBe(openFreeMapStyles.light);
  });

  it('prioritizes PMTiles and returns a Protomaps vector style with hosted assets', () => {
    const result = selectMapStyle({
      VITE_MAP_STYLE_URL: openFreeMapStyles.light,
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
