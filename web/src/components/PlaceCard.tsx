import { Navigation } from 'lucide-react';
import { PlaceIcon } from './PlaceIcon';
import { useTranslation } from 'react-i18next';
import type { PlaceDetails } from '../places';

export function PlaceCard({ place, favoriteAction }: { place: PlaceDetails; favoriteAction?: React.ReactNode }) {
  const { t } = useTranslation();
  const labels = t('factLabels', { returnObjects: true });
  const values = t('factValues', { returnObjects: true });

  return (
    <article className="place-card">
      <div className="place-card-title">
        <PlaceIcon kind={place.kind} />
        <div>
          <h3>{place.name}</h3>
          <p>{[t(`kinds.${place.kind}`), place.municipalityName || place.municipalityCode].filter(Boolean).join(' · ')}</p>
        </div>
      </div>
      {favoriteAction}
      {place.facts.map(group => (
        <section className="fact-group" key={`${group.source}/${group.sourceRef}/${group.license}/${group.attribution}`}>
          <h4>{group.source === 'osm' ? t('osmFacts') : t('sourceFacts', { source: group.attribution })}</h4>
          <dl>
            {group.values.filter(fact => group.source !== 'osm' || fact.key !== 'name').map(fact => (
              <div className="fact" key={fact.key}>
                <dt>{labels[fact.key.replace(':', '_') as keyof typeof labels] ??
                  (fact.key.startsWith('playground:') ? t('equipment', { item: fact.key.slice(11) }) : fact.key)}</dt>
                <dd>{values[fact.value as keyof typeof values] ?? fact.value}</dd>
              </div>
            ))}
          </dl>
          {group.source !== place.source && <small className="source-note">{group.attribution} ({group.license})</small>}
        </section>
      ))}
      <a className="directions" href={place.directionsUrl} target="_blank" rel="noopener noreferrer"><Navigation size={17} aria-hidden="true" />{t('directions')}</a>
      <small className="source-note">{place.sourceAttribution} ({place.sourceLicense})</small>
    </article>
  );
}
