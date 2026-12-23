import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import App from './App'
import './index.css'
import { LocaleProvider } from './i18n/LocaleProvider'
import { loadMessages, readStoredLocale, resolveLocale, takePickedLocale } from './i18n/locale'
import { startUpdateWatcher } from './pwa'
import { applyTheme, initialTheme, systemPrefersDark } from './theme'

/**
 * The app starts in one catalog: the language just picked on the sign-in page, else the user's choice kept on this device, else the
 * browser's preferences (until the user and company settings land), loaded on demand. The language switch in the top bar changes it later without a reload (`LocaleProvider`).
 *
 * The theme is painted before React mounts, so the first frame is not the wrong palette (a stored choice wins over the system).
 */
async function start() {
  applyTheme(initialTheme(localStorage, systemPrefersDark()))

  const locale = resolveLocale(takePickedLocale() ?? readStoredLocale(), undefined, navigator.languages)
  document.documentElement.lang = locale
  // A failed lazy chunk (a blip, or a stale index.html pointing at a replaced build — the stale-build failure class) must not leave a
  // blank page with no update watcher: the English catalog is bundled, so the fallback cannot fail.
  const messages = await loadMessages(locale).catch(() => loadMessages('en'))

  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <LocaleProvider initialLocale={locale} initialMessages={messages}>
        <App />
      </LocaleProvider>
    </StrictMode>,
  )

  // The tab follows the server's build: a new worker or a newer build id arms a reload that runs at the next navigation, and a page
  // with unsaved work gets a banner instead.
  startUpdateWatcher()
}

void start()
