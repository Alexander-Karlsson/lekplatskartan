import { useEffect } from 'react';

const siteTitle = 'Lekplatskartan';

// Keep the server-rendered title on direct navigation to a canonical URL.
export function useDocumentTitle(label: string | undefined, path: string, home = false) {
  useEffect(() => {
    const canonical = document.querySelector<HTMLLinkElement>('link[rel="canonical"]');
    if (!home && canonical && new URL(canonical.href).pathname === path && document.title !== siteTitle) return;
    if (home || label) document.title = label ? `${label} | ${siteTitle}` : siteTitle;
  }, [label, path, home]);
}
