import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored, stubApi, wrap } from './testing'

// An admin is signed in: what each right offers is rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./pdfEngine', () => ({ drawPdf: async () => undefined }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null } }),
}))

/** A window of the given width, which can be turned or resized. */
function screenIs(phone: boolean) {
  let narrow = phone
  const listeners = new Set<() => void>()
  vi.stubGlobal('matchMedia', (query: string) => ({
    get matches() {
      return query === 'screen and (max-width: 600px)' && narrow
    },
    addEventListener: (_: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_: string, listener: () => void) => listeners.delete(listener),
  }))
  return {
    resize(next: boolean) {
      narrow = next
      act(() => listeners.forEach((listener) => listener()))
    },
  }
}

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = (id: string | null) => wrap(<InvoiceForm id={id} onClose={() => undefined} />)
const toolbar = () => screen.getByRole('toolbar')
/** The buttons of the bar; the sum over them (ERPCO-810) is not one of them. */
const inBar = () =>
  within(toolbar())
    .getAllByRole('button')
    .filter((button) => !button.closest('.bar-sum'))
    .map((button) => button.firstChild!.textContent)
const more = async () => {
  fireEvent.click(within(toolbar()).getByRole('button', { name: 'Daha çox ▾' }))
  return await screen.findByRole('menu')
}
/** What each item of the menu says, its reason included, and whether it can be chosen. */
const items = (menu: HTMLElement) =>
  within(menu)
    .getAllByRole('menuitem')
    .map((item) => {
      const describedBy = item.getAttribute('aria-describedby')
      const reason = describedBy?.split(' ').map((id) => document.getElementById(id)?.textContent ?? '').join('')
      const name = document.getElementById(item.getAttribute('aria-labelledby')!.split(' ')[0])!.textContent
      return { name, reason: reason || null, off: item.getAttribute('aria-disabled') === 'true' }
    })

describe('the invoice buttons on a phone (GH #820)', () => {
  it('keeps two buttons in the bar and one row, and says in the menu why each other button is off', async () => {
    screenIs(true)
    stubApi()
    open(null)

    expect(inBar()).toEqual(['Təsdiqlə və bağla', 'Yadda saxla', 'Daha çox ▾', 'Bağla'])
    const menu = await more()
    expect(items(menu)).toEqual([
      { name: 'Təsdiqlə', reason: null, off: false },
      { name: 'Çap: Qaimə', reason: az['journal.reason.postFirst'], off: true },
      { name: 'Önizləmə (PDF)', reason: az['structure.saveFirst'], off: true },
      { name: 'Əsasında yarat', reason: az['journal.reason.postFirst'], off: true },
      { name: 'Sənəd strukturu', reason: 'Əvvəlcə sənədi yadda saxlayın.', off: true },
      { name: 'Hərəkətlər', reason: az['journal.reason.postFirst'], off: true },
      { name: 'Silinməyə işarələ', reason: 'Əvvəlcə sənədi yadda saxlayın.', off: true },
    ])
    // The mark is set apart from the rest, last.
    const last = within(menu).getAllByRole('menuitem').at(-1)!
    expect(within(menu).getByRole('separator').nextElementSibling).toBe(last)
  })

  it('posts a saved draft from the menu after the same question the button asks', async () => {
    screenIs(true)
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    open('i-1')
    await screen.findByRole('toolbar')

    const menu = await more()
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Təsdiqlə' }))
    expect(await screen.findByRole('alertdialog')).toBeTruthy()
  })

  it('leaves no posting button on a posted invoice, and moves print and create into the bar', async () => {
    screenIs(true)
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(403, { title: 'Forbidden' }),
      'GET /api/inventory/movements': () => json(200, { items: [], nextCursor: null }),
    })
    open('i-1')
    await screen.findByRole('toolbar')

    expect(inBar()).toEqual(['Göstər: Qaimə', 'Əsasında yarat ▾', 'Daha çox ▾', 'Bağla'])
    expect(screen.getByRole('button', { name: 'Göstər: Qaimə' }).className).toContain('primary')
    const menu = await more()
    expect(items(menu)).toEqual([
      { name: 'Silinməyə işarələ', reason: az['journal.reason.onlyDraft'], off: true },
      { name: 'Sənəd strukturu', reason: null, off: false },
      { name: 'Hərəkətlər', reason: null, off: false },
    ])
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Hərəkətlər' }))
    expect(await screen.findByRole('dialog', { name: 'Hərəkətlər' })).toBeTruthy()
  })

  it('offers only to unmark a marked draft, keeping the save it still has', async () => {
    screenIs(true)
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ markedForDeletion: true })),
      'POST /api/sales/invoices/i-1/unmark-for-deletion': () => json(200, {}),
    })
    open('i-1')
    await screen.findByRole('toolbar')

    expect(inBar()).toEqual(['Yadda saxla', 'Daha çox ▾', 'Bağla'])
    const menu = await more()
    expect(items(menu).map((item) => item.name)).toEqual([
      'Çap: Qaimə',
      'Önizləmə (PDF)',
      'Əsasında yarat',
      'Sənəd strukturu',
      'Hərəkətlər',
      'İşarəni götür',
    ])
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'İşarəni götür' }))
    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/unmark-for-deletion')).toHaveLength(1))
  })

  it('shows a posted invoice over the app instead of downloading it (GH #895)', async () => {
    screenIs(true)
    const downloaded = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/sales/invoices/i-1/pdf': () => new Response('%PDF', { headers: { 'Content-Type': 'application/pdf' } }),
    })
    open('i-1')
    await screen.findByRole('toolbar')

    fireEvent.click(screen.getByRole('button', { name: 'Göstər: Qaimə' }))

    const shown = await screen.findByRole('dialog', { name: 'Qaimə INV/2026/000001' })
    const save = within(shown).getByRole('button', { name: 'Yüklə' }) as HTMLButtonElement
    await waitFor(() => expect(save.disabled).toBe(false))
    expect(api.sent('GET', '/api/sales/invoices/i-1/pdf').length).toBeGreaterThan(0)
    expect(downloaded).not.toHaveBeenCalled()

    fireEvent.click(save)
    expect(downloaded).toHaveBeenCalledOnce()
    fireEvent.click(within(shown).getByRole('button', { name: 'Bağla' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    downloaded.mockRestore()
  })

  it('shows a draft preview the same way, without sharing or printing (GH #895)', async () => {
    screenIs(true)
    Object.assign(navigator, { share: async () => undefined, canShare: () => true })
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'GET /api/sales/invoices/i-1/pdf-preview': () => new Response('%PDF', { headers: { 'Content-Type': 'application/pdf' } }),
    })
    open('i-1')
    await screen.findByRole('toolbar')

    fireEvent.click(within(await more()).getByRole('menuitem', { name: 'Önizləmə (PDF)' }))

    const shown = await screen.findByRole('dialog', { name: 'Qaimə (qaralama)' })
    await waitFor(() => expect((within(shown).getByRole('button', { name: 'Yüklə' }) as HTMLButtonElement).disabled).toBe(false))
    expect(within(shown).queryByRole('button', { name: 'Paylaş' })).toBeNull()
    expect(within(shown).queryByRole('button', { name: 'Çap' })).toBeNull()
    Reflect.deleteProperty(navigator, 'share')
    Reflect.deleteProperty(navigator, 'canShare')
  })

  it('says why nothing can be made from a posted credit note', async () => {
    screenIs(true)
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, posted({ kind: 'credit_note' })) })
    open('i-1')
    await screen.findByRole('toolbar')

    expect(inBar()).toEqual(['Göstər: Qaytarma', 'Daha çox ▾', 'Bağla'])
    const menu = await more()
    expect(items(menu).map((item) => item.name)).toEqual(['Silinməyə işarələ', 'Əsasında yarat', 'Sənəd strukturu', 'Hərəkətlər'])
    expect(items(menu)[1].off).toBe(true)
    expect(items(menu)[1].reason).toBeTruthy()
  })

  it('leaves a wide screen as it was, and follows the window when it is resized', async () => {
    const window = screenIs(false)
    stubApi()
    open(null)
    const all = [
      'Təsdiqlə və bağla',
      'Yadda saxla',
      'Təsdiqlə',
      'Çap: Qaimə',
      'Önizləmə (PDF)',
      'Silinməyə işarələ',
      'Əsasında yarat ▾',
      'Sənəd strukturu',
      'Hərəkətlər',
      'Bağla',
    ]
    expect(inBar()).toEqual(all)

    window.resize(true)
    expect(inBar()).toEqual(['Təsdiqlə və bağla', 'Yadda saxla', 'Daha çox ▾', 'Bağla'])
    window.resize(false)
    expect(inBar()).toEqual(all)
  })
})

describe('the sum in the bar of a sale on a phone (ERPCO-810)', () => {
  const sum = () => toolbar().querySelector<HTMLElement>('.bar-sum')!
  const lines = (n: number) => az['form.bar.lines'].replace('{n}', String(n))

  it('says what the totals block says and how many lines there are, and a tap goes to that block', async () => {
    screenIs(true)
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    open('i-1')

    await screen.findByRole('toolbar')
    const totals = document.querySelector<HTMLElement>('.document-totals')!
    const scrolled = vi.fn()
    totals.scrollIntoView = scrolled
    const amount = sum().querySelector('b')!.textContent!
    expect(totals.textContent).toContain(amount)
    expect(sum().textContent).toContain(az['sales.column.total'])
    expect(sum().textContent).toContain(lines(1))

    fireEvent.click(within(sum()).getByRole('button'))
    expect(scrolled).toHaveBeenCalledWith({ block: 'end' })
  })

  it('stands there from the moment the form opens, with no line yet', async () => {
    screenIs(true)
    stubApi()
    open(null)

    expect(sum().textContent).toContain(lines(0))
  })

  it('is not on a wide screen', async () => {
    screenIs(false)
    stubApi()
    open(null)

    expect(sum()).toBeNull()
  })
})


describe('the header of an open sale on a phone (ERPCO-1009)', () => {
  const header = () => document.querySelector<HTMLElement>('.invoice-header')!
  const row = () => header().querySelector<HTMLButtonElement>('.head-fold')
  const openSale = async (phone = true) => {
    screenIs(phone)
    // Every answer the header asks for: a failed one is something to see, and holds the fields open.
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()), 'GET /api/sales/price-lists': () => json(200, []) })
    open('i-1')
    await screen.findByRole('toolbar')
  }

  it('is one row that opens again', async () => {
    await openSale()

    expect(header().hasAttribute('data-head-folded')).toBe(true)
    expect(row()!.getAttribute('aria-expanded')).toBe('false')
    const date = screen.getByLabelText<HTMLInputElement>(az['form.field.issueDate']).value
    expect(row()!.textContent).toContain(date.split('-').reverse().join('.'))

    fireEvent.click(row()!)

    expect(header().hasAttribute('data-head-folded')).toBe(false)
    expect(row()!.getAttribute('aria-expanded')).toBe('true')
  })

  it('opens by itself for a fault in one of its fields', async () => {
    await openSale()
    expect(header().hasAttribute('data-head-folded')).toBe(true)
    fireEvent.change(screen.getByLabelText(az['form.field.issueDate']), { target: { value: '' } })
    fireEvent.click(within(toolbar()).getByRole('button', { name: /^Yadda saxla/ }))

    await waitFor(() => expect(header().hasAttribute('data-head-folded')).toBe(false))
  })

  it('stays as it was on a desk', async () => {
    await openSale(false)

    expect(row()).toBeNull()
    expect(header().hasAttribute('data-head-folded')).toBe(false)
  })
})
