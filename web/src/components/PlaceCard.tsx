import { Navigation } from 'lucide-react';
import { PlaceIcon } from './PlaceIcon';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { ReportButton } from '../community/ReportDialog';
import { SuggestionButton } from '../community/SuggestionDialog';
import { PlaceTags } from '../community/PlaceTags';
import { PlaceReviews } from '../community/PlaceReviews';
import { PhotoGallery } from '../photos/PhotoGallery';
import { RatingSummary } from '../community/RatingSummary';
import { RoundAction } from '../round/RoundSelection';
import type { PlaceDetails } from '../places';

export function PlaceCard({ place, favoriteAction, signedIn = false, authPending }: {
  place: PlaceDetails; favoriteAction?: React.ReactNode; signedIn?: boolean; authPending?: boolean;
}) {
  const { t } = useTranslation();
  const labels = t('factLabels', { returnObjects: true });
  const values = t('factValues', { returnObjects: true });

  return (
    <article className="place-card">
      <div className="place-card-title">
        <PlaceIcon kind={place.kind} />
        <div>
          <h3>{place.name}</h3>
          <p>{t(`kinds.${place.kind}`)}</p>
        </div>
      </div>
      <div className="place-card-actions">
        <RatingSummary average={place.rating_avg} count={place.rating_count} empty={Boolean(place.tags)} />
        {favoriteAction}
        <RoundAction place={place} />
        {place.municipalitySlug && place.municipalityName &&
          <Link className="button button-quiet" to={`/lekplatser/${encodeURIComponent(place.municipalitySlug)}`}>
            {place.municipalityName}
          </Link>}
        {!place.municipalitySlug && place.municipalityName && <span>{place.municipalityName}</span>}
      </div>
      {place.description && <p>{place.description}</p>}
      <div className="moderation-actions">
        <SuggestionButton place={place} signedIn={signedIn} />
        <ReportButton targetType="place" targetId={place.id} signedIn={signedIn} />
      </div>
      <PhotoGallery placeId={place.id} placeName={place.name} signedIn={signedIn} authPending={authPending} />
      {place.tags && <>
        <PlaceTags place={place} signedIn={signedIn} authPending={authPending} />
        <PlaceReviews id={place.id} myReview={place.myReview} signedIn={signedIn} authPending={authPending} />
      </>}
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
