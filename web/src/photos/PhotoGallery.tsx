import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { decode } from 'blurhash';
import { Camera, ChevronLeft, ChevronRight, Flag } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation } from 'react-router';
import { api, mutate, withReturnUrl } from '../accounts/api';
import { type Photo, photoStatus } from './api';
import { PhotoDialog } from './PhotoDialog';
import { UploadPhoto } from './UploadPhoto';

function Thumbnail({ photo }: { photo: Photo }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [loaded, setLoaded] = useState(false);
  useEffect(() => {
    if (!photo.blurhash || loaded) return;
    try {
      const context = canvas.current?.getContext('2d');
      if (context) context.putImageData(new ImageData(new Uint8ClampedArray(decode(photo.blurhash, 24, 16)), 24, 16), 0, 0);
    } catch {
      // The neutral background remains available when a placeholder cannot be decoded.
    }
  }, [photo.blurhash, loaded]);

  return <>
    {!loaded && photo.blurhash && <canvas ref={canvas} width="24" height="16" aria-hidden="true" />}
    <img alt="" src={photo.thumbnailUrl!} loading="lazy" decoding="async" onLoad={() => setLoaded(true)} className={loaded ? 'loaded' : ''} />
  </>;
}

const reportReasons = {
  visar_barn: 'Visar barn',
  olampligt: 'Olämpligt innehåll',
  mitt_foto: 'Det är mitt foto',
  annat: 'Annat',
};

function PhotoReport({ id, onCancel, onReported }: {
  id: string; onCancel: () => void; onReported: (hidden: boolean) => void;
}) {
  const reasonInput = useRef<HTMLSelectElement>(null);
  const report = useMutation({
    mutationFn: (body: { reason: string; text: string }) => mutate(`/api/photos/${id}/reports`, 'POST', body),
    onSuccess: (_, body) => onReported(body.reason === 'visar_barn'),
  });
  useEffect(() => { reasonInput.current?.focus(); }, []);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    report.mutate({ reason: String(fields.get('reason')), text: String(fields.get('text')) });
  }
  return <form className="photo-form" onSubmit={submit}>
    <label>Anledning <select name="reason" ref={reasonInput} required defaultValue="">
      <option value="" disabled>Välj anledning</option>
      {Object.entries(reportReasons).map(([value, name]) => <option key={value} value={value}>{name}</option>)}
    </select></label>
    <label>Beskrivning (valfri) <textarea name="text" maxLength={2000} rows={3} /></label>
    {report.isError && <p role="alert">Rapporten kunde inte skickas. Försök igen.</p>}
    <div className="photo-actions">
      <button className="button photo-primary" disabled={report.isPending}>Skicka rapport</button>
      <button type="button" className="button button-quiet" onClick={onCancel} disabled={report.isPending}>Tillbaka</button>
    </div>
  </form>;
}

export function PhotoGallery({ placeId, placeName, signedIn, authPending }: {
  placeId: string; placeName: string; signedIn: boolean; authPending?: boolean;
}) {
  const location = useLocation();
  const client = useQueryClient();
  const [mode, setMode] = useState<'upload' | 'login' | 'view' | 'report' | null>(null);
  const [selectedId, setSelectedId] = useState<string>();
  const [notice, setNotice] = useState('');
  const section = useRef<HTMLElement>(null);
  const reportButton = useRef<HTMLButtonElement>(null);

  const queryKey = ['photos', placeId, signedIn] as const;
  const gallery = useQuery({
    queryKey,
    queryFn: ({ signal }) => api<Photo[]>(`/api/places/${placeId}/photos`, { signal }),
    enabled: !authPending,
    refetchInterval: query => query.state.data?.some(item =>
      item.owned && ['pending', 'processing', 'hidden'].includes(item.status)) ? 5000 : false,
  });
  const approved = (gallery.data ?? []).filter(photo => photo.thumbnailUrl);
  const own = (gallery.data ?? []).filter(photo => photo.owned && photo.status !== 'approved');
  const index = approved.findIndex(photo => photo.id === selectedId);
  const active = approved[index];
  const mediumWidth = active?.width && active?.height
    ? Math.max(1, Math.round(active.width * Math.min(1, 800 / Math.max(active.width, active.height)))) : null;
  const srcSet = active?.mediumUrl && mediumWidth && active.width && mediumWidth < active.width
    ? `${active.mediumUrl} ${mediumWidth}w, ${active.imageUrl} ${active.width}w` : undefined;
  const move = (offset: number) => setSelectedId(approved[(index + offset + approved.length) % approved.length]?.id);
  const close = () => setMode(null);

  function reported(hidden: boolean) {
    if (hidden) {
      client.setQueryData<Photo[]>(queryKey, photos => photos?.flatMap(photo => {
        if (photo.id !== selectedId) return [photo];
        return photo.owned ? [{ ...photo, status: 'hidden', thumbnailUrl: null, imageUrl: null, mediumUrl: null }] : [];
      }));
      requestAnimationFrame(() => section.current?.focus());
    }
    close();
    setNotice(hidden ? 'Rapporten skickades. Fotot har dolts.' : 'Rapporten skickades.');
    void client.invalidateQueries({ queryKey: ['photos', placeId] });
  }

  return <section className="place-photos" aria-label="Foton" ref={section} tabIndex={-1}>
    <header className="photo-heading">
      <h4>Foton</h4>
      <button type="button" className="button button-quiet" disabled={authPending}
        onClick={() => { setNotice(''); setMode(signedIn ? 'upload' : 'login'); }}>
        <Camera size={17} aria-hidden="true" /> Lägg till foto
      </button>
    </header>
    {gallery.isError && <p role="alert">Fotona kunde inte hämtas.</p>}
    {approved.length > 0 && <ul className="photo-strip">
      {approved.map((photo, position) => <li key={photo.id}>
        <button type="button" className="photo-thumbnail" aria-label={`Visa foto ${position + 1} av ${approved.length}`}
          onClick={() => { setNotice(''); setSelectedId(photo.id); setMode('view'); }}>
          <Thumbnail photo={photo} />
        </button>
      </li>)}
    </ul>}
    {own.length > 0 && <ul className="photo-status-list" aria-label="Dina foton">
      {own.map(photo => <li key={photo.id}><span>{photoStatus[photo.status]}</span>
        {photo.rejectionReason && <span className="photo-muted">{photo.rejectionReason}</span>}
      </li>)}
    </ul>}
    {notice && <p role="status">{notice}</p>}
    {mode === 'login' && <PhotoDialog title="Lägg till foto" onClose={close}>
      <p>Logga in för att lägga till ett foto.</p>
      <Link className="button photo-primary" to={withReturnUrl('/logga-in', location.pathname + location.search)}>Logga in</Link>
    </PhotoDialog>}
    {mode === 'upload' && <PhotoDialog title="Lägg till foto" onClose={close}>
      <UploadPhoto placeId={placeId} onUploaded={() => {
        close();
        setNotice('Fotot laddades upp. Det visas här när granskningen är klar.');
        void client.invalidateQueries({ queryKey: ['photos', placeId] });
        void client.invalidateQueries({ queryKey: ['my-photos'] });
      }} />
    </PhotoDialog>}
    {(mode === 'view' || mode === 'report') && <PhotoDialog
      title={mode === 'report' ? 'Rapportera foto' : `Foton från ${placeName}`} onClose={close}
      onKeyDown={event => {
        if (mode === 'view' && approved.length > 1 && (event.key === 'ArrowLeft' || event.key === 'ArrowRight')) {
          event.preventDefault();
          move(event.key === 'ArrowLeft' ? -1 : 1);
        }
      }}>
      {active ? mode === 'report' ? <PhotoReport id={active.id} onCancel={() => { setMode('view'); requestAnimationFrame(() => reportButton.current?.focus()); }} onReported={reported} /> : <>
        <img key={active.id} className="photo-image photo-full" src={active.imageUrl!}
          srcSet={srcSet}
          sizes="(max-width: 760px) 90vw, 700px" alt={`Foto ${index + 1} från ${placeName}`} />
        <div className="photo-actions">
          {approved.length > 1 && <>
            <button type="button" className="button button-quiet photo-icon" aria-label="Föregående foto" onClick={() => move(-1)}>
              <ChevronLeft size={20} aria-hidden="true" />
            </button>
            <span aria-live="polite">{index + 1} av {approved.length}</span>
            <button type="button" className="button button-quiet photo-icon" aria-label="Nästa foto" onClick={() => move(1)}>
              <ChevronRight size={20} aria-hidden="true" />
            </button>
          </>}
          <button type="button" className="button button-quiet" ref={reportButton} onClick={() => setMode('report')}><Flag size={17} aria-hidden="true" /> Rapportera foto</button>
        </div>
      </> : <p role="status">Fotot är inte längre tillgängligt.</p>}
    </PhotoDialog>}
  </section>;
}
