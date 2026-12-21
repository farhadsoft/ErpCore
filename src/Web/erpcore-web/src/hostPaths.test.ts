import { describe, expect, it } from 'vitest'
import { reachesHost } from './hostPaths'

// The same test Workbox's NavigationRoute makes: the denylist against pathname + search.
describe('navigateFallbackDenylist', () => {
  it.each([
    '/api/reporting/sales/export?from=2026-12-01&to=2026-12-31&format=csv',
    '/api/reporting/stock/export?format=xlsx',
    '/api/sales/invoices/0b9e6c58-5f3c-4f7e-9a51-2a8a8c4f3d10/pdf',
    '/api/build',
    '/api',
    '/API/build',
    '/bff/login?returnUrl=%2Freports',
    '/bff/user',
    '/connect/authorize?client_id=erpcore&response_type=code',
    '/connect/logout',
    '/Account/Login?ReturnUrl=%2Fconnect%2Fauthorize',
    '/account/login',
    '/Account/ConfirmEmail?userId=1&code=x',
    '/signin-oidc?code=abc&state=xyz',
    '/signout-callback-oidc',
    '/.well-known/openid-configuration',
    '/health',
    '/alive',
    '/mcp',
    '/openapi/v1.json',
  ])('leaves %s to the host', (path) => {
    expect(reachesHost(path)).toBe(true)
  })

  it.each([
    '/',
    '/index.html',
    '/?utm_source=mail',
    '/sales/invoices',
    '/reports',
    '/apiary',
    '/connections',
    '/accounting',
    '/healthy',
    '/assets/index-abc123.js',
    '/manifest.webmanifest',
  ])('serves %s from the app shell', (path) => {
    expect(reachesHost(path)).toBe(false)
  })
})
