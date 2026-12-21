import { readFileSync } from 'node:fs'
import { describe, expect, it, vi } from 'vitest'
import {
  DARK_SCHEME_QUERY,
  THEME_COLORS,
  THEME_STORAGE_KEY,
  applyTheme,
  initialChoice,
  initialTheme,
  preferredTheme,
  readChoice,
  resolveTheme,
  storeChoice,
  systemPrefersDark,
  watchSystemTheme,
} from './theme'

// vitest runs with the package root as cwd.
const root = process.cwd()
const tokensCss = readFileSync(`${root}/src/styles/tokens.css`, 'utf8')
const indexCss = readFileSync(`${root}/src/index.css`, 'utf8')
const indexHtml = readFileSync(`${root}/index.html`, 'utf8')
const viteConfig = readFileSync(`${root}/vite.config.ts`, 'utf8')

function memoryStorage(initial: Record<string, string> = {}) {
  const items = new Map(Object.entries(initial))
  return {
    items,
    storage: {
      getItem: (key: string) => items.get(key) ?? null,
      setItem: (key: string, value: string) => void items.set(key, value),
      removeItem: (key: string) => void items.delete(key),
    } as unknown as Storage,
  }
}

const blocked = {
  getItem: () => {
    throw new Error('storage access denied')
  },
  setItem: () => {
    throw new Error('storage access denied')
  },
  removeItem: () => {
    throw new Error('storage access denied')
  },
} as unknown as Storage

describe('theme choice', () => {
  it('reads light and dark as fixed choices and anything else as Auto', () => {
    expect(readChoice('light')).toBe('light')
    expect(readChoice('dark')).toBe('dark')
    expect(readChoice(null)).toBe('auto')
    expect(readChoice('')).toBe('auto')
    expect(readChoice('auto')).toBe('auto')
    expect(readChoice('solarized')).toBe('auto')
  })

  it('resolves Auto to the system preference and a fixed choice to itself', () => {
    expect(resolveTheme('auto', true)).toBe('dark')
    expect(resolveTheme('auto', false)).toBe('light')
    expect(resolveTheme('light', true)).toBe('light')
    expect(resolveTheme('dark', false)).toBe('dark')
    expect(preferredTheme('dark', false)).toBe('dark')
    expect(preferredTheme(null, true)).toBe('dark')
  })

  it('reads the stored choice through the storage interface', () => {
    expect(initialChoice(memoryStorage({ [THEME_STORAGE_KEY]: 'dark' }).storage)).toBe('dark')
    expect(initialChoice(memoryStorage().storage)).toBe('auto')
    expect(initialTheme(memoryStorage({ [THEME_STORAGE_KEY]: 'light' }).storage, true)).toBe('light')
    expect(initialTheme(memoryStorage().storage, true)).toBe('dark')
  })

  it('falls back to Auto when storage is blocked (cookies off, private mode)', () => {
    expect(initialChoice(blocked)).toBe('auto')
    expect(initialTheme(blocked, true)).toBe('dark')
    expect(initialTheme(blocked, false)).toBe('light')
    expect(() => storeChoice('light', blocked)).not.toThrow()
    expect(() => storeChoice('auto', blocked)).not.toThrow()
  })

  it('stores a fixed choice under the key and removes the key for Auto', () => {
    const { items, storage } = memoryStorage()

    storeChoice('dark', storage)
    expect(items.get(THEME_STORAGE_KEY)).toBe('dark')

    storeChoice('auto', storage)
    expect(items.has(THEME_STORAGE_KEY)).toBe(false)
  })
})

describe('applying a theme', () => {
  it('writes data-theme and color-scheme on the root', () => {
    const html = document.createElement('html')

    applyTheme('dark', html)
    expect(html.dataset.theme).toBe('dark')
    expect(html.style.colorScheme).toBe('dark')

    applyTheme('light', html)
    expect(html.dataset.theme).toBe('light')
    expect(html.style.colorScheme).toBe('light')
  })

  // The chrome follows the painted theme, also when the user's choice differs from the system's.
  it('paints the browser chrome in the chosen theme', () => {
    document.head.innerHTML =
      '<meta name="theme-color" content="" media="(prefers-color-scheme: light)">' +
      '<meta name="theme-color" content="" media="(prefers-color-scheme: dark)">'
    const colors = () => [...document.querySelectorAll('meta[name="theme-color"]')].map((meta) => meta.getAttribute('content'))

    applyTheme('dark')
    expect(colors()).toEqual([THEME_COLORS.dark, THEME_COLORS.dark])

    applyTheme('light')
    expect(colors()).toEqual([THEME_COLORS.light, THEME_COLORS.light])
    document.head.innerHTML = ''
  })
})

describe('following the system', () => {
  function fakeMedia(matches: boolean) {
    const listeners = new Set<(event: MediaQueryListEvent) => void>()
    const query = {
      matches,
      addEventListener: (_: string, listener: (event: MediaQueryListEvent) => void) => listeners.add(listener),
      removeEventListener: (_: string, listener: (event: MediaQueryListEvent) => void) => listeners.delete(listener),
    }
    const matchMedia = vi.fn(() => query as unknown as MediaQueryList)
    return {
      host: { matchMedia },
      matchMedia,
      listeners,
      flip: (next: boolean) => listeners.forEach((listener) => listener({ matches: next } as MediaQueryListEvent)),
    }
  }

  it('reads the dark-scheme query, and treats a host without matchMedia as light', () => {
    const media = fakeMedia(true)
    expect(systemPrefersDark(media.host)).toBe(true)
    expect(media.matchMedia).toHaveBeenCalledWith('(prefers-color-scheme: dark)')
    expect(systemPrefersDark(undefined)).toBe(false)
    expect(systemPrefersDark({} as Window)).toBe(false)
  })

  it('reports each flip of the system preference until unsubscribed', () => {
    const media = fakeMedia(false)
    const seen: boolean[] = []

    const stop = watchSystemTheme((prefersDark) => seen.push(prefersDark), media.host)
    media.flip(true)
    media.flip(false)
    stop()
    media.flip(true)

    expect(seen).toEqual([true, false])
    expect(media.listeners.size).toBe(0)
  })
})

/**
 * The inline script in index.html paints the first frame; theme.ts takes over after mount. If the two disagree on the key or the
 * query, a stored choice is painted on one side and ignored on the other (the light-flash class of bug).
 */
describe('index.html and theme.ts agree', () => {
  it('uses the same storage key', () => {
    const keys = [...indexHtml.matchAll(/localStorage\.getItem\('([^']+)'\)/g)].map((match) => match[1])
    expect(keys).toEqual([THEME_STORAGE_KEY])
  })

  it('uses the same media query and sets color-scheme', () => {
    const queries = [...indexHtml.matchAll(/matchMedia\('([^']+)'\)/g)].map((match) => match[1])
    expect(queries).toEqual([DARK_SCHEME_QUERY])
    expect(indexHtml).toContain('document.documentElement.style.colorScheme = theme')
  })
})

/**
 * WCAG AA computed from `styles/tokens.css` for the pairs the app paints (ADR-0013): text needs 4.5:1; the focus ring and field
 * borders are non-text UI and need 3:1. A token edited without thought fails here rather than in a screenshot review.
 */
describe('token contrast', () => {
  const tokens = parseTokens(tokensCss)

  const text: readonly [string, string][] = [
    ['ink', 'paper'],
    ['ink', 'surface'],
    ['ink', 'sunken'],
    ['ink', 'accent-tint'],
    ['ink', 'amber-tint'],
    ['ink', 'red-tint'],
    ['ink-2', 'paper'],
    ['ink-2', 'surface'],
    ['ink-2', 'sunken'],
    ['ink-3', 'paper'],
    ['ink-3', 'surface'],
    ['ink-3', 'sunken'],
    ['ink-3', 'accent-tint'],
    ['accent', 'paper'],
    ['accent', 'surface'],
    ['accent', 'sunken'],
    ['accent', 'accent-tint'],
    ['accent-hover', 'surface'],
    ['on-accent', 'accent'],
    ['on-accent', 'accent-hover'],
    ['red', 'paper'],
    ['red', 'surface'],
    ['red', 'red-tint'],
    ['on-red', 'red'],
    ['amber', 'paper'],
    ['amber', 'surface'],
    ['amber', 'amber-tint'],
    ['on-primary', 'primary'],
    ['on-primary', 'primary-hover'],
    ['on-chrome', 'chrome'],
    ['on-chrome', 'chrome-line'],
    ['red-on-chrome', 'chrome'],
    ['ink', 'current'],
    ['ink', 'panel'],
    ['ink-3', 'panel'],
    ['ink-2', 'strip'],
  ]

  const ui: readonly [string, string][] = [
    ['focus', 'paper'],
    ['focus', 'surface'],
    ['focus', 'sunken'],
    ['field', 'paper'],
    ['field', 'surface'],
    ['primary', 'chrome'],
    // The header's focus ring on its yellow and light fills.
    ['chrome', 'primary'],
    ['chrome', 'on-chrome'],
    ['green', 'surface'],
  ]

  for (const theme of ['light', 'dark'] as const) {
    it(`${theme}: every token the pairs name is defined`, () => {
      for (const name of new Set([...text, ...ui].flat())) {
        expect(tokens[theme][name], `--${name}`).toMatch(/^#[0-9A-Fa-f]{6}$/)
      }
    })

    for (const [foreground, background] of text) {
      it(`${theme}: --${foreground} on --${background} meets AA for text (4.5:1)`, () => {
        expect(contrast(tokens[theme][foreground], tokens[theme][background])).toBeGreaterThanOrEqual(4.5)
      })
    }

    for (const [foreground, background] of ui) {
      it(`${theme}: --${foreground} on --${background} meets AA for UI (3:1)`, () => {
        expect(contrast(tokens[theme][foreground], tokens[theme][background])).toBeGreaterThanOrEqual(3)
      })
    }
  }
})

/** The colours outside CSS cannot name a token, so they are held to the tokens here: chrome to `--chrome`, splash to `--paper`. */
describe('colours outside the stylesheet follow the tokens', () => {
  const token = (name: string) => {
    const tokens = parseTokens(tokensCss)
    return { light: tokens.light[name], dark: tokens.dark[name] }
  }

  it('in theme.ts', () => {
    expect(THEME_COLORS).toEqual(token('chrome'))
  })

  it('in the theme-color of index.html, one per scheme', () => {
    const metas = [...indexHtml.matchAll(/name="theme-color" content="([^"]+)" media="\(prefers-color-scheme: (\w+)\)"/g)]
    expect(Object.fromEntries(metas.map((match) => [match[2], match[1]]))).toEqual(token('chrome'))
  })

  it('in the web manifest, which holds the light ones only', () => {
    for (const [key, name] of [['theme_color', 'chrome'], ['background_color', 'paper']] as const) {
      expect(new RegExp(`${key}: '([^']+)'`).exec(viteConfig)?.[1], key).toBe(token(name).light)
    }
  })
})

function parseTokens(source: string): Record<'light' | 'dark', Record<string, string>> {
  const read = (block: string) =>
    Object.fromEntries([...block.matchAll(/--([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})\b/g)].map((m) => [m[1], m[2]]))

  const lightStart = source.indexOf("[data-theme='light']")
  const darkStart = source.indexOf("[data-theme='dark']")
  expect(lightStart).toBeGreaterThan(-1)
  expect(darkStart).toBeGreaterThan(lightStart)
  return {
    light: read(source.slice(lightStart, darkStart)),
    dark: read(source.slice(darkStart, source.indexOf('}', darkStart))),
  }
}

function contrast(a: string, b: string): number {
  const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x)
  return (light + 0.05) / (dark + 0.05)
}

function luminance(hex: string): number {
  const [r, g, b] = [1, 3, 5].map((index) => {
    const channel = parseInt(hex.slice(index, index + 2), 16) / 255
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

describe('field colours', () => {
  // A field left out of this rule keeps the browser's white box in the dark theme.
  it.each(['text', 'number', 'date', 'search', 'email'])('paints a %s input from the theme tokens', (type) => {
    const selectors = indexCss.match(/([^{}]*)\{[^{}]*background: var\(--surface\);\s*color: var\(--ink\);/)?.[1]
    expect(selectors).toContain(`input[type='${type}']`)
  })
})
