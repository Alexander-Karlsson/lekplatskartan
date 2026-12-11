import { lazy, Suspense, useEffect, useState, type ComponentProps } from 'react';
import './map-loading.css';

const MapView = lazy(() => import('./MapView').then(module => ({ default: module.MapView })));

export function LazyMapView(props: ComponentProps<typeof MapView>) {
  const [ready, setReady] = useState(false);

  useEffect(() => {
    let paint = 0;
    let idle: number | undefined;
    const frame = requestAnimationFrame(() => {
      // Let the place panel paint before downloading and mounting the map.
      paint = requestAnimationFrame(() => {
        if (typeof requestIdleCallback === 'function') {
          idle = requestIdleCallback(() => setReady(true), { timeout: 500 });
        } else {
          setReady(true);
        }
      });
    });
    return () => {
      cancelAnimationFrame(frame);
      cancelAnimationFrame(paint);
      if (idle !== undefined) cancelIdleCallback(idle);
    };
  }, []);

  const fallback = <div className="map map-loading" aria-hidden="true" />;
  if (!ready) return fallback;
  return <Suspense fallback={fallback}>
    <MapView {...props} />
  </Suspense>;
}
