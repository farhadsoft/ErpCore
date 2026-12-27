import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { apiFetch } from './auth/apiFetch'
import { resetSessionHold } from './auth/sessionHold'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { isEmployeeList, OWN_EMPLOYEES } from './employees/testing'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * GH #246 and #477: the shell's own clicks (section bar, sub-menu, brand button) must not drop a form that holds unsaved work, and
 * since every window stays mounted they no longer need to ask. What drops the form (closing its window) or leaves the app does
 * ask. The journal and the invoice form are the real ones, so these tests see what a user would.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))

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

/** The real journal on Satış sənədləri, then + Yarat: an untouched new invoice. */
async function openNewInvoice() {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
  fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
  await screen.findByRole('heading', { name: 'Yeni qaimə' })
}

const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })
const type = (value: string) => fireEvent.change(quantity(), { target: { value } })
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const answer = (name: string) => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name }))

const strip = () => within(screen.getByRole('navigation', { name: az['nav.windows'] }))
// The start of the name only: a tab with unsaved work says so after it (GH #817).
const pick = (name: string) => fireEvent.click(strip().getByRole('button', { name: new RegExp(`^${name} \\(açıq pəncərə`) }))
const close = (name: string) =>
  fireEvent.click(strip().getByRole('button', { name: az['nav.window.close'].replace('{name}', name) }))

const ways: [string, string, () => void][] = [
  ['a section', 'Alış', () => expect(screen.getByText('page:entity:supplier')).toBeTruthy()],
  ['a sub-menu item', 'Müştərilər', () => expect(screen.getByText('page:entity:customer')).toBeTruthy()],
  ['the brand button', az['nav.home'], () => expect(screen.getByText('page:home')).toBeTruthy()],
]

describe('Leaving a form with unsaved changes through the shell (GH #246)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        // The invoice list and the warehouse list both answer a plain array.
        const body: unknown[] = isEmployeeList(input) ? OWN_EMPLOYEES : []
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
  })
  afterEach(() => {
    cleanup()
    resetSessionHold()
    vi.unstubAllGlobals()
  })

  it.each(ways)('switches to %s without a question, and the form is as it was on the way back', async (_, name, arrived) => {
    await openNewInvoice()
    const field = quantity()
    type('9')

    click(name)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    arrived()
    // Still there, out of sight.
    expect(screen.queryByRole('heading', { name: 'Yeni qaimə' })).toBeNull()
    expect(field.isConnected).toBe(true)

    pick('Yeni qaimə')
    expect(screen.getByRole('heading', { name: 'Yeni qaimə' })).toBeTruthy()
    expect(quantity()).toBe(field)
    expect(field.value).toBe('9')
  })

  it('asks before closing the window from another one; Stay shows the form, Leave goes back to where the user was', async () => {
    await openNewInvoice()
    type('9')
    click('Alış')

    close('Yeni qaimə')
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    answer('Qal')
    expect(quantity().value).toBe('9')

    click('Alış')
    close('Yeni qaimə')
    answer('Çıx')
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
    expect(screen.queryByRole('heading', { name: 'Yeni qaimə', hidden: true })).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('closes another window without a question while a hidden one holds input', async () => {
    await openNewInvoice()
    type('9')
    click('Müştərilər')

    close('Müştərilər')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(quantity().value).toBe('9')
  })

  it('drops its question once the work it asks about is gone', async () => {
    await openNewInvoice()
    // The question is modal, so the field is taken while it can still be found.
    const field = quantity()
    const untouched = field.value
    type('9')
    close('Yeni qaimə')
    expect(screen.getByRole('alertdialog')).toBeTruthy()

    // The work goes while the question is up (a save that finishes, or here the value put back).
    fireEvent.change(field, { target: { value: untouched } })

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(quantity().value).toBe(untouched)
  })

  it('takes no shortcut while its window is not shown', async () => {
    await openNewInvoice()
    type('9')
    const press = () => fireEvent.keyDown(window, { key: 's', code: 'KeyS', ctrlKey: true })
    click('Müştərilər')
    const before = vi.mocked(fetch).mock.calls.length

    // Not taken (the browser keeps the key), and nothing is sent.
    expect(press()).toBe(true)
    expect(fireEvent.keyDown(window, { key: 'Enter', code: 'Enter', ctrlKey: true })).toBe(true)
    expect(vi.mocked(fetch).mock.calls.slice(before).filter(([, init]) => init?.method === 'POST')).toEqual([])
    expect(screen.queryByRole('alertdialog')).toBeNull()

    // The same key on the same form, shown, is the form's.
    pick('Yeni qaimə')
    expect(press()).toBe(false)
  })

  it('asks before Log out from another window: hidden input counts', async () => {
    await openNewInvoice()
    type('9')
    click('Alış')

    fireEvent.click(screen.getByRole('button', { name: az['user.menu'].replace('{email}', 'admin@demo.example.com') }))
    fireEvent.click(screen.getByRole('menuitem', { name: az['user.signOut'] }))

    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
  })

  it('keeps the form and says so when the session ends (GH #419)', async () => {
    await openNewInvoice()
    const field = quantity()
    type('9')
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 401 })))

    await act(() => apiFetch('/api/sales/invoices').then(undefined, () => undefined))

    expect(screen.getByRole('alertdialog').textContent).toContain(az['session.ended.text'])
    answer('Qal')
    expect(field.value).toBe('9')
  })

  it('asks before Log out; nothing is submitted until the user agrees (GH #433)', async () => {
    const submitted = vi.fn()
    const onSubmit = (event: Event) => {
      event.preventDefault()
      submitted((event.target as HTMLFormElement).getAttribute('action'))
    }
    document.addEventListener('submit', onSubmit)
    await openNewInvoice()
    type('9')
    const logOut = () => {
      fireEvent.click(screen.getByRole('button', { name: az['user.menu'].replace('{email}', 'admin@demo.example.com') }))
      fireEvent.click(screen.getByRole('menuitem', { name: az['user.signOut'] }))
    }

    logOut()
    expect(submitted).not.toHaveBeenCalled()
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    answer('Qal')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(submitted).not.toHaveBeenCalled()
    expect(quantity().value).toBe('9')

    logOut()
    answer('Çıx')
    expect(submitted.mock.calls).toEqual([['/bff/logout']])
    document.removeEventListener('submit', onSubmit)
  })

  it('does not ask when nothing was typed', async () => {
    await openNewInvoice()

    click('Alış')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(screen.getByText('page:entity:supplier')).toBeTruthy()
  })

  it('does not ask on the way to the list the form was opened from, whose window keeps it anyway', async () => {
    await openNewInvoice()
    const field = quantity()
    type('9')

    click('Satış sənədləri')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(screen.getByRole('button', { name: 'Yarat' })).toBeTruthy()
    pick('Yeni qaimə')
    expect(quantity()).toBe(field)
    expect(field.value).toBe('9')
  })
})

/*
 * The Studio's entity picker remounts the page, so it must ask first too. The Studio page is the real one.
 */

const answerJson = (body: unknown) =>
  new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })

async function studioFetch(input: RequestInfo | URL) {
  const url = String(input)
  if (isEmployeeList(input)) return answerJson(OWN_EMPLOYEES)
  const entity = /\/api\/metadata\/entities\/([a-z]+)/.exec(url)?.[1]
  if (!entity) return answerJson([])
  if (url.endsWith('/overlay')) return answerJson({ version: 0, overlay: {} })
  if (url.endsWith('/versions')) return answerJson({ activeVersion: 0, versions: [] })
  return answerJson({ name: entity, label: { en: entity }, fields: [{ name: 'code', type: 'string', label: { en: 'Code' } }] })
}

const picker = () => screen.getByRole<HTMLSelectElement>('combobox', { name: az['nav.studioEntity'] })
const pickEntity = (value: string) => fireEvent.change(picker(), { target: { value } })
const studioOf = (entity: string) => screen.findByRole('heading', { name: `Studio — ${entity}` })

async function openStudio() {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
  click(az['nav.section.settings'])
  click(az['nav.studio'])
  await studioOf('customer')
}

const fieldDraft = () => screen.getByRole<HTMLInputElement>('textbox', { name: new RegExp(`^${az['studio.add.name']}`) })
const labelDraft = () => screen.getByRole<HTMLInputElement>('textbox', { name: az['studio.labelOf'].replace('{field}', 'code') })

const drafts: [string, () => void, () => HTMLInputElement][] = [
  ['a new field draft', () => fireEvent.change(fieldDraft(), { target: { value: 'discount' } }), fieldDraft],
  [
    'a label being edited',
    () => fireEvent.change(labelDraft(), { target: { value: 'discount' } }),
    labelDraft,
  ],
]

describe('Changing the Studio entity with unsaved changes (GH #254)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal('fetch', vi.fn(studioFetch))
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it.each(drafts)('asks over %s; Stay keeps the entity and the work, Leave switches', async (_, edit, draft) => {
    await openStudio()
    edit()

    pickEntity('supplier')
    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    answer('Qal')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(picker().value).toBe('customer')
    expect(draft().value).toBe('discount')

    pickEntity('supplier')
    answer('Çıx')
    await studioOf('supplier')
    expect(picker().value).toBe('supplier')
    expect(screen.queryByDisplayValue('discount')).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('does not ask over input another window holds (GH #477)', async () => {
    await openStudio()
    fireEvent.change(fieldDraft(), { target: { value: 'discount' } })
    click(az['nav.section.sales'])
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    fireEvent.change(await screen.findByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '9' } })

    // Back to the Studio: its own draft is there, and is what an entity change asks about.
    pick(az['nav.studio'])
    expect(fieldDraft().value).toBe('discount')
    fireEvent.change(fieldDraft(), { target: { value: '' } })
    pickEntity('supplier')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    await studioOf('supplier')
  })

  it('switches without asking when nothing is unsaved', async () => {
    await openStudio()

    pickEntity('supplier')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    await studioOf('supplier')
    expect(picker().value).toBe('supplier')
  })
})
