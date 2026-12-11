import { useTranslation } from 'react-i18next';
import type { PlaceDetails } from '../places';

export function PlaceCard({ place }: { place: PlaceDetails }) {
  const { t } = useTranslation();
  const labels = t('factLabels', { returnObjects: true });
  const values = t('factValues', { returnObjects: true });

  return (
    <article className="place-card">
      <h3>{place.name}</h3>
      <p>{[t(`kinds.${place.kind}`), place.municipalityName || place.municipalityCode].filter(Boolean).join(' · ')}</p>
      {place.facts.map(group => (
        <section key={`${group.source}/${group.sourceRef}/${group.license}/${group.attribution}`}>
          <h4>{group.source === 'osm' ? t('osmFacts') : t('sourceFacts', { source: group.attribution })}</h4>
          <dl>
            {group.values.filter(fact => group.source !== 'osm' || fact.key !== 'name').map(fact => (
              <div key={fact.key}>
                <dt>{labels[fact.key.replace(':', '_') as keyof typeof labels] ??
                  (fact.key.startsWith('playground:') ? t('equipment', { item: fact.key.slice(11) }) : fact.key)}</dt>
                <dd>{values[fact.value as keyof typeof values] ?? fact.value}</dd>
              </div>
            ))}
          </dl>
          {group.source !== place.source && <small>{group.attribution} ({group.license})</small>}
        </section>
      ))}
      <a href={place.directionsUrl} target="_blank" rel="noopener noreferrer">{t('directions')}</a>
      <small>{place.sourceAttribution} ({place.sourceLicense})</small>
    </article>
  );
}
