import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { LocateFixed, Plus } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { api, ApiError, mutate } from '../accounts/api';
import type { Kind, Position } from '../places';
import { useTags } from './api';
import { placeLink } from './moderationApi';

const kinds: Kind[] = ['playground', 'indoor_play', 'splash_pad', 'activity'];
interface Duplicate { id: string | null; name: string; distance: number; url: string | null }
interface PlaceInput { name: string; kind: Kind; description: string; lat: number; lon: number; confirmNotDuplicate: boolean; tags: Record<string, string> }

export function coordinatePair(lon: string, lat: string): Position | null {
  const x = Number(lon.replace(',', '.'));
  const y = Number(lat.replace(',', '.'));
  return lon.trim() && lat.trim() && Math.abs(x) <= 180 && Math.abs(y) <= 90 ? [x, y] : null;
}

export function Coordinates({ lat, lon, onChange }: { lat: string; lon: string; onChange: (lon: string, lat: string) => void }) {
  const { t } = useTranslation();
  return <div className="coordinate-fields">
    <label>{t('moderation.lat')}<input name="lat" inputMode="decimal" value={lat}
      onChange={event => onChange(lon, event.target.value)} /></label>
    <label>{t('moderation.lon')}<input name="lon" inputMode="decimal" value={lon}
      onChange={event => onChange(event.target.value, lat)} /></label>
  </div>;
}

export function AddPlaceButton({ onClick }: { onClick: () => void }) {
  const { t } = useTranslation();
  return <button className="button moderation-primary add-place-button" type="button" onClick={onClick}>
    <Plus size={19} aria-hidden="true" />{t('moderation.add')}
  </button>;
}

export function AddPlace({ lat, lon, onChange, onLocate, locationError, onClose }: {
  lat: string; lon: string; onChange: (lon: string, lat: string) => void; onLocate: () => void;
  locationError: boolean; onClose: () => void;
}) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [step, setStep] = useState<'pick' | 'form' | 'done'>('pick');
  const [invalid, setInvalid] = useState(false);
  const [confirmedAt, setConfirmed] = useState<string>();
  const coordinatesKey = `${lon}/${lat}`;
  const confirmed = confirmedAt === coordinatesKey;
  const [name, setName] = useState('');
  const [kind, setKind] = useState<Kind>('playground');
  const [description, setDescription] = useState('');
  const [tagAnswers, setTagAnswers] = useState<Record<string, string>>({});
  const heading = useRef<HTMLHeadingElement>(null);
  const coordinate = coordinatePair(lon, lat);
  useEffect(() => { heading.current?.focus(); }, [step]);
  const check = useQuery({
    queryKey: ['place-duplicates', lat, lon],
    enabled: step === 'form' && Boolean(coordinate),
    queryFn: ({ signal }) => api<Duplicate[]>(
      `/api/places/duplicates?${new URLSearchParams({ lat: String(coordinate?.[1]), lon: String(coordinate?.[0]) })}`, { signal }),
  });
  const tags = useTags();
  const create = useMutation({
    mutationFn: (body: PlaceInput) => mutate<{ id: string; status: 'pending' | 'active' }>('/api/places', 'POST', body),
    onSuccess: () => {
      setStep('done');
      void client.invalidateQueries({ queryKey: ['places'] });
      void client.invalidateQueries({ queryKey: ['my-contributions'] });
    },
    onError: error => {
      if (error instanceof ApiError && error.status === 409 && Array.isArray(error.problem?.duplicates)) {
        client.setQueryData(['place-duplicates', lat, lon], error.problem.duplicates);
        setConfirmed(undefined);
      }
    },
  });
  const duplicates = check.data ?? [];
  const requiresConfirmation = duplicates.length > 0;
  const duplicateConflict = create.error instanceof ApiError && create.error.status === 409;

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setInvalid(true);
    if (!coordinate || !name.trim() || requiresConfirmation && !confirmed) return;
    create.mutate({ name: name.trim(), kind, description, lon: coordinate[0], lat: coordinate[1],
      confirmNotDuplicate: confirmed, tags: Object.fromEntries(Object.entries(tagAnswers).filter(([, value]) => value)) });
  }

  return <section className="add-place-panel glass glass-strong" aria-labelledby="add-place-heading"
    onKeyDown={event => { if (event.key === 'Escape' && !create.isPending) onClose(); }}>
    <h2 id="add-place-heading" ref={heading} tabIndex={-1}>{t(step === 'pick' ? 'moderation.pick' : 'moderation.add')}</h2>
    {step === 'pick' && <form className="moderation-form" onSubmit={event => {
      event.preventDefault();
      setInvalid(!coordinate);
      if (coordinate) setStep('form');
    }}>
      <p>{t('moderation.pickHelp')}</p>
      <Coordinates lat={lat} lon={lon} onChange={(x, y) => { setInvalid(false); onChange(x, y); }} />
      {invalid && <p role="alert">{t('moderation.coordinatesError')}</p>}
      <button type="button" className="button button-quiet moderation-target" onClick={onLocate}>
        <LocateFixed size={18} aria-hidden="true" />{t('moderation.myLocation')}
      </button>
      {locationError && <p role="alert">{t('moderation.locationError')}</p>}
      <div className="moderation-actions">
        <button className="button moderation-primary">{t('moderation.next')}</button>
        <button type="button" className="button button-quiet moderation-target" onClick={onClose}>{t('moderation.cancel')}</button>
      </div>
    </form>}
    {step === 'form' && <form className="moderation-form" onSubmit={submit} noValidate>
      <label>{t('moderation.name')}<input name="name" value={name} onChange={event => setName(event.target.value)}
        required maxLength={120} aria-invalid={invalid && !name.trim()} /></label>
      {invalid && !name.trim() && <p role="alert">{t('moderation.nameError')}</p>}
      <label>{t('moderation.kind')}<select value={kind} onChange={event => setKind(event.target.value as Kind)}>
        {kinds.map(value => <option value={value} key={value}>{t(`kinds.${value}`)}</option>)}
      </select></label>
      <label>{t('moderation.description')}<textarea value={description} onChange={event => setDescription(event.target.value)}
        maxLength={2000} rows={2} /></label>
      {tags.data?.length ? <details>
        <summary>{t('moderation.initialTags')}</summary>
        <div className="add-place-tags">{tags.data.map(tag => <label key={tag.key}>{tag.labelSv}
          <select value={tagAnswers[tag.key] ?? ''} onChange={event => setTagAnswers({ ...tagAnswers, [tag.key]: event.target.value })}>
            <option value="">–</option>
            <option value="yes">{t('factValues.yes')}</option>
            <option value="no">{t('factValues.no')}</option>
          </select>
        </label>)}</div>
      </details> : null}
      {check.isFetching && <p role="status">{t('moderation.checking')}</p>}
      {requiresConfirmation && <fieldset className="duplicate-warning">
        <legend>{t('moderation.duplicate')}</legend>
        <ul>{duplicates.map((duplicate, index) => {
          const href = placeLink(duplicate.url);
          return <li key={duplicate.id ?? index}>
            {href ? <Link to={href} target="_blank" rel="noopener noreferrer">{duplicate.name}</Link> : duplicate.name}{' '}
            <span>({t('meters', { meters: duplicate.distance })})</span>
          </li>;
        })}</ul>
        <label className="moderation-choice"><input type="checkbox" checked={confirmed} required
          onChange={event => setConfirmed(event.target.checked ? coordinatesKey : undefined)} />{t('moderation.confirmDuplicate')}</label>
        {invalid && !confirmed && <p role="alert">{t('moderation.duplicateError')}</p>}
      </fieldset>}
      {create.isError && !duplicateConflict && <p role="alert">{t(create.error instanceof ApiError && create.error.status === 403
        ? 'moderation.forbidden' : 'moderation.saveError')}</p>}
      <div className="moderation-actions">
        <button className="button moderation-primary" disabled={create.isPending || check.isFetching}>{t('moderation.addSubmit')}</button>
        <button className="button button-quiet moderation-target" type="button" disabled={create.isPending}
          onClick={() => { setInvalid(false); setConfirmed(undefined); create.reset(); setStep('pick'); }}>{t('moderation.back')}</button>
      </div>
    </form>}
    {step === 'done' && <>
      <p role="status">{t(create.data?.status === 'active' ? 'moderation.activeThanks' : 'moderation.pendingThanks')}</p>
      <div className="moderation-actions">
        <Link className="button moderation-primary" to="/mina-bidrag">{t('moderation.contributions')}</Link>
        <button type="button" className="button button-quiet moderation-target" onClick={onClose}>{t('moderation.close')}</button>
      </div>
    </>}
  </section>;
}
