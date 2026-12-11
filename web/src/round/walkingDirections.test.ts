import { describe, expect, it } from 'vitest';
import { maxRoundStops, walkingDirections } from './walkingDirections';

const stops = [
  { lat: 58.284, lon: 12.293 },
  { lat: 58.31, lon: 12.31 },
  { lat: 58.323, lon: 12.32 },
  { lat: 58.38, lon: 12.32 },
];

describe('walkingDirections', () => {
  it('encodes the first and last stops and keeps the intermediate stops in order', () => {
    expect(walkingDirections(stops)).toBe('https://www.google.com/maps/dir/' +
      '?api=1&origin=58.284%2C12.293&destination=58.38%2C12.32&waypoints=58.31%2C12.31%7C58.323%2C12.32&travelmode=walking');
  });

  it('leaves out waypoints for a two-stop round', () => {
    expect(walkingDirections(stops.slice(0, 2))).toBe('https://www.google.com/maps/dir/' +
      '?api=1&origin=58.284%2C12.293&destination=58.31%2C12.31&travelmode=walking');
  });

  it('accepts nine waypoints and rejects a longer round', () => {
    const round = Array.from({ length: maxRoundStops }, (_, lat) => ({ lat, lon: 12 }));
    const url = new URL(walkingDirections(round)!);
    expect(url.searchParams.get('waypoints')?.split('|')).toEqual(round.slice(1, -1).map(stop => `${stop.lat},12`));
    expect(walkingDirections([...round, stops[0]])).toBeUndefined();
  });

  it('rejects trips with a single stop or invalid coordinates', () => {
    expect(walkingDirections(stops.slice(0, 1))).toBeUndefined();
    expect(walkingDirections([stops[0], { lat: 91, lon: 12 }])).toBeUndefined();
    expect(walkingDirections([stops[0], { lat: 58, lon: Number.NaN }])).toBeUndefined();
  });
});
