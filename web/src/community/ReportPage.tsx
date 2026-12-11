import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { AccountLayout } from '../accounts/AccountLayout';
import { api } from '../accounts/api';
import { useAuth } from '../accounts/auth';
import { ReportForm } from './ReportDialog';
import { useDocumentTitle } from './useDocumentTitle';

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
