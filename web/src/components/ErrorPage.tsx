import { Component, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useDocumentTitle } from '../community/useDocumentTitle';
import '../styles/error-page.css';

export function ErrorPage({ kind, reload = false }: { kind: 'route' | 'place' | 'server'; reload?: boolean }) {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const status = kind === 'server' ? 500 : 404;
  const title = t(`errorPage.${kind}.title`);
  useDocumentTitle(title, pathname);
  return <main className="error-page">
    <section className="error-page-card glass glass-strong" aria-labelledby="error-page-title">
      <p className="error-page-status">{status}</p>
      <h1 id="error-page-title" tabIndex={-1} ref={heading => { heading?.focus(); }}>{title}</h1>
      <p>{t(`errorPage.${kind}.description`)}</p>
      <Link to="/" reloadDocument={reload} className="button button-soft">{t('errorPage.toMap')}</Link>
    </section>
  </main>;
}

export class RouteErrorBoundary extends Component<{ locationKey: string; children: ReactNode }, { failed: boolean }> {
  state = { failed: false };

  static getDerivedStateFromError() { return { failed: true }; }

  componentDidUpdate(previous: Readonly<{ locationKey: string }>) {
    if (this.state.failed && previous.locationKey !== this.props.locationKey) this.setState({ failed: false });
  }

  render() {
    return this.state.failed ? <ErrorPage kind="server" reload /> : this.props.children;
  }
}
