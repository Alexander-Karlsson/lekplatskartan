import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { ApiError, withReturnUrl } from '../accounts/api';
import { refreshContributions, removeReview, saveReview, useReviews, type Age, type Review, type ReviewInput } from './api';
import { ReportButton } from './ReportDialog';
import { ReviewStars } from './RatingSummary';

const ages: Age[] = ['0_2', '2_4', '5_plus', 'mixed'];
const calendar = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Stockholm', year: 'numeric', month: '2-digit', day: '2-digit' });
const shortDate = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Stockholm', dateStyle: 'medium' });

export function PlaceReviews({ id, myReview, signedIn, authPending }: {
  id: string; myReview?: Review | null; signedIn: boolean; authPending?: boolean;
}) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const location = useLocation();
  const heading = useId();
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [message, setMessage] = useState<'reviewSaved' | 'reviewRemoved' | 'reviewConflict'>();
  const reviews = useReviews(id, page);
  const save = useMutation({
    mutationFn: (input: ReviewInput) => saveReview(id, input, myReview?.id),
    onSuccess: async () => {
      await refreshContributions(client, id);
      setEditing(false);
      setPage(1);
      setMessage('reviewSaved');
    },
    onError: async error => {
      if (error instanceof ApiError && error.status === 409) {
        setMessage('reviewConflict');
        await refreshContributions(client, id);
      }
    },
  });
  const remove = useMutation({
    mutationFn: () => removeReview(id, myReview!.id),
    onSuccess: async () => {
      await refreshContributions(client, id);
      setEditing(false);
      setConfirming(false);
      setPage(1);
      setMessage('reviewRemoved');
    },
  });
  const conflicting = save.error instanceof ApiError && save.error.status === 409;

  return <section className="place-reviews" aria-labelledby={heading}>
    <h4 id={heading}>{t('community.reviews')}</h4>
    {message && <p className="panel-note" role="status">{t(`community.${message}`)}</p>}
    {authPending && <p role="status">{t('community.authLoading')}</p>}
    {!signedIn && !authPending && <Link className="button button-soft review-action"
      to={withReturnUrl('/logga-in', location.pathname + location.search)}>{t('community.reviewLogin')}</Link>}
    {signedIn && <>
      {myReview && myReview.status !== 'published' && <p className="panel-note">{t('community.reviewHidden')}</p>}
      {!editing && <div className="review-actions">
        <button type="button" className="button button-soft" onClick={() => {
          save.reset();
          setMessage(undefined);
          setConfirming(false);
          setEditing(true);
        }}>{t(myReview ? 'community.editReview' : 'community.writeReview')}</button>
        {myReview && !confirming && <button type="button" className="button button-quiet" onClick={() => {
          setMessage(undefined);
          remove.reset();
          setConfirming(true);
        }}>{t('community.deleteReview')}</button>}
        {confirming && myReview && <div className="review-delete" role="group" aria-label={t('community.deleteReview')}>
          <button type="button" className="button review-danger" disabled={remove.isPending}
            onClick={() => remove.mutate()}>{t('community.deleteReview')}</button>
          <button type="button" className="button button-quiet" disabled={remove.isPending}
            onClick={() => setConfirming(false)}>{t('community.cancel')}</button>
        </div>}
      </div>}
      {remove.isError && <p className="panel-note" role="alert">{t('community.reviewDeleteError')}</p>}
      {editing && <ReviewForm key={myReview?.id ?? 'new'} initial={myReview} pending={save.isPending}
        error={save.isError && !conflicting} blocked={conflicting && !myReview}
        onSave={input => save.mutate(input)} onCancel={() => { setEditing(false); setMessage(undefined); }} />}
    </>}
    {reviews.isPending && <p role="status">{t('community.reviewsLoading')}</p>}
    {reviews.isError && <p className="panel-note" role="alert">{t('community.reviewsError')}</p>}
    {reviews.data && (reviews.data.items.length === 0 && page === 1
      ? <p className="panel-note">{t('community.reviewsEmpty')}</p>
      : <ul className="review-list">
        {reviews.data.items.map(review => <li className="review-item" key={review.id}>
          <div className="review-byline"><strong>{review.displayName}</strong>
            <time dateTime={review.createdAt}>{shortDate.format(new Date(review.createdAt))}</time>
            {review.userId && <details className="moderation-author-menu">
              <summary aria-label={t('moderation.authorOptions', { name: review.displayName })}>•••</summary>
              <ReportButton targetType="user" targetId={review.userId} signedIn={signedIn} />
            </details>}
          </div>
          <ReviewStars rating={review.rating} />
          <p className="review-text">{review.text}</p>
          <ReportButton targetType="review" targetId={review.id} signedIn={signedIn} />
          <div className="review-visit">
            {review.childAgeGroup && <span>{t(`community.ages.${review.childAgeGroup}`)}</span>}
            {review.visitedOn && <time dateTime={review.visitedOn}>{t('community.visitedOn', {
              date: shortDate.format(new Date(review.visitedOn)),
            })}</time>}
          </div>
        </li>)}
      </ul>)}
    {(page > 1 || reviews.data?.hasMore) && <div className="review-actions">
      {page > 1 && <button type="button" className="button button-quiet" onClick={() => setPage(current => current - 1)}>
        {t('community.previousReviews')}
      </button>}
      {reviews.data?.hasMore && <button type="button" className="button button-quiet" onClick={() => setPage(current => current + 1)}>
        {t('community.nextReviews')}
      </button>}
    </div>}
  </section>;
}

export function ReviewForm({ initial, pending, error, blocked, onSave, onCancel }: {
  initial?: Review | null; pending?: boolean; error?: boolean; blocked?: boolean;
  onSave: (input: ReviewInput) => void; onCancel: () => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const [rating, setRating] = useState(initial?.rating ?? 0);
  const [text, setText] = useState(initial?.text ?? '');
  const [age, setAge] = useState<Age | ''>(initial?.childAgeGroup ?? '');
  const [visit, setVisit] = useState(initial?.visitedOn ?? '');
  const [attempted, setAttempted] = useState(false);
  const today = calendar.format(new Date());
  const invalidText = !text.trim() || text.length > 2000;
  const invalidDate = visit > today;
  const showError = attempted && (!rating || invalidText || invalidDate);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setAttempted(true);
    if (!rating || invalidText || invalidDate) return;
    onSave({ rating, text: text.trim(), childAgeGroup: age || null, visitedOn: visit || null });
  }

  return <form className="review-form" onSubmit={submit} noValidate>
    <fieldset className="star-field" aria-describedby={showError ? `${id}-errors` : undefined}>
      <legend>{t('community.stars')}</legend>
      <div className="star-options">
        {[1, 2, 3, 4, 5].map(value => <label className="star-option" key={value}>
          <input type="radio" className="visually-hidden" name={`${id}-rating`}
            aria-label={t('community.star', { count: value })} checked={value === rating} disabled={pending}
            onChange={() => setRating(value)} />
          <span aria-hidden="true">{value <= rating ? '★' : '☆'}</span>
        </label>)}
      </div>
    </fieldset>
    <label htmlFor={`${id}-text`}>{t('community.reviewText')}</label>
    <textarea id={`${id}-text`} rows={4} maxLength={2000} value={text} required
      aria-invalid={attempted && invalidText} aria-describedby={`${id}-counter`}
      onChange={event => setText(event.target.value)} />
    <small id={`${id}-counter`}>{t('community.textCounter', { count: text.length })}</small>
    <label htmlFor={`${id}-age`}>{t('community.reviewAge')}</label>
    <select id={`${id}-age`} value={age} onChange={event => setAge(event.target.value as Age | '')}>
      <option value="">{t('community.optional')}</option>
      {ages.map(choice => <option value={choice} key={choice}>{t(`community.ages.${choice}`)}</option>)}
    </select>
    <label htmlFor={`${id}-visit`}>{t('community.reviewDate')}</label>
    <input id={`${id}-visit`} type="date" value={visit} max={today} aria-invalid={attempted && invalidDate}
      onChange={event => setVisit(event.target.value)} />
    {showError && <div id={`${id}-errors`} className="panel-note" role="alert">
      {!rating && <p>{t('community.reviewRatingError')}</p>}
      {invalidText && <p>{t('community.reviewTextError')}</p>}
      {invalidDate && <p>{t('community.reviewDateError')}</p>}
    </div>}
    {error && <p className="panel-note" role="alert">{t('community.reviewError')}</p>}
    <div className="review-actions">
      <button type="submit" className="button button-soft" disabled={pending || blocked}>
        {t(pending ? 'community.savingReview' : 'community.saveReview')}
      </button>
      <button type="button" className="button button-quiet" disabled={pending} onClick={onCancel}>{t('community.cancel')}</button>
    </div>
  </form>;
}
