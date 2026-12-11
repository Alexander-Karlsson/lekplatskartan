import { Route, Routes } from 'react-router';
import { ConfirmPage, ForgotPage, LoginPage, RegisterPage, ResetPage } from './accounts/AuthPages';
import { FavoritesPage } from './accounts/Favorites';
import { ProfilePage } from './accounts/ProfilePage';
import { PrivacyPage, TermsPage } from './accounts/PolicyPages';
import { MunicipalityPage } from './community/MunicipalityPage';
import { ModeratorPhotos } from './photos/ModeratorPhotos';
import { App } from './App';
import { ContributionsPage, NotificationsPage } from './community/CommunityPages';
import { ModeratorPage } from './community/ModeratorPage';
import { ReportPage } from './community/ReportDialog';

export function AppRoutes() {
  return <Routes>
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
  </Routes>;
}
