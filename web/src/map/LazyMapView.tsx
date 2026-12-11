import { lazy, Suspense, type ComponentProps } from 'react';
import { useTranslation } from 'react-i18next';

const MapView = lazy(() => import('./MapView').then(module => ({ default: module.MapView })));

export function LazyMapView(props: ComponentProps<typeof MapView>) {
  const { t } = useTranslation();
  return <Suspense fallback={<div className="map" aria-busy="true" aria-label={t('map')} />}>
    <MapView {...props} />
  </Suspense>;
}
