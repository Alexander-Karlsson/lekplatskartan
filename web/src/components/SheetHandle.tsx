import { useRef, type PointerEvent, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { nextSnap, snapAfterDrag, type SheetSnap } from './sheetSnap';

interface Gesture {
  id: number;
  startY: number;
  startHeight: number;
  previousY: number;
  previousTime: number;
  velocity: number;
  moved: boolean;
}

export function SheetHandle({ snap, setSnap, panel }: {
  snap: SheetSnap;
  setSnap: (snap: SheetSnap) => void;
  panel: RefObject<HTMLElement | null>;
}) {
  const { t } = useTranslation();
  const gesture = useRef<Gesture>(null);
  const suppressClick = useRef(false);

  function start(event: PointerEvent<HTMLButtonElement>) {
    if (!event.isPrimary || event.button !== 0 || !panel.current) return;
    suppressClick.current = false;
    gesture.current = {
      id: event.pointerId, startY: event.clientY, startHeight: panel.current.getBoundingClientRect().height,
      previousY: event.clientY, previousTime: event.timeStamp, velocity: 0, moved: false,
    };
    event.currentTarget.setPointerCapture(event.pointerId);
  }

  function move(event: PointerEvent<HTMLButtonElement>) {
    const drag = gesture.current;
    const element = panel.current;
    if (!element || drag?.id !== event.pointerId) return;
    const delta = drag.startY - event.clientY;
    if (!drag.moved && Math.abs(delta) < 5) return;
    drag.moved = true;
    const elapsed = event.timeStamp - drag.previousTime;
    if (elapsed > 0) drag.velocity = (drag.previousY - event.clientY) / elapsed;
    drag.previousY = event.clientY;
    drag.previousTime = event.timeStamp;
    element.style.setProperty('--drag-height', `${drag.startHeight + delta}px`);
  }

  function finish(event: PointerEvent<HTMLButtonElement>, cancelled: boolean) {
    const drag = gesture.current;
    const element = panel.current;
    if (!element || drag?.id !== event.pointerId) return;
    gesture.current = null;
    if (!drag.moved) return;
    suppressClick.current = true;
    if (!cancelled) {
      const full = element.parentElement!.clientHeight;
      const peek = Math.min(full, parseFloat(getComputedStyle(element).getPropertyValue('--sheet-peek')));
      const half = Math.min(full, Math.max(peek, window.innerHeight / 2));
      const velocity = event.timeStamp - drag.previousTime < 90 ? drag.velocity : 0;
      setSnap(snapAfterDrag(snap, drag.startHeight + drag.startY - event.clientY, velocity, { peek, half, full }));
    }
    element.style.removeProperty('--drag-height');
  }

  return <button type="button" className="sheet-handle" data-testid="sheet-handle"
    aria-label={t('sheetHandle')} aria-expanded={snap !== 'peek'} aria-controls="places-content"
    onPointerDown={start} onPointerMove={move} onPointerUp={event => finish(event, false)}
    onPointerCancel={event => finish(event, true)} onLostPointerCapture={event => finish(event, true)}
    onClick={event => {
      if (!suppressClick.current || event.detail === 0) setSnap(nextSnap(snap, 'cycle'));
      suppressClick.current = false;
    }}
    onKeyDown={event => {
      if (event.key !== 'ArrowUp' && event.key !== 'ArrowDown') return;
      event.preventDefault();
      setSnap(nextSnap(snap, event.key));
    }}><span /></button>;
}
