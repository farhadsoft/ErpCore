import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InvoicePostConfirm } from '../journal/InvoicePostConfirm'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, preview, stored, stubApi, wrap } from './testing'

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const milk = { ...line, unitCode: 'LTR' }
const second = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Quraşdırma', unitCode: 'HUR', quantity: '1.500', gross: '35.40' }

/** Opens the stored draft and presses Təsdiqlə. */
async function ask(patch: Parameters<typeof stored>[0] = {}) {
  stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [milk], ...patch })) })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('button', { name: 'Hərəkətlər' })
  fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
  // The question comes once the shop's buyers are read (GH #1583).
  await screen.findByRole('alertdialog')
  return question()
}

function question() {
  const dialog = screen.getByRole('alertdialog')
  const said = () => dialog.textContent!.replaceAll('\u00a0', ' ')
  const list = () => within(dialog).getByRole('group', { name: 'Sənədin sətirləri' })
  const cells = () =>
    within(list())
      .getAllByRole('row')
      .map((row) => Array.from(row.children, (cell) => cell.textContent!.replaceAll('\u00a0', ' ')))
  return { dialog, said, cells }
}

describe('the question before posting an invoice (GH #968)', () => {
  it('names the warehouse and shows the lines with their server amounts, for one unit', async () => {
    const { said, cells } = await ask()
    await waitFor(() => expect(said()).toContain('AnbarƏsas anbar'))
    expect(cells()).toEqual([
      ['№', 'Məhsul', 'Miqdar', 'Vahid', 'Yekun məbləğ'],
      ['1', 'Süd 1 L', '2', 'Litr', '23,60 ₼'],
    ])
    expect(said()).toContain('Sətir sayı1')
    expect(said()).toContain('Cəmi miqdar2 Litr')
    expect(said()).toContain('Yekun məbləğ23,60 ₼')
  })

  it('gives one quantity per unit and never adds two units together', async () => {
    const { said, cells } = await ask({ lines: [milk, second], gross: '59.00' })
    expect(cells()).toHaveLength(3)
    expect(said()).toContain('Sətir sayı2')
    expect(said()).toContain('Cəmi miqdar2 Litr · 1,5 Saat')
    expect(said()).toContain('Yekun məbləğ59,00 ₼')
  })

  it('shows no amount for a line the server has not priced yet, then the previewed one', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [milk] })),
      'POST /api/sales/invoices/preview': () => json(200, preview),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: 'Hərəkətlər' })
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    await screen.findByRole('alertdialog')
    const { said, cells } = question()
    expect(cells()[1]).toEqual(['1', 'Süd 1 L', '3', 'Litr', ''])
    expect(said()).not.toContain('23,60')
    await waitFor(() => expect(cells()[1]).toEqual(['1', 'Süd 1 L', '3', 'Litr', '133,33 ₼']))
    expect(said()).toContain('Yekun məbləğ133,33 ₼')
  })

  it('promises a credit note only for an invoice: nothing is made from a credit note', async () => {
    const invoice = await ask()
    expect(invoice.said()).toContain('dəyişdirilə bilməz; düzəliş kredit qaiməsi ilə edilir.')
    for (const creditKind of ['return', 'price'] as const) {
      cleanup()
      const { said } = await ask({ kind: 'credit_note', creditKind, correctsInvoiceId: 'i-0' })
      expect(said()).toContain('Sənəd təsdiqlənəcək və sonra dəyişdirilə bilməz.')
      expect(said()).not.toContain('düzəliş')
    }
  })

  it('shows a returning credit note with its warehouse and total quantity', async () => {
    const { said, cells } = await ask({ kind: 'credit_note', creditKind: 'return', correctsInvoiceId: 'i-0' })
    await waitFor(() => expect(said()).toContain('AnbarƏsas anbar'))
    expect(cells()[0]).toEqual(['№', 'Məhsul', 'Miqdar', 'Vahid', 'Yekun məbləğ'])
    expect(said()).toContain('Cəmi miqdar2 Litr')
  })

  it('shows a price credit note with the new price, without a warehouse or a total quantity, since nothing moves', async () => {
    const { said, cells } = await ask({
      kind: 'credit_note',
      creditKind: 'price',
      correctsInvoiceId: 'i-0',
      lines: [{ ...milk, newUnitPrice: '8.0000', gross: '4.72' }],
      gross: '4.72',
    })
    // Only after the warehouse list has arrived does the next "no warehouse" mean something.
    const warehouse = () => document.querySelector<HTMLInputElement>('.invoice-header [aria-label="Anbar"]')!
    await waitFor(() => expect(warehouse().value).toBe('Əsas anbar'))
    expect(cells()).toEqual([
      ['№', 'Məhsul', 'Miqdar', 'Vahid', 'Yeni qiymət', 'Yekun məbləğ'],
      ['1', 'Süd 1 L', '2', 'Litr', '8,00', '4,72 ₼'],
    ])
    expect(said()).not.toContain('Əsas anbar')
    expect(said()).not.toContain('Cəmi miqdar')
    expect(said()).toContain('Sətir sayı1')
    expect(said()).toContain('Yekun məbləğ4,72 ₼')
  })

  it('keeps the unit of a copied line, which has no saved line of its own yet', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [milk] })) })
    wrap(<InvoiceForm id={null} copyOf="i-1" onClose={() => undefined} />)
    const post = await screen.findByRole('button', { name: 'Təsdiqlə' })
    // A copy starts without dates; pressed before the company's today arrives, Təsdiqlə only asks for them.
    await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>('Satış tarixi').value).not.toBe(''))
    fireEvent.click(post)
    await waitFor(() => expect(question().cells()[1].slice(0, 4)).toEqual(['1', 'Süd 1 L', '2', 'Litr']))
  })
})

/* The closed period is said in the question, not only by the refusal after "Yes" (ERPCO-1072). The draft is dated 05.12.2026. */
describe('the question about a draft dated in the closed period', () => {
  const calendar = (closedUntil: string | null) => () => json(200, { timeZone: 'Asia/Baku', today: '2026-12-31', closedUntil })
  const warning = () => screen.queryByRole('alert')?.textContent ?? ''

  async function askClosed(closedUntil: string | null, patch: Parameters<typeof stored>[0] = {}) {
    const read = vi.fn(calendar(closedUntil))
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [milk], ...patch })),
      'GET /api/identity/company/calendar': read,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: 'Hərəkətlər' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    await screen.findByRole('alertdialog')
    return read
  }

  it('warns for a date on the last closed day and says what to do', async () => {
    await askClosed('2026-12-05')
    await waitFor(() => expect(warning()).toContain('Dövr 05.12.2026 tarixinədək bağlıdır, qaimənin tarixi isə 05.12.2026'))
    expect(warning()).toContain('Qaimədə daha sonrakı tarix seçin.')
  })

  it('tells a credit note draft to be replaced, since it cannot be changed', async () => {
    await askClosed('2026-12-31', { kind: 'credit_note', creditKind: 'return', correctsInvoiceId: 'i-0' })
    await waitFor(() => expect(warning()).toContain('kredit qaiməsinin tarixi isə 05.12.2026'))
    expect(warning()).toContain('yeni kredit qaiməsi yaradın')
  })

  it.each([['2026-12-04'], [null]])('says nothing when the books are closed until %s', async (closedUntil) => {
    const read = await askClosed(closedUntil)
    await waitFor(() => expect(question().said()).toContain('AnbarƏsas anbar'))
    // The form and the question each read the calendar: an answer not yet on screen would say nothing too.
    await waitFor(() => expect(read).toHaveBeenCalled())
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)))
    expect(warning()).toBe('')
  })

  it('warns in the question asked from the invoice list', async () => {
    const row = stored({ lines: [milk] })
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, row),
      'GET /api/identity/company/calendar': calendar('2026-12-31'),
    })
    wrap(<InvoicePostConfirm row={row} details={() => []} onConfirm={() => undefined} onCancel={() => undefined} />)
    await waitFor(() => expect(warning()).toContain('Dövr 31.12.2026 tarixinədək bağlıdır'))
  })
})
