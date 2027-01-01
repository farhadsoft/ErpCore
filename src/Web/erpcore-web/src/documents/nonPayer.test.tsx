import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InvoicePostConfirm } from '../journal/InvoicePostConfirm'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'
import { json, line, posted, preview, stored, stubApi, wrap } from './testing'

const permissions = { current: ['*'] }
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: permissions.current } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => {
  resetUnsavedChanges()
  permissions.current = ['*']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const milk = { ...line, unitCode: 'LTR' }
const free = { ...milk, vatRateCode: 'np', vatPercent: '0', vat: '0.00', gross: '20.00' }
const nonPayer = { isVatPayer: false, lines: [free], vat: '0.00', gross: '20.00' }

const lead = 'ƏDV hesablanmır.'
const notPayer = 'ƏDV yoxdur — şirkət ƏDV ödəyicisi deyil'
const wasNotPayer = 'ƏDV yoxdur — şirkət ƏDV ödəyicisi deyildi'

const status = (isVatPayer: boolean) => () => json(200, { today: '2026-12-25', isVatPayer, since: null, nextChange: null })

const text = (node: Element) => node.textContent!.replaceAll('\u00a0', ' ')
const lineTable = () => document.querySelector<HTMLTableElement>('table.document-lines')!
const headers = () => [...lineTable().querySelectorAll('thead th')].map(text)
const totals = () => text(document.querySelector('.document-totals')!)
const hasVatColumns = () => headers().some((header) => header.startsWith('ƏDV')) && headers().includes('Məbləğ')

async function open(patch: Parameters<typeof stored>[0], openSettings?: () => void) {
  stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored(patch)) })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} onOpenVatSettings={openSettings} />)
  await screen.findByRole('button', { name: 'Hərəkətlər' })
}

describe('an invoice of a company that is not a VAT payer (ERPCO-700)', () => {
  it('shows a saved draft with one total, no VAT column, and says why', async () => {
    await open({ ...nonPayer })

    expect(headers()).not.toContain('Məbləğ')
    expect(headers().filter((header) => header.startsWith('ƏDV'))).toEqual([])
    expect(headers().at(-1)).toBe('Cəmi')
    expect(lineTable().querySelectorAll('tfoot td.amount')).toHaveLength(1)
    expect(lineTable().querySelectorAll('tbody tr:first-child td')).toHaveLength(headers().length)
    expect(totals()).toBe(`Cəmi20,00 ₼${notPayer}`)
    expect(document.body.textContent).toContain(lead)
    expect(document.body.textContent).toContain('Sənədin tarixində şirkət ƏDV ödəyicisi deyil')
  })

  it('has no note above the lines on a phone, where the total says it (ERPCO-1026)', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ ...nonPayer })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    await waitFor(() => expect(text(document.body)).toContain(notPayer))
    expect(document.body.textContent).not.toContain(lead)
  })

  it('keeps every VAT column of a payer’s draft and says nothing', async () => {
    await open({ isVatPayer: true, lines: [milk] })

    expect(hasVatColumns()).toBe(true)
    expect(totals()).toContain('ƏDV 18%3,60 ₼')
    expect(document.body.textContent).not.toContain(lead)
    expect(document.body.textContent).not.toContain(notPayer)
  })

  it('offers the way to the tax settings only to a member who may change them', async () => {
    const opened = vi.fn()
    await open({ ...nonPayer }, opened)
    fireEvent.click(screen.getByRole('button', { name: 'Şirkət → Vergi' }))
    expect(opened).toHaveBeenCalledOnce()

    cleanup()
    permissions.current = ['sales.read', 'sales.write']
    await open({ ...nonPayer }, opened)
    expect(document.body.textContent).toContain(lead)
    expect(screen.queryByRole('button', { name: 'Şirkət → Vergi' })).toBeNull()
  })

  it('shows a posted invoice by what it was posted with, whatever today’s status is', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted({ ...nonPayer })),
      'GET /api/sales/vat-status': status(true),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: 'Hərəkətlər' })

    expect(headers().filter((header) => header.startsWith('ƏDV'))).toEqual([])
    expect(totals()).toContain(wasNotPayer)
    expect(document.body.textContent).not.toContain(lead)
  })

  it('takes a new draft from today’s status, then from the status on the date it is priced for', async () => {
    const api = stubApi({
      'GET /api/sales/vat-status': status(false),
      'POST /api/sales/invoices/preview': () => {
        const sent = api.sent('POST', '/api/sales/invoices/preview').at(-1)!.body as { issueDate: string }
        const payer = sent.issueDate < '2026-12-01'
        return json(200, { ...preview, isVatPayer: payer })
      },
    })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    await waitFor(() => expect(document.body.textContent).toContain(lead))
    expect(headers().filter((header) => header.startsWith('ƏDV'))).toEqual([])

    fireEvent.click(screen.getByRole('button', { name: 'Məhsul 1' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 1' }), { target: { value: '10' } })
    await waitFor(() => expect(totals()).toContain('133,33'))
    fireEvent.change(screen.getByLabelText(/^Tarix/), { target: { value: '2026-11-30' } })

    await waitFor(() => expect(hasVatColumns()).toBe(true))
    expect(document.body.textContent).not.toContain(lead)
  })

  it('shows a new draft of a payer as before', async () => {
    const api = stubApi({ 'GET /api/sales/vat-status': status(true) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    await waitFor(() => expect(api.sent('GET', '/api/sales/vat-status')).toHaveLength(1))
    expect(hasVatColumns()).toBe(true)
    expect(document.body.textContent).not.toContain(lead)
  })

  it('asks before posting with the one total and no "with VAT" figure', async () => {
    await open({ ...nonPayer })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    const dialog = await screen.findByRole('alertdialog')

    const list = within(dialog).getByRole('group', { name: 'Sənədin sətirləri' })
    expect(within(list).getAllByRole('columnheader').map(text).at(-1)).toBe('Cəmi')
    expect(text(dialog)).toContain('Cəmi20,00 ₼')
    expect(text(dialog)).not.toContain('Yekun məbləğ')
    expect(text(dialog)).toContain(notPayer)
  })

  it('asks the same from the invoice list, and says nothing of it for a payer', async () => {
    const row = stored({ ...nonPayer })
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, row) })
    wrap(<InvoicePostConfirm row={row} details={() => []} onConfirm={() => undefined} onCancel={() => undefined} />)
    await waitFor(() => expect(text(screen.getByRole('alertdialog'))).toContain(notPayer))
    expect(text(screen.getByRole('alertdialog'))).not.toContain('Yekun məbləğ')

    cleanup()
    const paid = stored({ isVatPayer: true, lines: [milk] })
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, paid) })
    wrap(<InvoicePostConfirm row={paid} details={() => []} onConfirm={() => undefined} onCancel={() => undefined} />)
    await waitFor(() => expect(text(screen.getByRole('alertdialog'))).toContain('Süd 1 L'))
    expect(text(screen.getByRole('alertdialog'))).toContain('Yekun məbləğ')
    expect(text(screen.getByRole('alertdialog'))).not.toContain(notPayer)
  })

  it('hides the VAT columns of a new order too', async () => {
    stubApi({ 'GET /api/sales/vat-status': status(false) })
    wrap(<OrderForm id={null} onClose={() => undefined} onOpenInvoice={() => undefined} />)

    await waitFor(() => expect(totals()).toContain(notPayer))
    expect(headers().filter((header) => header.startsWith('ƏDV'))).toEqual([])
    expect(headers()).not.toContain('Məbləğ')
  })
})
