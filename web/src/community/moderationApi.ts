import { api } from '../accounts/api';

export const reportReasons = ['olagligt', 'visar_barn', 'personuppgifter', 'upphovsratt', 'spam', 'felaktig_info', 'olampligt', 'annat'] as const;
export type ReportReason = typeof reportReasons[number];
export type ReportType = 'place' | 'photo' | 'review' | 'user';
export type QueueType = ReportType | 'suggestion' | 'report';
export type CorrectionKind = 'wrong_location' | 'closed' | 'duplicate' | 'tag' | 'name' | 'other';
export type Decision = 'approve' | 'reject' | 'hide' | 'restore' | 'dismiss' | 'ban' | 'blur';
export type AuditAction = Decision | 'auto_hide' | 'auto_accept' | 'auto_publish';
export type Status = 'open' | 'active' | 'pending' | 'post_moderation' | 'hidden' | 'temporarily_hidden' | 'approved' |
  'accepted' | 'rejected' | 'actioned' | 'dismissed' | 'published';

export const uuid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

export function placeLink(url?: string | null) {
  return url && (/^\/lekplats\/[a-z0-9-]+\/[a-z0-9-]+$/i.test(url) || url === '/mina-bidrag') ? url : undefined;
}

export function previewLink(id: string) {
  return uuid.test(id) ? `/api/moderation/photos/${id}/preview` : undefined;
}

export interface Page<T> { items: T[]; hasMore: boolean }
export interface Notification { id: string; title: string; body: string; readAt: string | null; createdAt: string }
export function notificationsQuery(userId?: string, page = 1) {
  return {
    queryKey: ['notifications', userId, page],
    enabled: Boolean(userId),
    queryFn: ({ signal }: { signal: AbortSignal }) => api<Page<Notification> & { unread: number }>(
      `/api/me/notifications?page=${page}`, { signal }),
    refetchInterval: 30000,
  };
}
