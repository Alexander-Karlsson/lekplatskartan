import { useTranslation } from 'react-i18next';

export function RatingSummary({ average, count, empty = false }: { average?: number | null; count?: number; empty?: boolean }) {
  const { t } = useTranslation();
  if (average == null || !count) return empty ? <span className="rating-empty">{t('community.noRatings')}</span> : null;
  const avg = new Intl.NumberFormat('sv-SE', { maximumFractionDigits: 1, minimumFractionDigits: 1 }).format(average);
  return <span className="rating-summary">
    <span aria-hidden="true">★ {avg} ({count})</span>
    <span className="visually-hidden">{t('community.ratingLabel', { avg, count })}</span>
  </span>;
}

export function ReviewStars({ rating }: { rating: number }) {
  const { t } = useTranslation();
  return <span className="rating-summary">
    <span aria-hidden="true">{'★'.repeat(rating)}{'☆'.repeat(5 - rating)}</span>
    <span className="visually-hidden">{t('community.reviewRatingLabel', { rating })}</span>
  </span>;
}
