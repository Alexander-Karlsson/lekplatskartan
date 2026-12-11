import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { AccountLayout, SignedIn } from '../accounts/AccountLayout';
import { api, ApiError, mutate } from '../accounts/api';
import { canModeratePhotos } from '../accounts/auth';
import { useDocumentTitle } from '../community/useDocumentTitle';
import { PhotoDialog } from './PhotoDialog';

interface ReviewPhoto {
  id: string;
  placeName: string;
  faceDetected: boolean | null;
  previewUrl: string;
  flags: { blurred?: boolean };
  reports: { reason: string; text: string | null }[];
}

export function ModeratorPhotos() {
  useDocumentTitle('Fotogranskning', '/moderering/foton');
  return <AccountLayout title="Fotogranskning">
    <SignedIn>{user => canModeratePhotos(user) ? <Queue key={user.id} userId={user.id} /> :
      <p>Du har inte behörighet att granska foton.</p>}</SignedIn>
  </AccountLayout>;
}

function Queue({ userId }: { userId: string }) {
  const [status, setStatus] = useState('pending');
  const [notice, setNotice] = useState('');
  const queue = useQuery({
    queryKey: ['photo-moderation', userId, status],
    queryFn: ({ signal }) => api<ReviewPhoto[]>(`/api/moderation/photos?status=${status}`, { signal }),
    refetchInterval: 10000,
  });

  return <div className="photo-form">
    <label>Visa foton <select value={status} onChange={event => { setNotice(''); setStatus(event.target.value); }}>
      <option value="pending">Väntar på granskning</option>
      <option value="hidden">Dolda efter rapport</option>
    </select></label>
    {notice && <p role="status">{notice}</p>}
    {queue.isPending && <p role="status">Hämtar foton…</p>}
    {queue.isError && <p role="alert">Fotona kunde inte hämtas.</p>}
    {queue.data?.length === 0 && <p>Inga foton att granska.</p>}
    <ul className="photo-moderation-list">
      {queue.data?.map(photo => <ReviewRow key={photo.id} photo={photo} onDecision={setNotice} />)}
    </ul>
  </div>;
}

function ReviewRow({ photo, onDecision }: { photo: ReviewPhoto; onDecision: (notice: string) => void }) {
  const [rejectOpen, setRejectOpen] = useState(false);
  const [previewOpen, setPreviewOpen] = useState(false);
  const client = useQueryClient();
  const decision = useMutation({
    mutationFn: ({ action, reason }: { action: 'approve' | 'reject' | 'blur'; reason?: string }) =>
      mutate(`/api/moderation/photos/${photo.id}/${action}`, 'POST', reason === undefined ? undefined : { reason }),
    onSuccess: async (_, { action }) => {
      onDecision({ approve: 'Fotot godkändes.', reject: 'Fotot avvisades.', blur: 'Ansiktena har gjorts oskarpa.' }[action]);
      setRejectOpen(false);
      await Promise.all([
        client.invalidateQueries({ queryKey: ['photo-moderation'] }),
        client.invalidateQueries({ queryKey: ['photos'] }),
      ]);
    },
  });
  const image = photo.flags.blurred ? `${photo.previewUrl}?blurred=true` : photo.previewUrl;
  const error = decision.isError && <p role="alert">{decision.error instanceof ApiError && decision.error.status === 409
    ? 'Åtgärden kunde inte utföras för det här fotot.' : 'Åtgärden misslyckades. Försök igen.'}</p>;

  return <li className="photo-review">
    <h2>{photo.placeName}</h2>
    <button className="photo-moderation-preview" type="button" aria-label={`Förstora foto från ${photo.placeName}`}
      onClick={() => setPreviewOpen(true)}>
      <img className="photo-image" src={image} alt="" loading="lazy" />
    </button>
    <p>{photo.faceDetected === null ? 'Ansiktskontrollen kunde inte slutföras.' :
      photo.faceDetected ? 'Ansikte upptäckt' : 'Inget ansikte upptäckt'}
    {photo.flags.blurred && ' · Ansikten gjorda oskarpa'}</p>
    {photo.reports.map((report, index) => <p key={index} className="photo-muted">
      {{ visar_barn: 'Visar barn', olampligt: 'Olämpligt innehåll', mitt_foto: 'Det är mitt foto', annat: 'Annat' }[report.reason]}
      {report.text && ` · ${report.text}`}
    </p>)}
    <div className="photo-actions">
      <button className="button photo-primary" disabled={decision.isPending} onClick={() => decision.mutate({ action: 'approve' })}>Godkänn</button>
      <button className="button button-quiet" disabled={decision.isPending} onClick={() => { decision.reset(); setRejectOpen(true); }}>Avvisa</button>
      <button className="button button-quiet" disabled={decision.isPending || Boolean(photo.flags.blurred)}
        onClick={() => decision.mutate({ action: 'blur' })}>Gör ansikten oskarpa</button>
    </div>
    {!rejectOpen && error}
    {previewOpen && <PhotoDialog title={photo.placeName} onClose={() => setPreviewOpen(false)}>
      <img className="photo-image photo-full" src={image} alt={`Foto från ${photo.placeName}`} />
    </PhotoDialog>}
    {rejectOpen && <PhotoDialog title="Avvisa foto" onClose={() => { if (!decision.isPending) setRejectOpen(false); }}>
      <form className="photo-form" onSubmit={event => {
        event.preventDefault();
        decision.mutate({ action: 'reject', reason: String(new FormData(event.currentTarget).get('reason')) });
      }}>
        <label>Motivering till uppladdaren <textarea name="reason" maxLength={1000} rows={3} /></label>
        {error}
        <button className="button photo-danger" disabled={decision.isPending}>Avvisa foto</button>
      </form>
    </PhotoDialog>}
  </li>;
}
