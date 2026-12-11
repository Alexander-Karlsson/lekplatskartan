import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { AppRoutes } from './AppRoutes';
import { PwaControls } from './pwa/PwaControls';
import { OfflineFavoritesSync } from './pwa/OfflineFavoritesSync';
import './i18n';
import './styles/fonts/inter.css';
import './styles.css';

const queryClient = new QueryClient();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <PwaControls />
        {import.meta.env.PROD && 'serviceWorker' in navigator && <OfflineFavoritesSync />}
        <AppRoutes />
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);
