import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { api, ApiError, mutate, withReturnUrl } from '../accounts/api';
import { LazyMapView } from '../map/LazyMapView';
import { PhotoDialog } from '../photos/PhotoDialog';
import { emptyPlaces, type Bounds, type PlaceDetails } from '../places';
import { coordinatePair, Coordinates } from './AddPlace';
import { refreshContributions, useTags } from './api';
import { uuid, type CorrectionKind } from './moderationApi';

const kinds: CorrectionKind[] = ['name', 'wrong_location', 'closed', 'duplicate', 'tag', 'other'];

export function SuggestionButton({ place, signedIn }: { place: PlaceDetails; signedIn: boolean }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const location = useLocation();
  return <>
    <button className="button button-quiet moderation-target" type="button" onClick={() => setOpen(true)}>
      {t('moderation.suggest')}
    </button>
    {open && <PhotoDialog title={t('moderation.suggest')} onClose={() => setOpen(false)}>
      {signedIn ? <SuggestionForm place={place} /> : <>
        <p>{t('moderation.suggestLogin')}</p>
        <Link className="button moderation-primary"
          to={withReturnUrl('/logga-in', location.pathname + location.search)}>{t('account.login')}</Link>
      </>}
    </PhotoDialog>}
  </>;
}

function SuggestionForm({ place }: { place: PlaceDetails }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const group = useId();
  const [kind, setKind] = useState<CorrectionKind>('name');
  const [latitude, setLatitude] = useState(String(place.lat));
  const [longitude, setLongitude] = useState(String(place.lon));
  const [search, setSearch] = useState('');
  const [invalid, setInvalid] = useState(false);
  const tags = useTags();
  const points = useQuery({
    queryKey: ['suggestion-search', search],
    enabled: kind === 'duplicate' && search.trim().length >= 2,
    queryFn: ({ signal }) => api<{ id: string; name: string; municipality?: string; slug: string }[]>(
      `/api/places/search?${new URLSearchParams({ q: search })}`, { signal }),
  });
  const results = points.data?.filter(p => p.id !== place.id) ?? [];
  const suggestion = useMutation({
    mutationFn: (body: { kind: CorrectionKind; payload: Record<string, unknown>; comment: string }) =>
      mutate<{ status: string }>(`/api/places/${encodeURIComponent(place.id)}/suggestions`, 'POST', body),
    onSuccess: async () => {
      await refreshContributions(client, place.id);
      await client.invalidateQueries({ queryKey: ['my-contributions'] });
    },
  });
  const pin = coordinatePair(longitude, latitude);
  const bounds: Bounds = [Math.max(-180, place.lon - .003), Math.max(-90, place.lat - .002),
    Math.min(180, place.lon + .003), Math.min(90, place.lat + .002)];

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const get = (key: string) => String(form.get(key) ?? '').trim();
    const payload = {
      name: { name: get('name') },
      wrong_location: { lat: pin?.[1], lon: pin?.[0] },
      closed: {},
      duplicate: { duplicateOf: get('duplicateOf') },
      tag: { tagKey: get('tagKey'), value: get('value') },
      other: { text: get('text') },
    }[kind];
    const valid = event.currentTarget.checkValidity() && (kind === 'wrong_location' ? Boolean(pin) :
      kind === 'duplicate' ? uuid.test(get('duplicateOf')) : Object.values(payload).every(Boolean));
    setInvalid(!valid);
    if (valid) suggestion.mutate({ kind, payload, comment: get('comment') });
  }

  if (suggestion.isSuccess) return <p role="status">{t(suggestion.data.status === 'accepted'
    ? 'moderation.suggestionAccepted' : 'moderation.suggestionSent')}</p>;
  return <form className="moderation-form" onSubmit={submit} noValidate>
    <fieldset className="moderation-options">
      <legend>{t('moderation.suggestKind')}</legend>
      {kinds.map(value => <label className="moderation-choice" key={value}>
        <input type="radio" name={group} value={value} checked={value === kind} onChange={() => { setKind(value); setInvalid(false); }} />
        {t(`moderation.correction.${value}`)}
      </label>)}
    </fieldset>
    {kind === 'name' && <label>{t('moderation.newName')}<input name="name" required maxLength={120} /></label>}
    {kind === 'wrong_location' && <>
      <div className="suggestion-map">
        <LazyMapView initialBounds={bounds} mobile={false} compact features={emptyPlaces} target={null} onViewport={() => {}}
          onSelect={() => {}} onRotate={() => {}} pick={{ position: pin, onPick: ([lon, lat]) => {
            setLatitude(lat.toFixed(6)); setLongitude(lon.toFixed(6));
          } }} />
      </div>
      <Coordinates lat={latitude} lon={longitude} onChange={(lon, lat) => { setLatitude(lat); setLongitude(lon); }} />
    </>}
    {kind === 'duplicate' && <>
      <label>{t('moderation.duplicateSearch')}<input type="search" value={search} maxLength={120}
        onChange={event => setSearch(event.target.value)} /></label>
      {points.isFetching && <p role="status">{t('moderation.loading')}</p>}
      {points.data && results.length === 0 && <p role="status">{t('moderation.duplicateNone')}</p>}
      {results.map(item => <label className="moderation-choice" key={item.id}>
        <input type="radio" name="duplicateOf" value={item.id} />
        {item.name}{item.municipality ? ` · ${item.municipality}` : ''} ({item.slug})
      </label>)}
    </>}
    {kind === 'tag' && <div className="coordinate-fields">
      <label>{t('moderation.tag')}<select name="tagKey" required>
        {tags.data?.map(tag => <option value={tag.key} key={tag.key}>{tag.labelSv}</option>)}
      </select></label>
      <label>{t('moderation.answer')}<select name="value"><option value="yes">{t('factValues.yes')}</option>
        <option value="no">{t('factValues.no')}</option><option value="unknown">{t('community.voteUnknown')}</option>
      </select></label>
    </div>}
    {kind === 'other' && <label>{t('moderation.otherText')}<textarea name="text" required maxLength={2000} rows={3} /></label>}
    <label>{t('moderation.comment')}<textarea name="comment" maxLength={2000} rows={2} /></label>
    {invalid && <p role="alert">{t('moderation.suggestionError')}</p>}
    {suggestion.isError && <p role="alert">{t(suggestion.error instanceof ApiError && suggestion.error.status === 403
      ? 'moderation.forbidden' : suggestion.error instanceof ApiError && suggestion.error.status === 409
        ? 'moderation.conflict' : 'moderation.saveError')}</p>}
    <button className="button moderation-primary" disabled={suggestion.isPending}>{t('moderation.send')}</button>
  </form>;
}
