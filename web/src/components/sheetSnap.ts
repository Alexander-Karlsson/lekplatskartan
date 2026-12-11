export const sheetSnaps = ['peek', 'half', 'full'] as const;
export type SheetSnap = typeof sheetSnaps[number];

export function nextSnap(current: SheetSnap, key: 'cycle' | 'ArrowUp' | 'ArrowDown'): SheetSnap {
  const index = sheetSnaps.indexOf(current);
  if (key === 'cycle') return sheetSnaps[(index + 1) % sheetSnaps.length];
  return sheetSnaps[Math.max(0, Math.min(sheetSnaps.length - 1, index + (key === 'ArrowUp' ? 1 : -1)))];
}

export function snapAfterDrag(current: SheetSnap, height: number, velocity: number, heights: Record<SheetSnap, number>) {
  const projectedHeight = height + Math.max(-2, Math.min(2, velocity)) * 160;
  return sheetSnaps.reduce((nearest, snap) =>
    Math.abs(heights[snap] - projectedHeight) < Math.abs(heights[nearest] - projectedHeight) ? snap : nearest, current);
}
