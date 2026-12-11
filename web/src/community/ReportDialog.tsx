import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AccountLayout } from '../accounts/AccountLayout';
import { api, ApiError, mutate } from '../accounts/api';
import { useAuth } from '../accounts/auth';
import { PhotoDialog } from '../photos/PhotoDialog';
import { reportReasons, type ReportReason, type ReportType } from './moderationApi';
import { useDocumentTitle } from './useDocumentTitle';

const titles = { photo: 'reportPhoto', place: 'reportPlace', review: 'reportReview', user: 'reportUser' } as const;

export function ReportDialog({ targetType, targetId, signedIn, onClose, onReported }: {
  targetType: ReportType; targetId: string; signedIn: boolean; onClose: () => void; onReported?: (reason: ReportReason) => void;
}) {
  const { t } = useTranslation();
  return <PhotoDialog title={t(`moderation.${titles[targetType]}`)} onClose={onClose}>
    <ReportForm signedIn={signedIn} target={{ targetType, targetId }} onReported={onReported} />
    <Link className="button button-quiet" to="/rapportera">{t('moderation.reportPage')}</Link>
  </PhotoDialog>;
}

export function ReportButton({ targetType, targetId, signedIn }: {
  targetType: ReportType; targetId: string; signedIn: boolean;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  return <>
    <button className="button button-quiet moderation-target" type="button" onClick={() => setOpen(true)}>
      {t(targetType === 'place' ? 'moderation.report' : `moderation.${titles[targetType]}`)}
    </button>
    {open && <ReportDialog targetType={targetType} targetId={targetId} signedIn={signedIn} onClose={() => setOpen(false)} />}
  </>;
}

export function ReportPage() {
  const { t } = useTranslation();
  const { user, isPending } = useAuth();
  const contact = useQuery({ queryKey: ['report-contact'], queryFn: () => api<{ email: string }>('/api/reports/contact') });
  const title = t('moderation.reportPage');
  useDocumentTitle(title, '/rapportera');
  return <AccountLayout title={title}>
    <p>{t('moderation.reportIntro')}</p>
    <p>{t('moderation.reportNext')}</p>
    <h2>{t('moderation.contact')}</h2>
    <p>{contact.data?.email ?? t('moderation.contactUnavailable')}</p>
    {!isPending && <ReportForm signedIn={Boolean(user)} />}
  </AccountLayout>;
}

function ReportForm({ signedIn, target, onReported }: {
  signedIn: boolean; target?: { targetType: ReportType; targetId: string }; onReported?: (reason: ReportReason) => void;
}) {
  const { t } = useTranslation();
  const errorId = useId();
  const client = useQueryClient();
  const [reason, setReason] = useState<ReportReason | ''>('');
  const [error, setError] = useState(false);
  const notice = !signedIn || !target || reason === 'olagligt';
  const report = useMutation({
    mutationFn: (body: { reason: ReportReason; text: string; email?: string; contentUrl?: string; declaration: boolean }) =>
      mutate('/api/reports', 'POST', { ...target, ...body }),
    onSuccess: (_, body) => {
      onReported?.(body.reason);
      if (target) {
        void client.invalidateQueries({ queryKey: ['reviews'] });
        void client.invalidateQueries({ queryKey: ['places'] });
        void client.invalidateQueries({ queryKey: ['place'] });
      }
    },
  });
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    const text = String(fields.get('text') ?? '').trim();
    const declaration = fields.has('declaration');
    const email = String(fields.get('email') ?? '').trim();
    const contentUrl = String(fields.get('contentUrl') ?? '').trim();
    const validUrl = target || URL.canParse(contentUrl) && /^https?:\/\//i.test(contentUrl);
    const invalid = !reason || !validUrl || notice && (!text || !declaration) || !event.currentTarget.checkValidity();
    setError(invalid);
    if (!invalid && reason) report.mutate({ reason, text, email, contentUrl, declaration });
  }
  if (report.isSuccess) return <p role="status">{t('moderation.reported')}</p>;
  return <form className="moderation-form" onSubmit={submit} noValidate aria-describedby={error ? errorId : undefined}>
    {!target && <label>{t('moderation.contentUrl')}<input name="contentUrl" type="url" maxLength={2000} required /></label>}
    <label>{t('moderation.reason')}<select name="reason" value={reason} required onChange={event => setReason(event.target.value as ReportReason)}>
      <option value="">{t('moderation.chooseReason')}</option>
      {reportReasons.map(value => <option key={value} value={value}>{t(`moderation.reasons.${value}`)}</option>)}
    </select></label>
    <label>{t('moderation.reportText')}<textarea name="text" maxLength={2000} rows={4} required={notice} /></label>
    {!signedIn && <label>{t('moderation.contactEmail')}<input name="email" type="email" maxLength={254} autoComplete="email" /></label>}
    {notice && <label className="moderation-choice"><input type="checkbox" name="declaration" required />{t('moderation.declaration')}</label>}
    {error && <p id={errorId} role="alert">{t('moderation.reportInvalid')}</p>}
    {report.isError && <p role="alert">{t(report.error instanceof ApiError && report.error.status === 409
      ? 'moderation.alreadyReported' : 'moderation.saveError')}</p>}
    <button className="button moderation-primary" disabled={report.isPending}>{t('moderation.sendReport')}</button>
  </form>;
}
