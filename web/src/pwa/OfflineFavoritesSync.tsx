import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useSyncExternalStore } from 'react';
import { favoritesQuery, useAuth } from '../accounts/auth';
import { useOffline } from './useOffline';

function subscribe(onChange: () => void) {
  navigator.serviceWorker.addEventListener('controllerchange', onChange);
  return () => navigator.serviceWorker.removeEventListener('controllerchange', onChange);
}

export function OfflineFavoritesSync() {
  const { user } = useAuth();
  const offline = useOffline();
  const controlled = useSyncExternalStore(subscribe, () => !!navigator.serviceWorker.controller);
  const client = useQueryClient();
  const accountId = controlled && !offline ? user?.id : undefined;

  useQuery({
    ...favoritesQuery(accountId),
    // Also fetch when the first worker takes over after the page has loaded.
    staleTime: 0,
    refetchOnWindowFocus: false,
  });

  useEffect(() => {
    if (!controlled) {
      const firstControl = () => { void client.invalidateQueries({ queryKey: ['place'] }); };
      navigator.serviceWorker.addEventListener('controllerchange', firstControl, { once: true });
      return () => navigator.serviceWorker.removeEventListener('controllerchange', firstControl);
    }
  }, [client, controlled]);
  return null;
}
