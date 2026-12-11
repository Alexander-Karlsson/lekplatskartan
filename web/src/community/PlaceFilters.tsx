import { SlidersHorizontal } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { placeIcons } from '../components/PlaceIcon';
import { noFilters, type FactFilter, type Filters, type Kind } from '../places';
import { useTags, type Tag } from './api';

const kinds: Kind[] = ['playground', 'indoor_play', 'splash_pad'];
const facts: FactFilter[] = ['wheelchair', 'lit'];
export const quickTags = ['fenced', 'toilet', 'shade', 'swings', 'sandbox', 'age_0_2'];

export function PlaceFilters({ filters, onChange }: { filters: Filters; onChange: (filters: Filters) => void }) {
  const { t } = useTranslation();
  const chips = useRef<HTMLDivElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  const tags = useTags();
  const selected = filters.tags ?? [];
  const count = filters.kinds.length + filters.facts.length + selected.length + Number(Boolean(filters.minRating));
  const taxonomy = Array.isArray(tags.data) ? tags.data : [];
  const groups = new Map<string, Tag[]>();
  for (const tag of taxonomy) {
    const group = groups.get(tag.group);
    if (group) group.push(tag);
    else groups.set(tag.group, [tag]);
  }

  useEffect(() => {
    const rail = chips.current;
    if (!rail) return;
    const update = () => {
      rail.toggleAttribute('data-scroll-start', rail.scrollLeft > 1);
      rail.toggleAttribute('data-scroll-end', rail.scrollLeft < rail.scrollWidth - rail.clientWidth - 1);
    };
    update();
    rail.addEventListener('scroll', update, { passive: true });
    const resize = typeof ResizeObserver === 'undefined' ? undefined : new ResizeObserver(update);
    resize?.observe(rail);
    return () => {
      resize?.disconnect();
      rail.removeEventListener('scroll', update);
    };
  }, [taxonomy.length, count]);

  function toggle<T>(values: T[], value: T) {
    return values.includes(value) ? values.filter(item => item !== value) : [...values, value];
  }

  function tagChip(tag: Tag) {
    return <button type="button" className="chip glass" key={tag.key} aria-pressed={selected.includes(tag.key)}
      onClick={() => onChange({ ...filters, tags: toggle(selected, tag.key) })}>{tag.labelSv}</button>;
  }

  return <div className="filter-rail community-filter-rail">
    <div className="filter-actions">
      <button type="button" className="chip glass glass-strong" aria-haspopup="dialog" onClick={() => dialog.current?.showModal()}>
        <SlidersHorizontal size={17} aria-hidden="true" />{t('community.moreFilters')}
        {count > 0 && <span className="filter-count" aria-label={t('community.activeFilters', { count })}>{count}</span>}
      </button>
      {count > 0 && <button className="chip glass glass-strong" type="button" onClick={() => onChange(noFilters)}>
        {t('community.clearFilters')}
      </button>}
    </div>
    <div ref={chips} className="chips" role="group" aria-label={t('filters')}>
      {quickTags.flatMap(key => taxonomy.filter(tag => tag.key === key)).map(tagChip)}
      {kinds.map(kind => {
        const Icon = placeIcons[kind];
        return <button type="button" className="chip glass" key={kind} aria-pressed={filters.kinds.includes(kind)}
          onClick={() => onChange({ ...filters, kinds: toggle(filters.kinds, kind) })}>
          <Icon size={16} aria-hidden="true" />{t(`kinds.${kind}`)}
        </button>;
      })}
      {facts.map(fact => {
        const Icon = placeIcons[fact];
        return <button type="button" className="chip glass" key={fact} aria-pressed={filters.facts.includes(fact)}
          onClick={() => onChange({ ...filters, facts: toggle(filters.facts, fact) })}>
          <Icon size={16} aria-hidden="true" />{t(`filterFacts.${fact}`)}
        </button>;
      })}
    </div>
    <dialog ref={dialog} className="filter-dialog glass glass-strong" aria-labelledby="filter-title">
      <div className="filter-dialog-header">
        <h2 id="filter-title">{t('community.moreFilters')}</h2>
        <button type="button" className="button button-quiet" onClick={() => dialog.current?.close()}>{t('community.closeFilters')}</button>
      </div>
      <label className="filter-rating">{t('community.filterRating')}
        <select value={filters.minRating ?? ''} onChange={event => {
          onChange({ ...filters, minRating: event.target.value ? Number(event.target.value) : undefined });
        }}>
          <option value="">{t('community.allRatings')}</option>
          <option value="3">3+</option>
          <option value="4">4+</option>
          <option value="4.5">4,5+</option>
          {filters.minRating && ![3, 4, 4.5].includes(filters.minRating) &&
            <option value={filters.minRating}>{filters.minRating.toLocaleString('sv-SE')}+</option>}
        </select>
      </label>
      {tags.isPending && <p role="status">{t('community.taxonomyLoading')}</p>}
      {tags.isError && <p role="alert">{t('community.taxonomyError')}</p>}
      {[...groups].map(([group, entries]) => <fieldset className="filter-group" key={group}>
        <legend>{group}</legend>
        <div>{entries.map(tagChip)}</div>
      </fieldset>)}
      <button type="button" className="button button-soft" disabled={count === 0} onClick={() => onChange(noFilters)}>
        {t('community.clearFilters')}
      </button>
    </dialog>
  </div>;
}
