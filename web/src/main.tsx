import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter, Route, Routes } from 'react-router';
import { ConfirmPage, ForgotPage, LoginPage, RegisterPage, ResetPage } from './accounts/AuthPages';
import { FavoritesPage } from './accounts/Favorites';
import { ProfilePage } from './accounts/ProfilePage';
import { PrivacyPage, TermsPage } from './accounts/PolicyPages';
import { MunicipalityPage } from './community/MunicipalityPage';
import { ModeratorPhotos } from './photos/ModeratorPhotos';
import { App } from './App';
import './i18n';
import '@fontsource-variable/inter';
import './styles.css';

const queryClient = new QueryClient();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <Routes>
          <Route path="/" element={<App />}>
            <Route index />
            <Route path="lekplats/:kommun/:slug" />
          </Route>
          <Route path="/lekplatser/:kommun" element={<MunicipalityPage />} />
          <Route path="/logga-in" element={<LoginPage />} />
          <Route path="/registrera" element={<RegisterPage />} />
          <Route path="/bekrafta-epost" element={<ConfirmPage />} />
          <Route path="/glomt-losenord" element={<ForgotPage />} />
          <Route path="/aterstall-losenord" element={<ResetPage />} />
          <Route path="/moderering/foton" element={<ModeratorPhotos />} />
          <Route path="/profil" element={<ProfilePage />} />
          <Route path="/favoriter" element={<FavoritesPage />} />
          <Route path="/integritet" element={<PrivacyPage />} />
          <Route path="/villkor" element={<TermsPage />} />
        </Routes>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);
