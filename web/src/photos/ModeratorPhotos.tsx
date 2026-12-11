import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { AccountLayout, SignedIn } from '../accounts/AccountLayout';
import { api, mutate } from '../accounts/api';
import { canModerate } from '../accounts/auth';
import { DecisionDialog, ModerationTabs } from '../community/ModeratorPage';
import { previewLink } from '../community/moderationApi';
import { useDocumentTitle } from '../community/useDocumentTitle';
import { PhotoDialog } from './PhotoDialog';

interface ReviewPhoto {
  id: string;
  placeName: string;
  faceDetected: boolean | null;
  previewUrl: string | null;
  flags: { blurred?: boolean };
  reports: { reason: string; text: string | null }[];
}

export function ModeratorPhotos() {
  useDocumentTitle('Fotogranskning', '/moderering/foton');
  return <AccountLayout title="Fotogranskning">
    <SignedIn>{user => canModerate(user) ? <>
      <ModerationTabs />
      <Queue key={user.id} userId={user.id} />
    </> :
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

const photoDecisions = {
  approve: { label: 'Godkänn', message: 'Fotot godkändes.' },
  reject: { label: 'Avvisa', message: 'Fotot avvisades.' },
  blur: { label: 'Gör ansikten oskarpa', message: 'Ansiktena har gjorts oskarpa.' },
} as const;
type PhotoDecision = keyof typeof photoDecisions;

function ReviewRow({ photo, onDecision }: { photo: ReviewPhoto; onDecision: (notice: string) => void }) {
  const [action, setAction] = useState<PhotoDecision>();
  const [previewOpen, setPreviewOpen] = useState(false);
  const client = useQueryClient();
  const preview = photo.previewUrl ? previewLink(photo.id) : undefined;
  const image = preview && photo.flags.blurred ? `${preview}?blurred=true` : preview;

  return <li className="photo-review">
    <h2>{photo.placeName}</h2>
    {image && <button className="photo-moderation-preview" type="button" aria-label={`Förstora foto från ${photo.placeName}`}
      onClick={() => setPreviewOpen(true)}>
      <img className="photo-image" src={image} alt="" loading="lazy" />
    </button>}
    <p>{photo.faceDetected === null ? 'Ansiktskontrollen kunde inte slutföras.' :
      photo.faceDetected ? 'Ansikte upptäckt' : 'Inget ansikte upptäckt'}
    {photo.flags.blurred && ' · Ansikten gjorda oskarpa'}</p>
    {photo.reports.map((report, index) => <p key={index} className="photo-muted">
      {{ visar_barn: 'Visar barn', olampligt: 'Olämpligt innehåll', mitt_foto: 'Det är mitt foto', annat: 'Annat' }[report.reason]}
      {report.text && ` · ${report.text}`}
    </p>)}
    <div className="photo-actions">
      {(Object.keys(photoDecisions) as PhotoDecision[]).map(value =>
        <button key={value} type="button" className={value === 'approve' ? 'button photo-primary' : 'button button-quiet'}
          disabled={value === 'blur' && Boolean(photo.flags.blurred)} onClick={() => setAction(value)}>
          {photoDecisions[value].label}
        </button>)}
    </div>
    {previewOpen && image && <PhotoDialog title={photo.placeName} onClose={() => setPreviewOpen(false)}>
      <img className="photo-image photo-full" src={image} alt={`Foto från ${photo.placeName}`} />
    </PhotoDialog>}
    {action && <DecisionDialog action={action} onClose={() => setAction(undefined)}
      save={({ reason, statementOfReasons }) =>
        mutate(`/api/moderation/photos/${encodeURIComponent(photo.id)}/${action}`, 'POST', { reason, statementOfReasons })}
      onSaved={() => {
        onDecision(photoDecisions[action].message);
        setAction(undefined);
        void client.invalidateQueries({ queryKey: ['photo-moderation'] });
        void client.invalidateQueries({ queryKey: ['photos'] });
        void client.invalidateQueries({ queryKey: ['moderation-queue'] });
        void client.invalidateQueries({ queryKey: ['moderation-actions'] });
      }} />}
  </li>;
}
