import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from 'react'
import { I18nProvider } from 'react-aria-components'
import { IntlProvider } from 'react-intl'
import './libraryLabels'
import { loadMessages, storeLocale, type Locale, type Messages } from './locale'

type LocaleChoice = {
  locale: Locale
  /** Switches the UI language: the catalog loads, then every screen re-renders in it and the choice is kept on this device. Never rejects. */
  choose: (next: Locale) => Promise<void>
}

const LocaleContext = createContext<LocaleChoice | null>(null)

type LocaleProviderProps = {
  initialLocale: Locale
  initialMessages: Messages
  storage?: Storage
  children: ReactNode
}

/**
 * The app's language, as state: the one `IntlProvider` sits here, so choosing a language re-renders the whole tree in it without a
 * reload (and without losing a form in progress). The page's `lang` follows, so assistive technology reads the right language.
 * A catalog that fails to load leaves the current language in place rather than a half-switched screen.
 */
export function LocaleProvider({ initialLocale, initialMessages, storage, children }: LocaleProviderProps) {
  const [state, setState] = useState({ locale: initialLocale, messages: initialMessages })
  const latest = useRef(initialLocale)

  const choose = useCallback(
    async (next: Locale) => {
      latest.current = next
      let messages: Messages
      try {
        messages = await loadMessages(next)
      } catch {
        // A failed chunk (a blip, or a replaced build) keeps the current language; the user can pick again.
        return
      }
      // Two quick clicks: only the last one wins, whatever order the catalogs arrive in.
      if (latest.current !== next) return
      storeLocale(next, storage)
      document.documentElement.lang = next
      setState({ locale: next, messages })
    },
    [storage],
  )

  const value = useMemo(() => ({ locale: state.locale, choose }), [state.locale, choose])

  return (
    <LocaleContext.Provider value={value}>
      <IntlProvider locale={state.locale} messages={state.messages} defaultLocale="en">
        {/* The UI library's own labels and sorting follow the app, not the browser (GH #1693). */}
        <I18nProvider locale={state.locale}>{children}</I18nProvider>
      </IntlProvider>
    </LocaleContext.Provider>
  )
}

/** The current UI language and the way to change it; only a component under {@link LocaleProvider} can ask. */
export function useLocaleChoice(): LocaleChoice {
  const choice = useContext(LocaleContext)
  if (!choice) throw new Error('useLocaleChoice needs a LocaleProvider')
  return choice
}
