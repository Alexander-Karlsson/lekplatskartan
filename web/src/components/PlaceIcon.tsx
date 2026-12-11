import { Accessibility, Bike, Droplets, House, MapPin, Sun } from 'lucide-react';
import type { FactFilter, Kind } from '../places';

export const placeIcons = {
  playground: MapPin, indoor_play: House, splash_pad: Droplets, activity: Bike,
  wheelchair: Accessibility, lit: Sun,
} satisfies Record<Kind | FactFilter, typeof MapPin>;

export function PlaceIcon({ kind }: { kind: Kind }) {
  const Icon = placeIcons[kind];
  return <span className="kind-mark"><Icon size={20} aria-hidden="true" /></span>;
}
