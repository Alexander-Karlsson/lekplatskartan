import { useSyncExternalStore } from 'react';
import { hasCoordinates, type Coordinates } from './walkingDirections';

export type RoundStop = Coordinates & { id: string; name: string };
const storageKey = 'lekplatskartan:round';
const changeEvent = 'lekplatskartan:round-changed';
let snapshot: RoundStop[] = [];
let stored: string | null | undefined;

function isStop(value: unknown): value is RoundStop {
  if (!value || typeof value !== 'object') return false;
  const stop = value as Partial<RoundStop>;
  return typeof stop.id === 'string' && typeof stop.name === 'string' && hasCoordinates(stop);
}

function parseStops(raw: string | null): RoundStop[] {
  try {
    const data: unknown = JSON.parse(raw ?? '[]');
    if (!Array.isArray(data)) return [];
    return [...new Map(data.filter(isStop).map(stop => [stop.id, stop])).values()];
  } catch {
    return [];
  }
}

function readStops() {
  try {
    const raw = localStorage.getItem(storageKey);
    if (raw !== stored) {
      snapshot = parseStops(raw);
      stored = raw;
    }
  } catch {
    // Keep the in-memory round available when browser storage is disabled.
  }
  return snapshot;
}

function writeStops(stops: RoundStop[]) {
  snapshot = stops;
  try {
    const raw = JSON.stringify(stops);
    localStorage.setItem(storageKey, raw);
    stored = raw;
  } catch {
    // The change still applies to this session.
  }
  window.dispatchEvent(new Event(changeEvent));
}

function subscribe(notify: () => void) {
  function onStorage(event: StorageEvent) {
    if (event.key === storageKey || event.key === null) notify();
  }
  window.addEventListener(changeEvent, notify);
  window.addEventListener('storage', onStorage);
  return () => {
    window.removeEventListener(changeEvent, notify);
    window.removeEventListener('storage', onStorage);
  };
}

export function useRoundStops() {
  return useSyncExternalStore(subscribe, readStops);
}

export function setRoundStop({ id, name, lat, lon }: RoundStop, selected: boolean) {
  if (!selected) {
    removeRoundStop(id);
    return;
  }
  const stops = readStops();
  if (hasCoordinates({ lat, lon }) && !stops.some(stop => stop.id === id)) {
    writeStops([...stops, { id, name, lat, lon }]);
  }
}

export function removeRoundStop(id: string) {
  const stops = readStops();
  const remaining = stops.filter(stop => stop.id !== id);
  if (remaining.length !== stops.length) writeStops(remaining);
}

export function moveRoundStop(id: string, offset: -1 | 1) {
  const stops = readStops();
  const index = stops.findIndex(stop => stop.id === id);
  const next = index + offset;
  if (index < 0 || next < 0 || next >= stops.length) return;
  const reordered = [...stops];
  [reordered[index], reordered[next]] = [reordered[next], reordered[index]];
  writeStops(reordered);
}

export function clearRound() {
  snapshot = [];
  try {
    localStorage.removeItem(storageKey);
    stored = null;
  } catch {
    // Drop the in-memory round even when storage cannot be updated.
    stored = undefined;
  }
  window.dispatchEvent(new Event(changeEvent));
}
