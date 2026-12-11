import { lazy, Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { Route, Routes, useLocation } from 'react-router';
import { ErrorPage, RouteErrorBoundary } from './components/ErrorPage';

const ConfirmPage = lazy(() => import('./accounts/AuthPages').then(module => ({ default: module.ConfirmPage })));
const ForgotPage = lazy(() => import('./accounts/AuthPages').then(module => ({ default: module.ForgotPage })));
const LoginPage = lazy(() => import('./accounts/AuthPages').then(module => ({ default: module.LoginPage })));
const RegisterPage = lazy(() => import('./accounts/AuthPages').then(module => ({ default: module.RegisterPage })));
const ResetPage = lazy(() => import('./accounts/AuthPages').then(module => ({ default: module.ResetPage })));
const FavoritesPage = lazy(() => import('./accounts/Favorites').then(module => ({ default: module.FavoritesPage })));
const ProfilePage = lazy(() => import('./accounts/ProfilePage').then(module => ({ default: module.ProfilePage })));
const PrivacyPage = lazy(() => import('./accounts/PolicyPages').then(module => ({ default: module.PrivacyPage })));
const TermsPage = lazy(() => import('./accounts/PolicyPages').then(module => ({ default: module.TermsPage })));
const MunicipalityPage = lazy(() => import('./community/MunicipalityPage').then(module => ({ default: module.MunicipalityPage })));
const ModeratorPhotos = lazy(() => import('./photos/ModeratorPhotos').then(module => ({ default: module.ModeratorPhotos })));
const App = lazy(() => import('./App').then(module => ({ default: module.App })));
const ContributionsPage = lazy(() => import('./community/CommunityPages').then(module => ({ default: module.ContributionsPage })));
const NotificationsPage = lazy(() => import('./community/CommunityPages').then(module => ({ default: module.NotificationsPage })));
const ModeratorPage = lazy(() => import('./community/ModeratorPage').then(module => ({ default: module.ModeratorPage })));
const ReportPage = lazy(() => import('./community/ReportPage').then(module => ({ default: module.ReportPage })));
const RoundPage = lazy(() => import('./round/RoundPage').then(module => ({ default: module.RoundPage })));

export function AppRoutes() {
  const { t } = useTranslation();
  const { key } = useLocation();
  return <RouteErrorBoundary locationKey={key}>
    <Suspense fallback={<main className="route-loading"><p role="status">{t('pwa.loadingPage')}</p></main>}>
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
        <Route path="/rapportera" element={<ReportPage />} />
        <Route path="/notiser" element={<NotificationsPage />} />
        <Route path="/mina-bidrag" element={<ContributionsPage />} />
        <Route path="/moderering" element={<ModeratorPage />} />
        <Route path="/moderering/logg" element={<ModeratorPage audit />} />
        <Route path="/moderering/foton" element={<ModeratorPhotos />} />
        <Route path="/profil" element={<ProfilePage />} />
        <Route path="/favoriter" element={<FavoritesPage />} />
        <Route path="/integritet" element={<PrivacyPage />} />
        <Route path="/villkor" element={<TermsPage />} />
        <Route path="/runda" element={<RoundPage />} />
        <Route path="*" element={<ErrorPage kind="route" />} />
      </Routes>
    </Suspense>
  </RouteErrorBoundary>;
}
