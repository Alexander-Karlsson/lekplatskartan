import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { withReturnUrl } from '../accounts/api';
import type { PlaceDetails } from '../places';
import { refreshContributions, setVote, type TagRow, type VoteValue } from './api';
import { quickTags } from './PlaceFilters';

const choices = { yes: 'voteYes', no: 'voteNo', unknown: 'voteUnknown' } as const;

export function PlaceTags({ place, signedIn, authPending }: { place: PlaceDetails; signedIn: boolean; authPending?: boolean }) {
  const { t } = useTranslation();
  const [expanded, setExpanded] = useState(false);
  const title = useId();
  const rowsId = useId();
  const rows = place.tags ?? [];
  const visible = rows.filter(row => expanded || row.osm || row.users.total || quickTags.includes(row.key));

  return <section className="tag-section" aria-labelledby={title}>
    <h4 id={title}>{t('community.tags')}</h4>
    <ul className="tag-rows" id={rowsId}>
      {visible.map(row => <TagVote key={row.key} placeId={place.id} row={row}
        current={place.myVotes?.[row.key]} signedIn={signedIn} authPending={authPending} />)}
    </ul>
    {visible.length < rows.length || expanded ? <button className="button button-quiet" type="button"
      aria-expanded={expanded} aria-controls={rowsId} onClick={() => setExpanded(!expanded)}>
      {t(expanded ? 'community.fewerTags' : 'community.allTags')}
    </button> : null}
  </section>;
}

export function TagVote({ placeId, row, current, signedIn, authPending }: {
  placeId: string; row: TagRow; current?: VoteValue; signedIn: boolean; authPending?: boolean;
}) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const location = useLocation();
  const label = useId();
  const [prompt, setPrompt] = useState(false);
  const users = row.users;
  const answered = users.yes + users.no;
  const consensusText = t('community.sourceUsers', { yes: users.yes, answered });
  const action = useMutation({
    mutationFn: (next: VoteValue | null) => setVote(placeId, row.key, next),
    onSuccess: () => refreshContributions(client, placeId),
  });

  function vote(next: VoteValue | null) {
    if (signedIn) action.mutate(next);
    else setPrompt(true);
  }

  return <li className="tag-row">
    <strong id={label}>{row.labelSv}</strong>
    <p className="tag-source">{t('community.sourceOsm', {
      value: row.osm ? t(`community.${choices[row.osm]}`) : t('community.noOsmData'),
    })}</p>
    <div className="tag-source tag-community" aria-live="polite">
      <p>{consensusText}</p>
      {answered > 0 && <meter min={0} max={answered} value={users.yes} aria-label={consensusText} />}
      {users.unknown > 0 && <small>{t('community.uncertainty', { count: users.unknown })}</small>}
    </div>
    <div className="tag-vote-actions">
      <div className="tag-segments" role="group" aria-labelledby={label}>
        {(Object.keys(choices) as VoteValue[]).map(value =>
          <button type="button" key={value} aria-pressed={current === value} disabled={action.isPending || authPending}
            onClick={() => vote(value)}>{t(`community.${choices[value]}`)}</button>)}
      </div>
      {users.consensus === 'yes' && current !== 'yes' && <button className="button button-soft" type="button"
        disabled={action.isPending || authPending} onClick={() => vote('yes')}>{t('community.voteConfirm')}</button>}
      {current && <button className="button button-quiet" type="button" disabled={action.isPending}
        onClick={() => vote(null)}>{t('community.voteRetract')}</button>}
    </div>
    {prompt && !signedIn && <Link className="button button-soft tag-login"
      to={withReturnUrl('/logga-in', location.pathname + location.search)}>{t('community.voteLogin')}</Link>}
    {action.isError && <p className="panel-note" role="alert">{t('community.voteError')}</p>}
  </li>;
}
