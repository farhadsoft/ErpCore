import en from '../locales/en.json'

/**
 * The locales the app has a catalog for. `en` is the source of truth and the fallback. A locale's catalog
 * carries words only: how numbers, money and dates look is decided in `format.ts`, never by the language.
 */
export type Locale = 'en' | 'az' | 'uk' | 'pl'

export const SUPPORTED_LOCALES: readonly Locale[] = ['en', 'az', 'uk', 'pl']

/**
 * The locales a user can see and choose. Ukrainian and Polish are scaffolded but stay hidden until a native speaker has reviewed their
 * accounting words (D5); showing one is adding `'uk'` or `'pl'` here. A browser or a stored choice can only land on an offered locale.
 * A screenshot build (`OFFER_ALL_LOCALES=1`) offers every supported locale so the demo stacks in uk and pl can be shot; a release
 * build never sets it, so the list stays as written.
 */
declare const __OFFER_ALL_LOCALES__: boolean

export const OFFERED_LOCALES: readonly Locale[] =
  typeof __OFFER_ALL_LOCALES__ !== 'undefined' && __OFFER_ALL_LOCALES__ ? SUPPORTED_LOCALES : ['en', 'az']

/** Each language by its own name (an endonym), the same in every catalog, so a user finds their language in any UI language. */
export const LOCALE_NAMES: Record<Locale, string> = {
  en: 'English',
  az: 'Azərbaycan dili',
  uk: 'Українська',
  pl: 'Polski',
}

/** Where the user's language choice is kept on this device, until the user setting exists in the database. */
export const LOCALE_STORAGE_KEY = 'erpcore.locale'

/** The stored choice, or null when there is none, it is not a locale the app offers, or storage is unavailable. */
export function readStoredLocale(storage: Storage = localStorage): Locale | null {
  try {
    return supported(storage.getItem(LOCALE_STORAGE_KEY))
  } catch {
    return null
  }
}

/** Keeps the user's choice; a storage that refuses (private mode, quota) leaves the choice for this tab only. */
export function storeLocale(locale: Locale, storage: Storage = localStorage): void {
  try {
    storage.setItem(LOCALE_STORAGE_KEY, locale)
  } catch {
    // The choice still applies to the open tab.
  }
}

/** The language chosen on the account pages, by their switch or their address; the server keeps it a year (`PageText.cs`). */
const PAGES_COOKIE = 'erpcore.lang'

/** The language just picked on the sign-in page, left by the server for the app to read once (`PageText.cs`). */
const PICKED_COOKIE = 'erpcore.lang.picked'

/**
 * A language picked on the sign-in page becomes the choice kept on this device (GH #815). It is taken once: a later switch in the
 * app is the newer choice and nothing from the sign-in page overrides it. Null when nothing offered was picked.
 */
export function takePickedLocale(storage?: Storage): Locale | null {
  const found = readCookie(PICKED_COOKIE)
  if (found === null) return null

  document.cookie = `${PICKED_COOKIE}=; Max-Age=0; Path=/`
  const picked = supported(found)
  if (picked) storeLocale(picked, storage)
  return picked
}

/**
 * The language the app starts in: the one just picked on the sign-in page or chosen in the app before, else the one the account
 * pages were in, so a sign-up in Azerbaijani does not open an English program (ERPCO-999), else the browser's.
 */
export function startLocale(navigatorLanguages: readonly string[], storage?: Storage): Locale {
  return resolveLocale(takePickedLocale(storage) ?? readStoredLocale(storage), readCookie(PAGES_COOKIE), navigatorLanguages)
}

function readCookie(name: string): string | null {
  const found = document.cookie.split('; ').find((entry) => entry.startsWith(`${name}=`))
  return found ? found.slice(name.length + 1) : null
}

/** Every message the app ships, taken from the English table: a key that is not there does not compile. */
export type MessageKey = keyof typeof en

/** One catalog: a message id from {@link MessageKey} to its text. */
export type Messages = Record<string, string>

/**
 * A message descriptor whose id must be a key of the English catalog, so a typo is a compile error instead of a raw id in the UI
 * (react-intl prints the id when a message is missing). Use it wherever `formatMessage` is called.
 */
export function message<Id extends MessageKey>(id: Id): { id: Id } {
  return { id }
}

/**
 * The catalogs, loaded on demand so a Polish user never downloads the Azerbaijani one. `en` is bundled
 * because it is the fallback every other locale is merged over.
 */
const catalogs: Record<Locale, () => Promise<{ default: Messages }>> = {
  en: () => Promise.resolve({ default: en }),
  az: () => import('../locales/az.json'),
  uk: () => import('../locales/uk.json'),
  pl: () => import('../locales/pl.json'),
}

/** The catalog of one locale, over the English fallback: a missing translation reads in English rather than blank. */
export async function loadMessages(locale: Locale): Promise<Messages> {
  const catalog = (await catalogs[locale]()).default
  return { ...en, ...catalog }
}

/**
 * The locale the app runs in: the user's setting, then the company's language, then the browser's preferences, then `en`.
 * The user and company settings do not exist in the database yet: until they do, the user's
 * setting is the choice kept on this device ({@link readStoredLocale}) and the company's is the language of the account pages
 * in this browser ({@link startLocale}).
 */
export function resolveLocale(
  user?: string | null,
  company?: string | null,
  navigatorLanguages: readonly string[] = [],
): Locale {
  return (
    supported(user) ??
    supported(company) ??
    navigatorLanguages.map(supported).find((locale): locale is Locale => locale !== null) ??
    'en'
  )
}

/** `az-AZ`, `az` and `AZ` are the same locale; anything the app does not offer is null, never a silent downgrade. */
function supported(tag: string | null | undefined): Locale | null {
  if (!tag) {
    return null
  }

  const primary = tag.toLowerCase().split('-')[0]
  return OFFERED_LOCALES.find((locale) => locale === primary) ?? null
}
