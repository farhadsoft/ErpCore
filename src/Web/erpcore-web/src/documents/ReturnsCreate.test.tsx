import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentWindowContext } from '../components/documentWindows'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesDocuments } from './SalesDocuments'
import { json, line, posted, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

// The product and customer searches have their own tests; here a line shows the product's name only.
// An admin is signed in: what each right offers is rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const creditRow = {
  id: 'c-1',
  kind: 'credit_note',
  status: 'posted',
  number: 'CN/2026/000001',
  issueDate: '2026-12-06',
  currency: 'AZN',
  gross: '11.80',
  buyerName: 'Demo Müştəri MMC',
}
const invoiceRow = {
  id: 'i-1',
  kind: 'invoice',
  status: 'posted',
  number: 'INV/2026/000001',
  issueDate: '2026-12-05',
  currency: 'AZN',
  gross: '23.60',
  buyerName: 'Demo Müştəri MMC',
}
const goods = { ...line, productKind: 'goods' }
const invoice = posted({ lines: [goods] })
const note = stored({ id: 'c-9', kind: 'credit_note', creditKind: 'return', gross: '11.80', lines: [{ ...goods, id: 'cl-1', quantity: '1' }] })

const LIST = '/api/sales/invoices'

/** The list answers by its `kind` filter: the credit notes of Qaytarmalar, or the invoices of the picker. */
function server(credits: unknown[] = [creditRow]) {
  const api: ReturnType<typeof stubApi> = stubApi({
    [`GET ${LIST}`]: () => json(200, api.calls.at(-1)?.query.get('kind') === 'invoice' ? [invoiceRow] : credits),
    'GET /api/sales/invoices/i-1': () => json(200, invoice),
    'GET /api/sales/invoices/c-9': () => json(200, note),
    'POST /api/sales/invoices/i-1/credit-notes': () => json(201, note),
  })
  return api
}
const lists = (api: ReturnType<typeof stubApi>, kind: string) => api.sent('GET', LIST).filter((call) => call.query.get('kind') === kind)
const create = () => screen.getByRole('button', { name: new RegExp(`^(\\+ )?${az['journal.action.create']}`) })

describe('Qaytarmalar: Yarat', () => {
  it('has Yarat, which opens the picker of posted invoices, searches, and opens the credit note form of the chosen one', async () => {
    const api = server()
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await screen.findByText('CN/2026/000001')

    fireEvent.click(create())

    const picker = await screen.findByRole('dialog')
    expect(within(picker).getByRole('heading', { name: az['credit.pick.title'] })).toBeTruthy()
    const row = await within(picker).findByText('INV/2026/000001')
    // Only posted invoices: no drafts, no credit notes (a draft marked for deletion is a draft).
    const asked = lists(api, 'invoice')[0].query
    expect(asked.get('status')).toBe('posted')
    expect(asked.get('q')).toBeNull()

    fireEvent.change(within(picker).getByRole('textbox', { name: az['select.search'] }), { target: { value: 'Demo' } })
    await waitFor(() => expect(lists(api, 'invoice').at(-1)!.query.get('q')).toBe('Demo'), { timeout: 3000 })
    expect(lists(api, 'invoice').at(-1)!.query.get('status')).toBe('posted')

    fireEvent.doubleClick(row)

    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })
    expect(api.sent('GET', '/api/sales/invoices/i-1')).toHaveLength(1)
    expect(screen.queryByRole('dialog')).toBeNull()
    // The closed picker hands the cursor back a frame later; it must not take it from the first quantity (ERPCO-804).
    await act(() => new Promise((resolve) => setTimeout(resolve, 100)))
    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }))
  })

  it('names the first goods of each invoice and counts the rest (ERPCO-804)', async () => {
    const sold = ['Şəkər', 'Yağ', 'Un', 'Düyü'].map((productName, at) => ({ ...goods, id: `l-${at}`, productName, quantity: '2.000' }))
    const api: ReturnType<typeof stubApi> = stubApi({
      [`GET ${LIST}`]: () =>
        json(200, api.calls.at(-1)?.query.get('kind') === 'invoice' ? [{ ...invoiceRow, lines: sold }] : [creditRow]),
    })
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await screen.findByText('CN/2026/000001')
    fireEvent.click(create())

    const picker = await screen.findByRole('dialog')
    const row = (await within(picker).findByText('INV/2026/000001')).closest('tr')!
    expect(within(picker).getByRole('columnheader', { name: az['credit.pick.goods'] })).toBeTruthy()
    expect(row.cells[3].textContent).toBe('Şəkər ×2, Yağ ×2+2 mal')
  })

  it('names the goods that were searched for first, so the reason a row is found is in sight (ERPCO-1084)', async () => {
    const sold = ['Şəkər', 'Yağ', 'Un', 'Düyü uzun 5 kq'].map((productName, at) => ({ ...goods, id: `l-${at}`, productName, quantity: '2.000' }))
    const api: ReturnType<typeof stubApi> = stubApi({
      [`GET ${LIST}`]: () =>
        json(200, api.calls.at(-1)?.query.get('kind') === 'invoice' ? [{ ...invoiceRow, lines: sold }] : [creditRow]),
    })
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await screen.findByText('CN/2026/000001')
    fireEvent.click(create())

    const picker = await screen.findByRole('dialog')
    await within(picker).findByText('INV/2026/000001')
    const named = () => within(picker).getByText('INV/2026/000001').closest('tr')!.cells[3].textContent
    const type = (value: string) => fireEvent.change(within(picker).getByRole('textbox', { name: az['select.search'] }), { target: { value } })

    // Typed without the letters of Azerbaijani, the words in any order: the server finds it so (decisions 179 and 221).
    type('5 duyu')
    await waitFor(() => expect(named()).toBe('Düyü uzun 5 kq ×2, Şəkər ×2+2 mal'), { timeout: 3000 })
    // Found by the customer, no goods match: the invoice's own order stands.
    type('Demo')
    await waitFor(() => expect(named()).toBe('Şəkər ×2, Yağ ×2+2 mal'), { timeout: 3000 })
  })

  it('saves the credit note from the chosen invoice and opens it', async () => {
    const api = server()
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await screen.findByText('CN/2026/000001')
    fireEvent.click(create())
    fireEvent.doubleClick(await screen.findByText('INV/2026/000001'))
    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })

    fireEvent.change(screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }), { target: { value: '1' } })
    // The note's date is the company's today, which arrives after the form; saved before it, the form only asks for the date.
    await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>(az['form.field.issueDate']).value).not.toBe(''))
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/credit-notes')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/credit-notes')[0].body).toMatchObject({ kind: 'return', lines: [{ invoiceLineId: 'l-1', quantity: '1' }] })
    await waitFor(() => expect(api.sent('GET', '/api/sales/invoices/c-9')).toHaveLength(1))
  })

  /** Qaytarmalar > Yarat > the invoice: the new credit note, started from the list. */
  async function startedFromTheList() {
    server()
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await screen.findByText('CN/2026/000001')
    fireEvent.click(create())
    fireEvent.doubleClick(await within(await screen.findByRole('dialog')).findByText('INV/2026/000001'))
    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })
  }

  const CLOSE = /^Bağla/
  const esc = () => fireEvent.keyDown(screen.getByRole('toolbar'), { key: 'Escape' })
  const onTheList = async () => {
    await screen.findByText('CN/2026/000001')
    expect(screen.queryByRole('heading', { name: /INV\/2026\/000001/ })).toBeNull()
    expect(screen.queryByRole('button', { name: CLOSE })).toBeNull()
  }

  it.each([
    ['Bağla', () => fireEvent.click(screen.getByRole('button', { name: CLOSE }))],
    ['Esc', esc],
  ])('goes back to the list on %s, not to the invoice it was made from (GH #819)', async (_, leave) => {
    await startedFromTheList()
    leave()
    await onTheList()
  })

  it('goes back to the list from the leave question too (GH #819)', async () => {
    await startedFromTheList()
    fireEvent.change(screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }), { target: { value: '1' } })
    fireEvent.click(screen.getByRole('button', { name: CLOSE }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: new RegExp(`^${az['form.leave.yes']}`) }))
    await onTheList()
  })

  it('goes back to the invoice when the credit note was started on the invoice (GH #819)', async () => {
    server()
    const onClose = vi.fn()
    wrap(<InvoiceForm id="i-1" onClose={onClose} />)
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${az['form.action.basedOn']}`) }))
    fireEvent.click(screen.getByRole('menuitem', { name: az['form.basedOn.creditNote'] }))
    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })

    fireEvent.click(screen.getByRole('button', { name: CLOSE }))

    await screen.findByRole('heading', { name: /INV\/2026\/000001/ })
    expect(screen.queryByRole('heading', { name: /yeni kredit qaiməsi/ })).toBeNull()
    expect(onClose).not.toHaveBeenCalled()
  })

  it('says a return is created from a posted invoice when the list is empty, and its button opens the picker', async () => {
    const api = server([])
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )

    expect(await screen.findByText(az['credit.empty.hint'])).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${az['state.empty.create']}`) }))

    const picker = await screen.findByRole('dialog')
    await within(picker).findByText('INV/2026/000001')
    expect(lists(api, 'invoice')[0].query.get('status')).toBe('posted')
  })

  it('keeps its own hint on the invoice list', async () => {
    stubApi({ [`GET ${LIST}`]: () => json(200, []) })
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await screen.findByText(az['journal.empty.hint'])
    expect(screen.queryByText(az['credit.empty.hint'])).toBeNull()
  })
})

describe('the based-on item for a credit note', () => {
  it('reads Return (credit note) in every language, built from the words of the Returns list and of the credit note', () => {
    expect(az['form.basedOn.creditNote']).toBe('Qaytarma (kredit qaiməsi)')
    expect(en['form.basedOn.creditNote']).toBe('Return (credit note)')
    // uk and pl are built the same way and are not read by a native speaker.
    expect(uk['form.basedOn.creditNote']).toBe('Повернення (кредит-нота)')
    expect(pl['form.basedOn.creditNote']).toBe('Zwrot (faktura korygująca)')
    for (const catalog of [az, en, uk, pl]) {
      const words = catalog['form.basedOn.creditNote']
      expect(words.toLowerCase()).toContain(catalog['journal.title.credit_note'].toLowerCase().slice(0, 4))
      expect(words).toContain(catalog['sales.kind.creditNote'].toLowerCase())
    }
  })
})

describe('a return being made, in its own window (decision 175)', () => {
  it('is not listed with the number or the date of the invoice it returns', async () => {
    server()
    const named = vi.fn()
    wrap(
      <DocumentWindowContext.Provider value={{ open: () => {}, close: () => {}, named }}>
        <InvoiceForm id="i-1" copyOf={null} startPanel="creditNote" onClose={() => {}} />
      </DocumentWindowContext.Provider>,
    )
    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })

    await waitFor(() => expect(named.mock.lastCall?.[1].party).toBe('Demo Müştəri MMC'))
    expect(named.mock.lastCall?.[1]).toEqual({ number: null, party: 'Demo Müştəri MMC', date: undefined })
  })
})
