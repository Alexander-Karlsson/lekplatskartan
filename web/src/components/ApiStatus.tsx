import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

function useApiStatus() {
  return useQuery({
    queryKey: ['api-status'],
    queryFn: async ({ signal }) => {
      const response = await fetch('/health', { signal });
      if (!response.ok) {
        throw new Error(`API returned ${response.status}`);
      }
      return true;
    },
    retry: false,
  }).status;
}

export function ApiStatus() {
  const { t } = useTranslation();
  const status = useApiStatus();

  return (
    <footer className="api-status" role="status" data-status={status}>
      <span className="status-dot" aria-hidden="true" />
      {t(`api.${status}`)}
    </footer>
  );
}
