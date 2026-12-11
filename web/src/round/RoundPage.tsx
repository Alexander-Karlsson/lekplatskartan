import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AccountLayout } from '../accounts/AccountLayout';
import { useDocumentTitle } from '../community/useDocumentTitle';
import { moveRoundStop, removeRoundStop, useRoundStops } from './roundStore';
import { maxRoundStops, walkingDirections } from './walkingDirections';

export function RoundPage() {
  const { t } = useTranslation();
  const stops = useRoundStops();
  const url = walkingDirections(stops);
  const title = t('round.title');
  useDocumentTitle(title, '/runda');

  return <AccountLayout title={title}>
    {stops.length ? <>
      <ol className="round-stops">
        {stops.map((stop, index) => <li key={stop.id}>
          <strong>{stop.name}</strong>
          <div className="round-actions">
            <button type="button" className="button button-quiet" disabled={index === 0}
              aria-label={t('round.moveUpLabel', { name: stop.name })}
              onClick={() => moveRoundStop(stop.id, -1)}>{t('round.moveUp')}</button>
            <button type="button" className="button button-quiet" disabled={index === stops.length - 1}
              aria-label={t('round.moveDownLabel', { name: stop.name })}
              onClick={() => moveRoundStop(stop.id, 1)}>{t('round.moveDown')}</button>
            <button type="button" className="button button-quiet"
              aria-label={t('round.removeLabel', { name: stop.name })}
              onClick={() => removeRoundStop(stop.id)}>{t('round.remove')}</button>
          </div>
        </li>)}
      </ol>
      {stops.length < 2 && <p>{t('round.minimum')}</p>}
      {stops.length > maxRoundStops && <p role="status">{t('round.limit', { count: maxRoundStops })}</p>}
      {url
        ? <a className="button button-soft" href={url} target="_blank" rel="noopener noreferrer">{t('round.open')}</a>
        : <button className="button button-soft" type="button" disabled>{t('round.open')}</button>}
    </> : <p>{t('round.empty')}</p>}
    <Link className="button button-quiet" to="/">{t('account.toMap')}</Link>
  </AccountLayout>;
}
