import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { setRoundStop, useRoundStops, type RoundStop } from './roundStore';
import { hasCoordinates } from './walkingDirections';

export function RoundAction({ place }: { place: RoundStop }) {
  const { t } = useTranslation();
  const selected = useRoundStops().some(stop => stop.id === place.id);
  if (!hasCoordinates(place)) return null;
  return <>
    <button type="button" className="button button-soft" onClick={() => setRoundStop(place, !selected)}>
      {t(selected ? 'round.removeFromRound' : 'round.add')}
    </button>
    {selected && <Link className="button button-quiet" to="/runda">{t('round.view')}</Link>}
  </>;
}

export function RoundCheckbox({ place }: { place: RoundStop }) {
  const { t } = useTranslation();
  const selected = useRoundStops().some(stop => stop.id === place.id);
  if (!hasCoordinates(place)) return null;
  return <label className="round-checkbox">
    <input type="checkbox" checked={selected} onChange={event => setRoundStop(place, event.currentTarget.checked)} />
    <span aria-hidden="true">{t('round.checkbox')}</span>
    <span className="visually-hidden">{t('round.checkboxLabel', { name: place.name })}</span>
  </label>;
}
