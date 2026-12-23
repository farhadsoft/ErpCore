/// <reference types="vitest/config" />
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'
import { navigateFallbackDenylist } from './src/hostPaths.ts'

const api = 'http://localhost:5080'

export default defineConfig({
  // The build id the API answers at /api/build; the SPA reloads when the two differ.
  define: {
    __BUILD_ID__: JSON.stringify(process.env.APP_BUILD_ID ?? 'dev'),
    // Set only by a screenshot or demo build (docker build-arg OFFER_ALL_LOCALES=1); every release build leaves it unset.
    __OFFER_ALL_LOCALES__: JSON.stringify(process.env.OFFER_ALL_LOCALES === '1'),
  },
  plugins: [
    react(),
    VitePWA({
      registerType: 'autoUpdate',
      // src/pwa.ts registers the worker itself: the injected registerSW.js never checked for updates or reloaded.
      injectRegister: false,
      manifest: {
        name: 'ErpCore',
        short_name: 'ErpCore',
        display: 'standalone',
        // The chrome is the dark header's colour (the same in both themes); the splash is the light paper.
        theme_color: '#2B2B2F',
        background_color: '#E9E9E4',
        start_url: '/',
        icons: [
          { src: 'pwa-192x192.png', sizes: '192x192', type: 'image/png' },
          { src: 'pwa-512x512.png', sizes: '512x512', type: 'image/png' },
          { src: 'pwa-maskable-512x512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        cleanupOutdatedCaches: true,
        // pdf.js (GH #895) is fetched when a PDF is first shown, not by everybody at install.
        globIgnores: ['**/assets/pdfEngine-*.js', '**/assets/pdf.worker*.js'],
        // A new worker takes over at once, so the page's controllerchange reload lands on the new bundle.
        clientsClaim: true,
        skipWaiting: true,
        // The host's pages and endpoints answer themselves; the app shell must not swallow them.
        navigateFallbackDenylist,
        // Fonts stay out of the precache (nobody should download Cyrillic they never draw); the ones a page uses are cached on first
        // use. The files never change under one name, so cache-first is safe; a new font ships under a new file name or cache name.
        runtimeCaching: [
          {
            urlPattern: ({ sameOrigin, url }) => sameOrigin && url.pathname.startsWith('/fonts/'),
            handler: 'CacheFirst',
            options: {
              cacheName: 'erpcore-fonts-v1',
              expiration: { maxEntries: 32 },
              cacheableResponse: { statuses: [200] },
            },
          },
        ],
      },
    }),
  ],
  server: {
    proxy: {
      '/api': api,
      '/bff': api,
      '/connect': api,
      '/Account': api,
      '/signin-oidc': api,
      '/signout-callback-oidc': api,
      '/.well-known': api,
    },
  },
  build: { outDir: 'dist' },
  test: { environment: 'jsdom', setupFiles: ['./src/test-setup.ts'] },
})
