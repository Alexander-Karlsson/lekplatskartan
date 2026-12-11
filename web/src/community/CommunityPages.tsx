import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AccountLayout, SignedIn } from '../accounts/AccountLayout';
import { api, mutate } from '../accounts/api';
import { moderationDate, Paging, QueryFeedback } from './ModeratorPage';
import { notificationsQuery, placeLink, type CorrectionKind, type Status } from './moderationApi';
import { useDocumentTitle } from './useDocumentTitle';

export function NotificationsPage() {
  const { t } = useTranslation();
  const title = t('moderation.notifications');
  useDocumentTitle(title, '/notiser');
  return <AccountLayout title={title}>
    <SignedIn>{user => <Notifications key={user.id} userId={user.id} />}</SignedIn>
  </AccountLayout>;
}

function Notifications({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const client = useQueryClient();
  const list = useQuery(notificationsQuery(userId, page));
  const read = useMutation({
    mutationFn: (id: string) => mutate(`/api/me/notifications/${encodeURIComponent(id)}/read`, 'POST'),
    onSuccess: () => client.invalidateQueries({ queryKey: ['notifications', userId] }),
  });
  return <>
    <QueryFeedback pending={list.isPending} error={list.isError} />
    {list.isSuccess && list.data.items.length === 0 && <div className="empty-state">
      <div className="empty-state-content">
        <p>{t('moderation.notificationsEmpty')}</p>
        <Link className="button button-soft" to="/mina-bidrag">{t('moderation.contributions')}</Link>
      </div>
    </div>}
    {read.isError && <p role="alert">{t('moderation.saveError')}</p>}
    <ul className="moderation-list">{list.data?.items.map(item => <li key={item.id} data-unread={!item.readAt}>
      <p className="moderation-meta">{moderationDate(item.createdAt)}</p>
      <h2>{item.title}</h2>
      <p className="notification-body">{item.body}</p>
      <div className="moderation-actions">
        <Link className="button button-quiet moderation-target" to="/rapportera">{t('moderation.appeal')}</Link>
        {!item.readAt && <button className="button moderation-primary" type="button" disabled={read.isPending}
          onClick={() => read.mutate(item.id)}>{t('moderation.read')}</button>}
      </div>
    </li>)}</ul>
    <Paging page={page} hasMore={list.data?.hasMore} onPage={setPage} />
  </>;
}

interface Contribution { id: string; name: string; status: Status; reason?: string; url?: string; kind?: CorrectionKind }
export function ContributionsPage() {
  const { t } = useTranslation();
  const title = t('moderation.contributions');
  useDocumentTitle(title, '/mina-bidrag');
  return <AccountLayout title={title}>
    <SignedIn>{user => <Contributions key={user.id} userId={user.id} />}</SignedIn>
  </AccountLayout>;
}

function Contributions({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const list = useQuery({
    queryKey: ['my-contributions', userId],
    queryFn: ({ signal }) => api<{ places: Contribution[]; suggestions: Contribution[] }>('/api/me/contributions', { signal }),
  });
  return <>
    <QueryFeedback pending={list.isPending} error={list.isError} />
    {list.data && (['places', 'suggestions'] as const).map(type => <section key={type}>
      <h2>{t(type === 'places' ? 'moderation.submissions' : 'moderation.suggestions')}</h2>
      {list.data[type].length === 0 ? <p>{t('moderation.empty')}</p> : <ul className="moderation-list">
        {list.data[type].map(item => {
          const href = placeLink(item.url);
          return <li key={item.id}>
            <h3>{href ? <Link to={href}>{item.name}</Link> : item.name}</h3>
            {item.kind && <p>{t(`moderation.correction.${item.kind}`)}</p>}
            <p>{t(`moderation.status.${item.status}`)}</p>
            {item.reason && <p>{item.reason}</p>}
          </li>;
        })}
      </ul>}
    </section>)}
  </>;
}
