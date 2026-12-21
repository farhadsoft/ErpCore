// Paths the host answers itself: its API, the BFF, the token server, the account pages, the OpenID Connect callbacks, discovery,
// health, MCP and OpenAPI. The service worker must let a navigation to any of them reach the network; otherwise it answers with the
// cached app shell and the link (a CSV/XLSX export, say) never reaches the host. Workbox tests the pattern against
// pathname + search, so the segment boundary also accepts "?". The host's routes ignore letter case, so the pattern does too.
// Imported by vite.config.ts, so the built worker and the unit test read the same value.
export const hostPathPattern =
  /^\/(?:api|bff|connect|Account|signin-oidc|signout-callback-oidc|\.well-known|health|alive|mcp|openapi)(?:[/?]|$)/i

export const navigateFallbackDenylist: RegExp[] = [hostPathPattern]

/** Whether the service worker leaves a navigation to this URL (pathname + search) to the host. */
export function reachesHost(pathAndSearch: string): boolean {
  return navigateFallbackDenylist.some((pattern) => pattern.test(pathAndSearch))
}
