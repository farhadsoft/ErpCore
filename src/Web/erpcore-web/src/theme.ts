/**
 * The theme (ADR-0013): the user picks Light, Dark or Auto; Auto follows the operating system, live. The painted value
 * lives on `<html data-theme>` with a matching `color-scheme`, so native controls and scrollbars follow too; CSS owns what each
 * theme means; the one exception is the browser chrome's colour (`THEME_COLORS`).
 *
 * Storage: `erpcore.theme` holds `light` or `dark`; an absent key means Auto (so every user who never chose keeps following the
 * system, as before). The inline script in `index.html` paints before the first frame and must use the same key and query: a
 * parity test in `theme.test.ts` holds the two together.
 */
export type Theme = 'light' | 'dark'
export type ThemeChoice = Theme | 'auto'

export const THEME_STORAGE_KEY = 'erpcore.theme'
export const DARK_SCHEME_QUERY = '(prefers-color-scheme: dark)'
/** `--chrome` (the header) of each theme, for the browser chrome, which CSS cannot paint; `theme.test.ts` holds them to the tokens. */
export const THEME_COLORS: Record<Theme, string> = { light: '#2B2B2F', dark: '#2B2B2F' }

/** A stored value read as a choice: anything other than the two themes (absent, empty, stale) is Auto. */
export function readChoice(stored: string | null): ThemeChoice {
  return stored === 'light' || stored === 'dark' ? stored : 'auto'
}

/** The theme to paint for a choice: Auto resolves to the system preference. */
export function resolveTheme(choice: ThemeChoice, prefersDark: boolean): Theme {
  return choice === 'auto' ? (prefersDark ? 'dark' : 'light') : choice
}

/** The stored choice when it is one of the two themes, otherwise the system preference. */
export function preferredTheme(stored: string | null, prefersDark: boolean): Theme {
  return resolveTheme(readChoice(stored), prefersDark)
}

/** The user's choice. Storage access can throw (blocked cookies, private mode): then the choice is Auto, never a blank app. */
export function initialChoice(storage: Storage = localStorage): ThemeChoice {
  try {
    return readChoice(storage.getItem(THEME_STORAGE_KEY))
  } catch {
    return 'auto'
  }
}

/** The theme to paint before React mounts: stored choice first, system preference second. */
export function initialTheme(storage: Storage = localStorage, prefersDark = false): Theme {
  return resolveTheme(initialChoice(storage), prefersDark)
}

export function applyTheme(theme: Theme, root: HTMLElement = document.documentElement): void {
  root.dataset.theme = theme
  root.style.colorScheme = theme
  // index.html's two metas follow the system; once the app runs they follow what it paints.
  for (const meta of root.ownerDocument.querySelectorAll('meta[name="theme-color"]')) {
    meta.setAttribute('content', THEME_COLORS[theme])
  }
}

/** Stores a choice; Auto removes the key, so a later change of the system preference is followed again. */
export function storeChoice(choice: ThemeChoice, storage: Storage = localStorage): void {
  try {
    if (choice === 'auto') {
      storage.removeItem(THEME_STORAGE_KEY)
    } else {
      storage.setItem(THEME_STORAGE_KEY, choice)
    }
  } catch {
    // The choice just will not survive a reload; the painted theme is already correct.
  }
}

type MediaHost = Pick<Window, 'matchMedia'> | undefined

function darkQuery(host: MediaHost): MediaQueryList | undefined {
  return host !== undefined && typeof host.matchMedia === 'function' ? host.matchMedia(DARK_SCHEME_QUERY) : undefined
}

export function systemPrefersDark(host: MediaHost = typeof window === 'undefined' ? undefined : window): boolean {
  return darkQuery(host)?.matches ?? false
}

/** Calls `onChange` whenever the system preference flips; returns the unsubscribe. */
export function watchSystemTheme(
  onChange: (prefersDark: boolean) => void,
  host: MediaHost = typeof window === 'undefined' ? undefined : window,
): () => void {
  const query = darkQuery(host)
  if (query === undefined) {
    return () => {}
  }

  const listener = (event: MediaQueryListEvent) => onChange(event.matches)
  query.addEventListener('change', listener)
  return () => query.removeEventListener('change', listener)
}
