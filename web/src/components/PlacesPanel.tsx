import { useTranslation } from 'react-i18next';
import { ApiStatus } from './ApiStatus';

export function PlacesPanel() {
  const { t } = useTranslation();

  return (
    <section className="places-panel" aria-labelledby="places-title">
      <h2 id="places-title">{t('places')}</h2>
      <p className="empty-state">{t('empty')}</p>
      <ApiStatus />
    </section>
  );
}
