import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useRegisterSW } from 'virtual:pwa-register/react';
import { useOffline } from './useOffline';
import './pwa.css';

interface InstallPromptEvent extends Event {
  prompt(): Promise<unknown>;
}

export function PwaControls() {
  const { t } = useTranslation();
  const offline = useOffline();
  const { needRefresh: [needRefresh], updateServiceWorker } = useRegisterSW();
  const [installPrompt, setInstallPrompt] = useState<InstallPromptEvent | null>(null);

  useEffect(() => {
    function onPrompt(event: Event) {
      event.preventDefault();
      setInstallPrompt(event as InstallPromptEvent);
    }
    function onInstalled() { setInstallPrompt(null); }

    window.addEventListener('beforeinstallprompt', onPrompt);
    window.addEventListener('appinstalled', onInstalled);
    return () => {
      window.removeEventListener('beforeinstallprompt', onPrompt);
      window.removeEventListener('appinstalled', onInstalled);
    };
  }, []);

  return <div className="pwa-controls">
    <div role="status">{offline && <p>{t('pwa.offline')}</p>}</div>
    {offline && <Link className="button button-quiet" to="/favoriter">{t('account.favorites')}</Link>}
    {needRefresh && <div className="pwa-update">
      <span role="status">{t('pwa.updateAvailable')}</span>
      <button type="button" className="button button-soft" onClick={() => void updateServiceWorker()}>
        {t('pwa.update')}
      </button>
    </div>}
    {installPrompt && <button type="button" className="button button-soft" onClick={() => {
      setInstallPrompt(null);
      void installPrompt.prompt().catch(() => undefined);
    }}>{t('pwa.install')}</button>}
  </div>;
}
