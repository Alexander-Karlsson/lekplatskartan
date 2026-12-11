/// <reference lib="webworker" />

import { clientsClaim } from "workbox-core";
import { ExpirationPlugin } from "workbox-expiration";
import { cleanupOutdatedCaches, getCacheKeyForURL, matchPrecache, precacheAndRoute, type PrecacheEntry } from "workbox-precaching";
import { registerRoute } from "workbox-routing";
import { NetworkFirst, NetworkOnly } from "workbox-strategies";
import { accountHeader, favoritesCache, favoritesCacheKey, favoritesPath, isAppNavigation, isPlaceDetail, isPlacePage } from "./cache";

declare const self: ServiceWorkerGlobalScope & { __WB_MANIFEST: (string | PrecacheEntry)[] };

self.addEventListener("message", event => {
  if (event.data?.type === "SKIP_WAITING") event.waitUntil(self.skipWaiting());
});
clientsClaim();
cleanupOutdatedCaches();
precacheAndRoute(self.__WB_MANIFEST);

const maxAgeSeconds = 30 * 24 * 60 * 60;
const shell = "index.html";

registerRoute(({ sameOrigin, request, url }) => sameOrigin && request.mode !== "navigate"
  && url.pathname === favoritesPath && !url.search && request.headers.has(accountHeader), new NetworkFirst({
  cacheName: favoritesCache,
  plugins: [{
    cacheKeyWillBeUsed: async ({ request }) => favoritesCacheKey(request.url, request.headers.get(accountHeader)!),
    cacheWillUpdate: async ({ request, response }) => response.status === 200
      && response.headers.get(accountHeader) === request.headers.get(accountHeader) ? response : null,
    fetchDidSucceed: async ({ request, response }) => {
      if (response.status === 401 || response.status === 403
        || response.status === 200 && response.headers.get(accountHeader) !== request.headers.get(accountHeader)) {
        const cache = await caches.open(favoritesCache);
        await cache.delete(favoritesCacheKey(request.url, request.headers.get(accountHeader)!));
      }
      return response;
    },
  }, new ExpirationPlugin({ maxEntries: 8, maxAgeSeconds })],
}));

registerRoute(({ sameOrigin, request, url }) => sameOrigin && request.mode !== "navigate" && isPlaceDetail(url), new NetworkFirst({
  cacheName: "lekplatskartan-place-details-v1",
  plugins: [{
    cacheWillUpdate: async ({ response }) => {
      if (response.status !== 200 || !response.headers.get("content-type")?.includes("application/json")) return null;
      const place = await response.json();
      // The live API response can include account-specific contributions.
      delete place.myVotes;
      delete place.myReview;
      return Response.json(place);
    },
  }, new ExpirationPlugin({ maxEntries: 60, maxAgeSeconds })],
}));

const offlineShell = {
  handlerDidError: async () => matchPrecache(shell),
};

registerRoute(({ sameOrigin, request, url }) => sameOrigin && request.mode === "navigate" && isPlacePage(url), new NetworkFirst({
  cacheName: "lekplatskartan-place-pages-v1",
  plugins: [{
    cacheKeyWillBeUsed: async ({ request }) => {
      const url = new URL(request.url);
      // A cached page must refer to the current precached asset hashes.
      url.search = new URLSearchParams({ shell: getCacheKeyForURL(shell) ?? shell }).toString();
      return url.href;
    },
    cacheWillUpdate: async ({ response }) => response.status === 200
      && response.headers.get("content-type")?.includes("text/html") ? response : null,
  }, new ExpirationPlugin({ maxEntries: 30, maxAgeSeconds }), offlineShell],
}));

registerRoute(({ sameOrigin, request, url }) => sameOrigin && request.mode === "navigate" && isAppNavigation(url),
  new NetworkOnly({ plugins: [offlineShell] }));
