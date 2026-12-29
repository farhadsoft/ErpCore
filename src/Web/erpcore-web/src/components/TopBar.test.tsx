import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import * as localeModule from '../i18n/locale'
import { LOCALE_STORAGE_KEY, type Locale } from '../i18n/locale'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import type { ThemeChoice } from '../theme'
import { TopBar } from './TopBar'

/*
 * The top bar: the language switch re-renders the app in the chosen language and keeps the choice; the user menu
 * holds the theme and Log out. Dates and money follow the language only through `format.ts`, never by a layout written here.
 */

const user = { userId: 'u-1', email: 'leyla@example.az', tenantId: 't-a', permissions: [] }

/** A screen under the bar: its date and money must follow the language the bar switches to. */
function Probe() {
  const layout = useDisplayFormat()
  const shown = [formatDate('2026-12-01', layout), formatMoney('1234.56', 'AZN', layout)].join(' | ')
  return <p data-testid="probe">{shown}</p>
}

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

function renderBar(options: { locale?: Locale; themeChoice?: ThemeChoice; signedIn?: boolean; onAssistant?: () => void } = {}) {
  const { locale = 'en', themeChoice = 'auto', signedIn = true, onAssistant } = options
  const storage = memoryStorage()
  const onChooseTheme = vi.fn()
  const onHome = vi.fn()
  const onOpenRecord = vi.fn()
  const view = render(
    <LocaleProvider initialLocale={locale} initialMessages={locale === 'az' ? { ...en, ...az } : en} storage={storage}>
      <main>
        <TopBar user={signedIn ? user : null} themeChoice={themeChoice} onChooseTheme={onChooseTheme} onHome={onHome} menuTree={[]} onOpenRecord={onOpenRecord} onAssistant={onAssistant} />
        <Probe />
      </main>
    </LocaleProvider>,
  )
  return { ...view, storage, onChooseTheme, onHome }
}

function menuButton() {
  return screen.getByRole('button', { name: /^(Account|Hesab): / }) as HTMLButtonElement
}

describe('TopBar language switch', () => {
  beforeEach(() => {
    document.documentElement.lang = 'en'
  })

  afterEach(cleanup)

  it('offers English and Azerbaijani only, each named in its own language, with the current one selected', () => {
    renderBar()

    const group = screen.getByRole('radiogroup', { name: 'Language' })
    const choices = screen.getAllByRole('radio')
    expect(group.contains(choices[0])).toBe(true)
    expect(choices.map((choice) => choice.textContent)).toEqual(['EN', 'AZ'])
    expect(choices.map((choice) => choice.getAttribute('aria-label'))).toEqual(['English', 'Azərbaycan dili'])
    expect(choices.map((choice) => choice.getAttribute('lang'))).toEqual(['en', 'az'])
    expect(choices.map((choice) => choice.getAttribute('aria-checked'))).toEqual(['true', 'false'])
    // Ukrainian is scaffolded but not offered until its native review (D5).
    expect(screen.queryByRole('radio', { name: 'Українська' })).toBeNull()
  })

  it('re-renders the app in Azerbaijani, keeps the choice and sets the page language', async () => {
    const { storage } = renderBar()

    fireEvent.click(screen.getByRole('radio', { name: 'Azərbaycan dili' }))

    expect(await screen.findByRole('radiogroup', { name: 'Dil' })).toBeTruthy()
    expect(screen.getByRole('radio', { name: 'Azərbaycan dili' }).getAttribute('aria-checked')).toBe('true')
    expect(menuButton().getAttribute('aria-label')).toBe('Hesab: leyla@example.az')
    expect(storage.getItem(LOCALE_STORAGE_KEY)).toBe('az')
    expect(document.documentElement.lang).toBe('az')
  })

  it('makes dates and money follow the chosen language', async () => {
    renderBar()
    expect(screen.getByTestId('probe').textContent).toBe('2026-12-01 | AZN 1,234.56')

    fireEvent.click(screen.getByRole('radio', { name: 'Azərbaycan dili' }))

    await waitFor(() => expect(screen.getByTestId('probe').textContent).toBe('01.12.2026 | 1 234,56 ₼'))

    fireEvent.click(screen.getByRole('radio', { name: 'English' }))

    await waitFor(() => expect(screen.getByTestId('probe').textContent).toBe('2026-12-01 | AZN 1,234.56'))
  })

  it('lets the last click win when the catalogs arrive out of order (GH #203)', async () => {
    const arrive: Partial<Record<Locale, () => void>> = {}
    const load = vi.spyOn(localeModule, 'loadMessages').mockImplementation(
      (locale) =>
        new Promise((resolve) => {
          arrive[locale] = () => resolve(locale === 'az' ? { ...en, ...az } : en)
        }),
    )
    try {
      const { storage } = renderBar()

      fireEvent.click(screen.getByRole('radio', { name: 'Azərbaycan dili' }))
      fireEvent.click(screen.getByRole('radio', { name: 'English' }))
      expect(Object.keys(arrive)).toEqual(['az', 'en'])

      await act(async () => arrive.en?.())
      await act(async () => arrive.az?.())

      expect(document.documentElement.lang).toBe('en')
      expect(storage.getItem(LOCALE_STORAGE_KEY)).toBe('en')
      expect(screen.getByRole('radio', { name: 'English' }).getAttribute('aria-checked')).toBe('true')
      expect(screen.getByRole('radio', { name: 'Azərbaycan dili' }).getAttribute('aria-checked')).toBe('false')
    } finally {
      load.mockRestore()
    }
  })

  it('keeps the current language when the catalog cannot be loaded', async () => {
    const load = vi.spyOn(localeModule, 'loadMessages').mockRejectedValueOnce(new Error('chunk failed'))
    try {
      const { storage } = renderBar()

      fireEvent.click(screen.getByRole('radio', { name: 'Azərbaycan dili' }))

      await waitFor(() => expect(load).toHaveBeenCalledWith('az'))
      await act(async () => {})
      expect(screen.getByRole('radiogroup', { name: 'Language' })).toBeTruthy()
      expect(screen.getByRole('radio', { name: 'English' }).getAttribute('aria-checked')).toBe('true')
      expect(storage.getItem(LOCALE_STORAGE_KEY)).toBeNull()
      expect(document.documentElement.lang).toBe('en')
    } finally {
      load.mockRestore()
    }
  })

  it('moves between languages with the arrow keys', () => {
    renderBar()

    const english = screen.getByRole('radio', { name: 'English' })
    act(() => english.focus())
    fireEvent.keyDown(english, { key: 'ArrowRight' })

    expect(document.activeElement).toBe(screen.getByRole('radio', { name: 'Azərbaycan dili' }))
  })
})

describe('TopBar user menu', () => {
  afterEach(cleanup)

  it('shows the email and its first letter; no name or role the session does not have', () => {
    renderBar()

    const button = menuButton()
    expect(button.getAttribute('aria-label')).toBe('Account: leyla@example.az')
    expect(button.querySelector('.avatar')?.getAttribute('data-initial')).toBe('L')
    expect(button.querySelector('.avatar')?.getAttribute('aria-hidden')).toBe('true')
    expect(button.querySelector('.user-name')?.textContent).toBe('leyla@example.az')
  })

  it('renders no menu when nobody is signed in', () => {
    renderBar({ signedIn: false })

    expect(screen.queryByRole('button', { name: /^Account: / })).toBeNull()
  })

  it('opens by keyboard, moves with the arrows, closes on Esc and returns focus to the button', async () => {
    renderBar({ themeChoice: 'dark' })

    const button = menuButton()
    act(() => button.focus())
    fireEvent.keyDown(button, { key: 'ArrowDown' })

    const menu = await screen.findByRole('menu')
    const themes = screen.getAllByRole('menuitemradio')
    expect(themes.map((item) => item.textContent)).toEqual(['☀Light', '☾Dark', '◐Auto'])
    expect(themes.map((item) => item.getAttribute('aria-checked'))).toEqual(['false', 'true', 'false'])
    expect(screen.getByRole('group', { name: 'Theme' }).contains(themes[0])).toBe(true)
    expect(screen.getByRole('menuitem', { name: 'Log out' })).toBeTruthy()

    await waitFor(() => expect(document.activeElement).toBe(themes[0]))
    fireEvent.keyDown(document.activeElement as Element, { key: 'ArrowDown' })
    await waitFor(() => expect(document.activeElement).toBe(themes[1]))
    expect(menu.contains(document.activeElement)).toBe(true)

    fireEvent.keyDown(document.activeElement as Element, { key: 'Escape' })

    await waitFor(() => expect(screen.queryByRole('menu')).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(button))
  })

  it('reports the chosen theme', async () => {
    const { onChooseTheme } = renderBar({ themeChoice: 'light' })

    fireEvent.click(menuButton())
    fireEvent.click(await screen.findByRole('menuitemradio', { name: 'Dark' }))

    expect(onChooseTheme).toHaveBeenCalledWith('dark')
  })

  it('logs out by posting the form with the antiforgery token', async () => {
    document.cookie = 'XSRF-TOKEN=tok-123'
    const posted: FormData[] = []
    const onSubmit = (event: SubmitEvent) => {
      event.preventDefault()
      const form = event.target as HTMLFormElement
      expect(form.getAttribute('action')).toBe('/bff/logout')
      expect(form.getAttribute('method')).toBe('post')
      posted.push(new FormData(form))
    }
    document.addEventListener('submit', onSubmit)

    try {
      renderBar()
      fireEvent.click(menuButton())
      fireEvent.click(await screen.findByRole('menuitem', { name: 'Log out' }))

      await waitFor(() => expect(posted).toHaveLength(1))
      expect(posted[0].get('__RequestVerificationToken')).toBe('tok-123')
    } finally {
      document.removeEventListener('submit', onSubmit)
      document.cookie = 'XSRF-TOKEN=; expires=Thu, 01 Jan 1970 00:00:00 GMT'
    }
  })

  it('reports no accessibility violation, closed and with the menu open (axe)', async () => {
    renderBar()
    const rules = { 'color-contrast': { enabled: false } }

    expect((await axe.run(document.body, { rules })).violations.map((violation) => violation.id)).toEqual([])

    fireEvent.click(menuButton())
    await screen.findByRole('menu')

    expect((await axe.run(document.body, { rules })).violations.map((violation) => violation.id)).toEqual([])
  })
})

describe('TopBar shell controls (GH #213)', () => {
  afterEach(cleanup)

  it("has the product name as the page's one top-level heading (GH #203)", () => {
    renderBar()

    expect(screen.getAllByRole('heading', { level: 1 }).map((heading) => heading.textContent)).toEqual(['ErpCore'])
  })

  it('opens Home from the product name', () => {
    const { onHome } = renderBar()

    fireEvent.click(screen.getByRole('button', { name: 'ErpCore home' }))

    expect(onHome).toHaveBeenCalledTimes(1)
  })

  it('shows a live search box beside the AI assistant button, which opens the assistant', () => {
    const onAssistant = vi.fn()
    renderBar({ onAssistant })

    const search = screen.getByRole('combobox', { name: 'Search' })
    expect(search.getAttribute('placeholder')).toBe('Search everywhere (Ctrl+F)')
    expect(search.getAttribute('aria-disabled')).toBeNull()
    const assistant = screen.getByRole('button', { name: 'AI assistant' })
    expect(assistant.getAttribute('aria-disabled')).toBeNull()
    expect(assistant.getAttribute('title')).toBeNull()
    fireEvent.click(assistant)
    expect(onAssistant).toHaveBeenCalledTimes(1)
  })

  it('has no AI assistant button for a user who may not use it', () => {
    renderBar()

    expect(screen.queryByRole('button', { name: 'AI assistant' })).toBeNull()
  })

  it('names search and the assistant in Azerbaijani with the mockup words', () => {
    renderBar({ locale: 'az', onAssistant: vi.fn() })

    expect(screen.getByRole('combobox', { name: 'Axtarış' }).getAttribute('placeholder')).toBe('Hər yerdə axtar (Ctrl+F)')
    expect(screen.getByRole('button', { name: 'AI köməkçi' })).toBeTruthy()
  })

  it('offers no search when nobody is signed in', () => {
    renderBar({ signedIn: false })

    expect(screen.queryByRole('combobox')).toBeNull()
  })
})
