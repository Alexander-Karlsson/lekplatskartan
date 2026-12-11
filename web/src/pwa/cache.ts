export const favoritesPath = "/api/me/favorites";
export const favoritesCache = "lekplatskartan-favorites-v1";
export const accountHeader = "X-Lekplatskartan-Account";

export function stripAccountSpecificFields(place: Record<string, unknown>) {
  const cachedPlace = { ...place };
  delete cachedPlace.myVotes;
  delete cachedPlace.myReview;
  return cachedPlace;
}

export async function placeDetailResponseForCache(response: Response) {
  if (response.status !== 200 || !response.headers.get("content-type")?.includes("application/json")) return null;
  const place = await response.clone().json() as Record<string, unknown>;
  // Workbox checks the Date header before serving an expired response.
  const date = response.headers.get("date") ?? new Date().toUTCString();
  return Response.json(stripAccountSpecificFields(place), { headers: { date } });
}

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
