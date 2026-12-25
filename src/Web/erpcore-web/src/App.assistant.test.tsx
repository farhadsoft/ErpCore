import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { json } from './documents/testing'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import uk from './locales/uk.json'
import { resetUnsavedChanges } from './unsaved'

/*
 * The top bar's AI button opens the Studio's assistant panel. The shell, the Studio and the panel are the real ones;
 * only the API is stubbed.
 */

const permissions = vi.hoisted(() => ({ current: ['*'] as string[], limited: false }))
vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({
    user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: permissions.current, restrictLocations: permissions.limited },
  }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./documents/SalesDocuments', () => ({ SalesDocuments: () => <p>page:documents</p> }))

const limits = { maxInstructionLength: 2000 }

/** `status` answers `GET /api/ai/status`; the rest is what the Studio reads. */
function stubApi(status: () => Response) {
  const fetch = vi.fn(async (input: RequestInfo | URL) => {
    const path = new URL(String(input), window.location.origin).pathname
    if (path === '/api/ai/status') return status()
    if (path.endsWith('/versions')) return json(200, { activeVersion: 0, versions: [] })
    if (path.endsWith('/overlay')) return json(200, { version: 0, overlay: {} })
    const name = path.split('/').pop() ?? ''
    return json(200, { name, label: { en: name }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
  })
  vi.stubGlobal('fetch', fetch)
  return { statusReads: () => fetch.mock.calls.filter(([input]) => String(input).endsWith('/api/ai/status')).length }
}

const configured = () => json(200, { configured: true, limits })

type Locale = 'az' | 'en' | 'uk'
const CATALOGS = { az: { ...en, ...az }, en, uk: { ...en, ...uk } }

function renderApp(locale: Locale = 'en') {
  render(
    <LocaleProvider initialLocale={locale} initialMessages={CATALOGS[locale]}>
      <App />
    </LocaleProvider>,
  )
}

const assistant = (name = en['nav.assistant']) => screen.findByRole('button', { name })
const instruction = () => screen.findByLabelText<HTMLTextAreaElement>(en['studio.ai.instruction'])
const studio = (entity: string) => screen.findByRole('heading', { name: `Studio — ${entity}` })

describe('The top bar AI assistant button (ERPCO-254)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
  })
  afterEach(() => {
    permissions.current = ['*']
    permissions.limited = false
    cleanup()
    vi.unstubAllGlobals()
  })

  it('opens the Studio with the cursor in the assistant box', async () => {
    stubApi(configured)
    renderApp()

    fireEvent.click(await assistant())

    await studio('customer')
    const box = await instruction()
    await waitFor(() => expect(document.activeElement).toBe(box))
    expect(screen.getByRole('button', { name: en['nav.studio'] }).getAttribute('aria-current')).toBe('page')
  })

  it('returns to the box when the Studio is already open', async () => {
    stubApi(configured)
    renderApp()
    fireEvent.click(await assistant())
    const box = await instruction()
    await waitFor(() => expect(document.activeElement).toBe(box))
    act(() => box.blur())

    fireEvent.click(await assistant())

    await waitFor(() => expect(document.activeElement).toBe(box))
  })

  it('does not take the focus again when another entity is picked', async () => {
    stubApi(configured)
    renderApp()
    fireEvent.click(await assistant())
    const first = await instruction()
    await waitFor(() => expect(document.activeElement).toBe(first))

    const picker = screen.getByRole<HTMLSelectElement>('combobox', { name: en['nav.studioEntity'] })
    act(() => picker.focus())
    fireEvent.change(picker, { target: { value: 'product' } })

    await studio('product')
    await waitFor(async () => expect((await instruction()).disabled).toBe(false))
    expect(document.activeElement).toBe(picker)
  })

  it.each([
    ['az', az],
    ['en', en],
    ['uk', uk],
  ] as const)('says there is no assistant configured (%s)', async (locale, messages) => {
    stubApi(() => json(200, { configured: false, limits }))
    renderApp(locale)

    fireEvent.click(await assistant(messages['nav.assistant']))

    const hint = await screen.findByText(messages['studio.ai.notConfigured'])
    const title = screen.getByRole('heading', { name: messages['studio.ai.title'] })
    await waitFor(() => expect(document.activeElement).toBe(title))
    expect(title.getAttribute('aria-describedby')).toBe(hint.id)
  })

  it('is not there for a member limited to some shops, whom the host refuses (GH #620)', async () => {
    permissions.current = ['metadata.definitions.manage']
    permissions.limited = true
    const api = stubApi(configured)
    renderApp()
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 0))
    })

    expect(screen.queryByRole('button', { name: en['nav.assistant'] })).toBeNull()
    expect(api.statusReads()).toBe(0)
  })

  it.each([
    ['is empty', []],
    ['holds other permissions only', ['sales.read', 'metadata.definitions.read']],
  ])('is not there when the session permission list %s, and the host is not asked', async (_, granted) => {
    permissions.current = granted
    const api = stubApi(configured)
    renderApp()
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 0))
    })

    expect(screen.queryByRole('button', { name: en['nav.assistant'] })).toBeNull()
    expect(api.statusReads()).toBe(0)
  })

  it.each([
    ['*', ['*']],
    ['metadata.definitions.manage', ['metadata.definitions.manage']],
  ])('is there when the session permission list holds %s', async (_, granted) => {
    permissions.current = granted
    stubApi(configured)
    renderApp()

    expect(await assistant()).toBeTruthy()
  })

  it('keeps a half-typed instruction in its window, and focuses the box on the way back (GH #477)', async () => {
    stubApi(configured)
    renderApp()
    fireEvent.click(await assistant())
    const box = await instruction()
    await waitFor(() => expect(box.disabled).toBe(false))
    fireEvent.change(box, { target: { value: 'half a thought' } })

    fireEvent.click(screen.getByRole('button', { name: en['nav.section.sales'] }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    await screen.findByText('page:documents')

    fireEvent.click(await assistant())

    await waitFor(() => expect(document.activeElement).toBe(box))
    expect(box.value).toBe('half a thought')
  })
})
