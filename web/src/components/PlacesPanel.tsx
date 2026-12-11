import { useTranslation } from 'react-i18next';
import { distanceTo, type FactFilter, type Filters, type Kind, type PlaceFeature, type Position } from '../places';
import { ApiStatus } from './ApiStatus';

const kinds: Kind[] = ['playground', 'indoor_play', 'splash_pad'];
const facts: FactFilter[] = ['wheelchair', 'lit'];

export function PlaceFilters({ filters, onChange }: { filters: Filters; onChange: (filters: Filters) => void }) {
  const { t } = useTranslation();
  function toggle<T>(values: T[], value: T) {
    return values.includes(value) ? values.filter(item => item !== value) : [...values, value];
  }
  return (
    <div className="chips" role="group" aria-label={t('filters')}>
      {kinds.map(kind => <button type="button" className={`chip chip-${kind}`} key={kind} aria-pressed={filters.kinds.includes(kind)}
        onClick={() => onChange({ ...filters, kinds: toggle(filters.kinds, kind) })}>{t(`kinds.${kind}`)}</button>)}
      {facts.map(fact => <button type="button" className={`chip chip-${fact}`} key={fact} aria-pressed={filters.facts.includes(fact)}
        onClick={() => onChange({ ...filters, facts: toggle(filters.facts, fact) })}>{t(`filterFacts.${fact}`)}</button>)}
    </div>
  );
}

interface PanelProps {
  places?: PlaceFeature[];
  centre?: Position;
  distances?: Map<string, number>;
  truncated?: boolean;
  status?: 'pending' | 'error' | 'success';
  selectedId?: string;
  onSelect?: (place: PlaceFeature) => void;
  children?: React.ReactNode;
}

export function PlacesPanel({ places = [], centre, distances, truncated, status = 'success',
  selectedId, onSelect, children }: PanelProps) {
  const { t } = useTranslation();
  const sorted = centre && !distances ? [...places].sort((a, b) =>
    distanceTo(a.geometry.coordinates, centre) - distanceTo(b.geometry.coordinates, centre)) : places;
  return (
    <section className="places-panel" aria-labelledby="places-title">
      <div className="panel-heading">
        <h2 id="places-title">{t('places')}</h2>
      </div>
      {children}
      {status === 'pending' && <p className="panel-note" role="status">{t('loading')}</p>}
      {status === 'error' && <p className="panel-note" role="alert">{t('error')}</p>}
      {status === 'success' && (places.length === 0
        ? <p className="empty-state"><span className="kind-mark kind-playground" aria-hidden="true" />{t(distances ? 'nearbyEmpty' : 'empty')}</p>
        : <>
          <p className="result-count" role="status">{t(truncated ? 'countTruncated' : 'count', { count: places.length })}</p>
          <ul className="place-list">
            {sorted.slice(0, 50).map(place => {
              const { id, name, kind } = place.properties;
              const distance = distances?.get(id);
              return <li key={id}><button type="button" className="place-button" aria-pressed={id === selectedId} onClick={() => onSelect?.(place)}>
                <span className={`kind-mark kind-${kind}`} aria-hidden="true" />
                <span className="place-copy">
                  <strong>{name}</strong>
                  <span>{t(`kinds.${kind}`)}{distance !== undefined && ` · ${t('meters', { meters: Math.round(distance) })}`}</span>
                </span>
              </button></li>;
            })}
          </ul>
        </>)}
      <ApiStatus />
    </section>
  );
}
