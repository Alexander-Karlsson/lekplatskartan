export const favoritesPath = "/api/me/favorites";
export const favoritesCache = "lekplatskartan-favorites-v1";
export const accountHeader = "X-Lekplatskartan-Account";

export function favoritesCacheKey(url: string, accountId: string) {
  const key = new URL(url);
  key.search = new URLSearchParams({ account: accountId }).toString();
  return key.href;
}

export function isPlaceDetail(url: URL) {
  return /^\/api\/places\/(?!nearby$|search$|duplicates$)[^/]+$/.test(url.pathname);
}

export function isPlacePage(url: URL) {
  return /^\/lekplats\/[^/]+\/[^/]+\/?$/.test(url.pathname);
}

export function isAppNavigation(url: URL) {
  return !/^\/(?:api(?:\/|$)|media(?:\/|$)|sitemap|signin-google(?:\/|$)|health(?:\/|$))/.test(url.pathname)
    && !/\/[^/]*\.[^/]+$/.test(url.pathname);
}
