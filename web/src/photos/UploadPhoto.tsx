import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api } from '../accounts/api';
import { defaultMaxBytes, photoTypes, uploadPhoto } from './api';

export function UploadPhoto({ placeId, onUploaded }: { placeId: string; onUploaded: () => void }) {
  const { data } = useQuery({
    queryKey: ['photo-limits'],
    queryFn: ({ signal }) => api<{ maxBytes: number }>('/api/photos/limits', { signal }),
    staleTime: 300_000,
  });
  const maxBytes = data?.maxBytes ?? defaultMaxBytes;
  const sizeUnit = maxBytes >= 1024 * 1024 ? 'MB' : maxBytes >= 1024 ? 'kB' : 'B';
  const unitBytes = sizeUnit === 'MB' ? 1024 * 1024 : sizeUnit === 'kB' ? 1024 : 1;
  const maxLabel = `${new Intl.NumberFormat('sv-SE', { maximumFractionDigits: 2 }).format(maxBytes / unitBytes)} ${sizeUnit}`;
  const [file, setFile] = useState<File | null>(null);
  const [accepted, setAccepted] = useState(false);
  const [preview, setPreview] = useState<string>();
  const [percent, setPercent] = useState<number | null>(null);
  const [error, setError] = useState('');
  const controller = useRef<AbortController | null>(null);

  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);
  useEffect(() => () => controller.current?.abort(), []);

  function pick(candidate: File | undefined) {
    setFile(null);
    setPreview(undefined);
    setError('');
    if (!candidate) return;
    if (!photoTypes.includes(candidate.type)) {
      setError('Välj en JPEG-, PNG- eller WebP-bild.');
    } else if (candidate.size < 1 || candidate.size > maxBytes) {
      setError(`Bilden måste innehålla data och får vara högst ${maxLabel}.`);
    } else {
      setFile(candidate);
      setPreview(URL.createObjectURL(candidate));
    }
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!file || !accepted || controller.current || file.size > maxBytes) return;
    const upload = new AbortController();
    controller.current = upload;
    setError('');
    setPercent(0);
    try {
      await uploadPhoto(placeId, file, upload.signal, setPercent);
      if (!upload.signal.aborted) onUploaded();
    } catch {
      if (!upload.signal.aborted) setError('Bilden kunde inte laddas upp. Försök igen.');
    } finally {
      if (!upload.signal.aborted) setPercent(null);
      controller.current = null;
    }
  }

  return <form className="photo-form" onSubmit={submit}>
    <label className="photo-check">
      <input type="checkbox" required checked={accepted} disabled={percent !== null} onChange={event => setAccepted(event.target.checked)} />
      Jag laddar bara upp bilder på platsen och utrustningen, inga identifierbara personer eller barn, och jag äger bilden.
    </label>
    <label>Välj bild <span className="photo-muted">(JPEG, PNG eller WebP, max {maxLabel})</span>
      <input type="file" accept={photoTypes.join(',')} required disabled={percent !== null}
        onChange={event => pick(event.target.files?.[0])} />
    </label>
    {preview && isBlobUrl(preview) && <img className="photo-image" src={preview} alt="Förhandsvisning av vald bild" />}
    {percent !== null && <div>
      <label>Laddar upp bilden <progress max={100} value={percent} /></label>
      <span>{percent} %</span>
    </div>}
    {error && <p role="alert">{error}</p>}
    <button className="button photo-primary" disabled={!accepted || !file || file.size > maxBytes || percent !== null}>
      Ladda upp foto
    </button>
  </form>;
}

function isBlobUrl(value: string) {
  return /^blob:https?:\/\/[^\s"'<>]+$/.test(value);
}
