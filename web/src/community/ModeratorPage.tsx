import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { AccountLayout, SignedIn } from '../accounts/AccountLayout';
import { api, ApiError, mutate } from '../accounts/api';
import { canModerate } from '../accounts/auth';
import { PhotoDialog } from '../photos/PhotoDialog';
import { previewLink, type AuditAction, type CorrectionKind, type Decision, type Page, type QueueType, type ReportReason, type Status } from './moderationApi';
import { useDocumentTitle } from './useDocumentTitle';

const types: QueueType[] = ['photo', 'place', 'suggestion', 'review', 'user', 'report'];
const statuses: Status[] = ['open', 'pending', 'post_moderation', 'temporarily_hidden', 'hidden', 'actioned', 'dismissed'];
const dateTime = new Intl.DateTimeFormat('sv-SE', { dateStyle: 'medium', timeStyle: 'short' });
export function moderationDate(value: string) { return dateTime.format(new Date(value)); }

interface QueueItem {
  id: string;
  type: QueueType;
  status: Status;
  title: string;
  preview: string;
  createdAt: string;
  reportCount: number;
  previewUrl?: string;
  suggestion?: { kind: CorrectionKind; payload: Record<string, string | number | null>; comment?: string | null };
  reports: { id: string; reason: ReportReason; text: string | null; contentUrl: string | null }[];
}

interface AuditItem {
  id: string;
  actorId: string | null;
  targetType: QueueType;
  targetId: string;
  action: AuditAction;
  reason: string;
  createdAt: string;
}

export function ModerationTabs() {
  const { t } = useTranslation();
  return <nav className="moderation-tabs" aria-label={t('moderation.nav')}>
    <NavLink to="/moderering" end>{t('moderation.queue')}</NavLink>
    <NavLink to="/moderering/foton">{t('moderation.photos')}</NavLink>
    <NavLink to="/moderering/logg">{t('moderation.audit')}</NavLink>
  </nav>;
}

export function ModeratorPage({ audit = false }: { audit?: boolean }) {
  const { t } = useTranslation();
  const title = t('moderation.title');
  useDocumentTitle(title, audit ? '/moderering/logg' : '/moderering');
  return <AccountLayout title={title}>
    <SignedIn>{user => canModerate(user) ? <>
      <ModerationTabs />
      {audit ? <Audit userId={user.id} /> : <Queue userId={user.id} />}
    </> : <p>{t('moderation.noAccess')}</p>}</SignedIn>
  </AccountLayout>;
}

function Queue({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [type, setType] = useState<QueueType | ''>('');
  const [status, setStatus] = useState<Status>('open');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<{ row: QueueItem; action: Decision }>();
  const [saved, setSaved] = useState(false);
  const filters = useRef<HTMLDivElement>(null);
  const query = useQuery({
    queryKey: ['moderation-queue', userId, type, status, page],
    queryFn: ({ signal }) => api<Page<QueueItem>>(`/api/moderation/queue?${new URLSearchParams({
      ...(type ? { type } : {}), status, page: String(page),
    })}`, { signal }),
    refetchInterval: 10000,
  });
  return <>
    <div className="moderation-form" ref={filters} tabIndex={-1}>
      <div className="moderation-chips" role="group" aria-label={t('moderation.filterType')}>
        {(['', ...types] as const).map(value => <button key={value} type="button" className="button moderation-filter"
          aria-pressed={type === value} onClick={() => { setType(value); setPage(1); }}>
          {value ? t(`moderation.type.${value}`) : t('moderation.all')}
        </button>)}
      </div>
      <label>{t('moderation.filterStatus')}<select value={status} onChange={event => {
        setStatus(event.target.value as Status); setPage(1);
      }}>
        {statuses.map(value => <option value={value} key={value}>{t(`moderation.status.${value}`)}</option>)}
      </select></label>
    </div>
    {saved && <p role="status">{t('moderation.decisionSaved')}</p>}
    <QueryFeedback pending={query.isPending} error={query.isError} />
    {query.isSuccess && query.data.items.length === 0 && <div className="empty-state">
      <div className="empty-state-content">
        <p>{t(type || status !== 'open' || page !== 1 ? 'moderation.noMatchingCases' : 'moderation.queueEmpty')}</p>
        {type || status !== 'open' || page !== 1
          ? <button className="button button-soft" type="button" onClick={() => { setType(''); setStatus('open'); setPage(1); }}>
            {t('filterEmptyAction')}
          </button>
          : <button className="button button-soft" type="button" disabled={query.isFetching} onClick={() => void query.refetch()}>
            {t('moderation.refreshQueue')}
          </button>}
      </div>
    </div>}
    <ul className="moderation-list">
      {query.data?.items.map(row => {
        const image = row.previewUrl ? previewLink(row.id) : undefined;
        return <li key={`${row.type}/${row.id}`}>
          <p className="moderation-meta">{t(`moderation.type.${row.type}`)} · {t(`moderation.status.${row.status}`)} · {moderationDate(row.createdAt)}</p>
          <h2>{row.title}</h2>
          {row.preview && <p>{row.preview}</p>}
          {row.suggestion && <p>{t(`moderation.correction.${row.suggestion.kind}`)} · {Object.values(row.suggestion.payload).filter(value => value != null).join(' · ')}
            {row.suggestion.comment && ` · ${row.suggestion.comment}`}</p>}
          {image && <img className="moderation-photo" src={image} alt={t('moderation.type.photo')} loading="lazy" />}
          {row.reportCount > 0 && <p>{t('moderation.reportCount', { count: row.reportCount })}</p>}
          {row.reports.length > 0 && <ul className="moderation-report-list">
            {row.reports.map(report => <li key={report.id}>{t(`moderation.reasons.${report.reason}`)}
              {report.text && <p>{report.text}</p>}{report.contentUrl && <p>{report.contentUrl}</p>}
            </li>)}
          </ul>}
          <div className="moderation-actions" role="group" aria-label={t('moderation.decide')}>
            {decisions(row).map(action => <button className="button button-quiet moderation-target" key={action} type="button"
              onClick={() => { setSelected({ row, action }); setSaved(false); }}>{t(`moderation.decision.${action}`)}</button>)}
          </div>
        </li>;
      })}
    </ul>
    <Paging page={page} hasMore={query.data?.hasMore} onPage={setPage} />
    {selected && <DecisionDialog action={selected.action} onClose={() => setSelected(undefined)}
      save={body => mutate(`/api/moderation/${selected.row.type}/${encodeURIComponent(selected.row.id)}/decision`, 'POST', body)}
      onSaved={() => {
        setSelected(undefined);
        setSaved(true);
        void client.invalidateQueries({ queryKey: ['moderation-queue'] });
        void client.invalidateQueries({ queryKey: ['moderation-actions'] });
        void client.invalidateQueries({ queryKey: ['places'] });
        void client.invalidateQueries({ queryKey: ['place'] });
        requestAnimationFrame(() => filters.current?.focus());
      }} />}
  </>;
}

function decisions(row: QueueItem): Decision[] {
  const dismiss: Decision[] = row.reportCount ? ['dismiss'] : [];
  switch (row.type) {
    case 'suggestion': return row.status === 'pending' ? ['approve', 'reject'] : [];
    case 'report': return row.status === 'open' ? ['hide', 'dismiss'] : [];
    case 'user': return ['ban', 'restore', ...dismiss];
    case 'place':
    case 'photo':
      if (row.status === 'pending') return ['approve', 'reject', ...dismiss];
      if (row.status === 'hidden' || row.status === 'temporarily_hidden') return ['restore', 'reject', ...dismiss];
      if (row.status === 'rejected') return row.type === 'place' ? ['restore'] : [];
      return row.type === 'place' ? ['approve', 'hide', 'reject', ...dismiss] : ['hide', 'reject', ...dismiss];
    case 'review':
      return row.status === 'published' ? ['hide', ...dismiss] : ['restore', 'hide', ...dismiss];
  }
}

export interface DecisionBody { decision: Decision; reason: string; statementOfReasons: string; durationDays?: number }
export function DecisionDialog({ action, save, onClose, onSaved }: {
  action: Decision; save: (body: DecisionBody) => Promise<void>; onClose: () => void; onSaved: () => void;
}) {
  const { t } = useTranslation();
  const [invalidReason, setInvalidReason] = useState(false);
  const [invalidDuration, setInvalidDuration] = useState(false);
  const mutation = useMutation({ mutationFn: save, onSuccess: onSaved });
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    const reason = String(fields.get('reason') ?? '').trim();
    const statementOfReasons = String(fields.get('statement') ?? '').trim();
    const durationDays = action === 'ban' ? Number(fields.get('days')) : undefined;
    const badReason = reason.length < 10 || reason.length > 1000;
    const badDuration = durationDays !== undefined && (!Number.isInteger(durationDays) || durationDays < 1 || durationDays > 365);
    setInvalidReason(badReason);
    setInvalidDuration(badDuration);
    if (!badReason && !badDuration) mutation.mutate({ decision: action, reason, statementOfReasons, durationDays });
  }
  return <PhotoDialog title={t(`moderation.decision.${action}`)} onClose={() => { if (!mutation.isPending) onClose(); }}>
    <form className="moderation-form" onSubmit={submit} noValidate>
      <label>{t('moderation.decisionReason')}<textarea name="reason" minLength={10} maxLength={1000} rows={3}
        aria-invalid={invalidReason} required /></label>
      {invalidReason && <p role="alert">{t('moderation.reasonError')}</p>}
      <label>{t('moderation.statement')}<textarea name="statement" maxLength={2000} rows={3} /></label>
      {action === 'ban' && <label>{t('moderation.duration')}<input name="days" type="number" min={1} max={365} defaultValue={7}
        aria-invalid={invalidDuration} required /></label>}
      {invalidDuration && <p role="alert">{t('moderation.durationError')}</p>}
      {mutation.isError && <p role="alert">{t(mutation.error instanceof ApiError && mutation.error.status === 409
        ? 'moderation.conflict' : 'moderation.saveError')}</p>}
      <button className="button moderation-primary" disabled={mutation.isPending}>{t('moderation.save')}</button>
    </form>
  </PhotoDialog>;
}

function Audit({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const audit = useQuery({
    queryKey: ['moderation-actions', userId, page],
    queryFn: ({ signal }) => api<Page<AuditItem>>(`/api/moderation/actions?page=${page}`, { signal }),
  });
  return <>
    <QueryFeedback pending={audit.isPending} error={audit.isError} empty={audit.data?.items.length === 0} />
    <ul className="moderation-list">{audit.data?.items.map(row => <li key={row.id}>
      <p className="moderation-meta">{moderationDate(row.createdAt)} · {row.actorId ?? t('moderation.system')}</p>
      <h2>{t(`moderation.decision.${row.action}`)} · {t(`moderation.type.${row.targetType}`)}</h2>
      <p>{row.reason}</p>
      <small className="moderation-meta">{row.targetId}</small>
    </li>)}</ul>
    <Paging page={page} hasMore={audit.data?.hasMore} onPage={setPage} />
  </>;
}

export function QueryFeedback({ pending, error, empty }: { pending: boolean; error: boolean; empty?: boolean }) {
  const { t } = useTranslation();
  return <>
    {pending && <p role="status">{t('moderation.loading')}</p>}
    {error && <p role="alert">{t('moderation.error')}</p>}
    {empty && <p>{t('moderation.empty')}</p>}
  </>;
}

export function Paging({ page, hasMore, onPage }: { page: number; hasMore?: boolean; onPage: (page: number) => void }) {
  const { t } = useTranslation();
  return <div className="moderation-actions">
    {page > 1 && <button className="button button-quiet moderation-target" type="button"
      onClick={() => onPage(page - 1)}>{t('moderation.previous')}</button>}
    {hasMore && <button className="button button-quiet moderation-target" type="button"
      onClick={() => onPage(page + 1)}>{t('moderation.following')}</button>}
  </div>;
}
