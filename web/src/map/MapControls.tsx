import { Compass, LocateFixed, Minus, Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

interface MapControlsProps {
  onZoomIn: () => void;
  onZoomOut: () => void;
  onLocate: () => void;
  onResetNorth: () => void;
  bearing: number;
  locating: boolean;
}

export function MapControls({ onZoomIn, onZoomOut, onLocate, onResetNorth, bearing, locating }: MapControlsProps) {
  const { t } = useTranslation();
  const zoomIn = t('mapControls.NavigationControl.ZoomIn');
  const zoomOut = t('mapControls.NavigationControl.ZoomOut');
  const locate = t('mapControls.GeolocateControl.FindMyLocation');
  const reset = t('mapControls.NavigationControl.ResetBearing');

  return <div className="map-tools" role="group" aria-label={t('mapTools')}>
    <div className="zoom-tools glass">
      <button type="button" onClick={onZoomIn} title={zoomIn} aria-label={zoomIn}><Plus size={21} /></button>
      <button type="button" onClick={onZoomOut} title={zoomOut} aria-label={zoomOut}><Minus size={21} /></button>
    </div>
    <button className="map-tool glass" type="button" disabled={locating} onClick={onLocate} title={locate} aria-label={locate}>
      <LocateFixed size={20} />
    </button>
    {Math.abs(bearing) > 0.1 && <button className="map-tool glass" type="button" onClick={onResetNorth}
      title={reset} aria-label={reset}><Compass size={21} style={{ rotate: `${-bearing}deg` }} /></button>}
  </div>;
}
