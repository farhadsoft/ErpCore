import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LOCALE_STORAGE_KEY } from './i18n/locale'

const rendered = vi.hoisted(() => vi.fn())
vi.mock('react-dom/client', () => ({ createRoot: () => ({ render: rendered }) }))
vi.mock('./App', () => ({ default: () => null }))
vi.mock('./pwa', () => ({ startUpdateWatcher: () => {} }))

/** Starts the app the way a page load does and answers the language it started in. */
async function start() {
  vi.resetModules()
  rendered.mockClear()
  document.documentElement.lang = ''
  await import('./main')
  await vi.waitFor(() => expect(rendered).toHaveBeenCalled())
  return document.documentElement.lang
}

// What the sign-in page leaves behind when a language is clicked there (PageText.cs).
const pickOnSignInPage = (code: string) => {
  document.cookie = `erpcore.lang.picked=${code}; Path=/`
}

describe('the language the app starts in (GH #815)', () => {
  beforeEach(() => {
    localStorage.clear()
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['en-US'])
  })

  afterEach(() => {
    document.cookie = 'erpcore.lang.picked=; Max-Age=0; Path=/'
    vi.restoreAllMocks()
  })

  it('is the one picked on the sign-in page, in a fresh browser', async () => {
    pickOnSignInPage('az')

    expect(await start()).toBe('az')
    expect(localStorage.getItem(LOCALE_STORAGE_KEY)).toBe('az')
  })

  it('is the one picked on the sign-in page over an older choice in the app', async () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'az')
    pickOnSignInPage('en')

    expect(await start()).toBe('en')
  })

  it('takes the pick once, so a later switch in the app survives the next sign-in', async () => {
    pickOnSignInPage('az')
    await start()
    localStorage.setItem(LOCALE_STORAGE_KEY, 'en')

    expect(await start()).toBe('en')
    expect(document.cookie).not.toContain('erpcore.lang.picked')
  })

  it('ignores a value that is no offered language', async () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'az')
    pickOnSignInPage('xx')

    expect(await start()).toBe('az')
    expect(document.cookie).not.toContain('erpcore.lang.picked')
  })
})
