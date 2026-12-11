import { X } from 'lucide-react';
import { useEffect, useId, useRef, type KeyboardEventHandler, type PropsWithChildren } from 'react';

export function PhotoDialog({ title, children, onClose, onKeyDown }: PropsWithChildren<{
  title: string; onClose: () => void; onKeyDown?: KeyboardEventHandler<HTMLDialogElement>;
}>) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const current = dialog.current;
    const trigger = document.activeElement;
    current?.showModal();
    return () => {
      current?.close();
      if (trigger instanceof HTMLElement && trigger.isConnected) trigger.focus();
    };
  }, []);

  return <dialog ref={dialog} className="photo-dialog glass glass-strong" aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); onClose(); }} onKeyDown={onKeyDown}>
    <header className="photo-heading">
      <h2 id={titleId}>{title}</h2>
      <button className="button button-quiet photo-icon" type="button" aria-label="Stäng" onClick={onClose}>
        <X size={20} aria-hidden="true" />
      </button>
    </header>
    {children}
  </dialog>;
}
