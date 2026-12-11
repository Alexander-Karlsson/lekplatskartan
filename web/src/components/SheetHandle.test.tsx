import { fireEvent, render, screen } from '@testing-library/react';
import { useRef, useState } from 'react';
import { expect, it } from 'vitest';
import { SheetHandle } from './SheetHandle';
import { snapAfterDrag, type SheetSnap } from './sheetSnap';

function Sheet() {
  const panel = useRef<HTMLElement>(null);
  const [snap, setSnap] = useState<SheetSnap>('peek');
  return <section ref={panel} data-snap={snap}>
    <SheetHandle panel={panel} snap={snap} setSnap={setSnap} />
  </section>;
}

it('cycles from peek to half to full and back on click', () => {
  render(<Sheet />);
  const handle = screen.getByRole('button', { name: 'Visa fler/färre lekplatser' });
  expect(handle).toHaveAttribute('aria-expanded', 'false');
  for (const snap of ['half', 'full', 'peek']) {
    fireEvent.click(handle);
    expect(handle.parentElement).toHaveAttribute('data-snap', snap);
    expect(handle).toHaveAttribute('aria-expanded', String(snap !== 'peek'));
  }
});

it('moves one step with arrow keys and stops at the limits', () => {
  render(<Sheet />);
  const handle = screen.getByTestId('sheet-handle');
  for (const [key, snap] of [
    ['ArrowDown', 'peek'], ['ArrowUp', 'half'], ['ArrowUp', 'full'], ['ArrowUp', 'full'],
    ['ArrowDown', 'half'], ['ArrowDown', 'peek'],
  ]) {
    fireEvent.keyDown(handle, { key });
    expect(handle.parentElement).toHaveAttribute('data-snap', snap);
  }
});

it('chooses the closest snap after a slow drag and uses fling velocity in both directions', () => {
  const heights = { peek: 132, half: 422, full: 655 };
  expect(snapAfterDrag('peek', 175, 0, heights)).toBe('peek');
  expect(snapAfterDrag('peek', 175, 1, heights)).toBe('half');
  expect(snapAfterDrag('half', 510, 0, heights)).toBe('half');
  expect(snapAfterDrag('half', 510, 0.6, heights)).toBe('full');
  expect(snapAfterDrag('full', 490, -1.6, heights)).toBe('peek');
});
