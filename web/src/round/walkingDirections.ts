export type Coordinates = { lat: number; lon: number };
export const maxRoundStops = 11;

export function hasCoordinates(place: Partial<Coordinates>): place is Coordinates {
  const { lat, lon } = place;
  return typeof lat === 'number' && lat >= -90 && lat <= 90 &&
    typeof lon === 'number' && lon >= -180 && lon <= 180;
}

export function walkingDirections(stops: readonly Coordinates[]): string | undefined {
  if (stops.length < 2 || stops.length > maxRoundStops || !stops.every(hasCoordinates)) return;

  const points = stops.map(({ lat, lon }) => `${lat},${lon}`);
  const url = new URL('https://www.google.com/maps/dir/');
  url.searchParams.set('api', '1');
  url.searchParams.set('origin', points[0]);
  url.searchParams.set('destination', points[points.length - 1]);
  const waypoints = points.slice(1, -1);
  if (waypoints.length) url.searchParams.set('waypoints', waypoints.join('|'));
  url.searchParams.set('travelmode', 'walking');
  return url.href;
}
