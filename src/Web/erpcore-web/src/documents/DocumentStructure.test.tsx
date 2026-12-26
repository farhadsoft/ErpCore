import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DocumentStructureDialog, type StructureStart } from './DocumentStructureDialog'
import { json, posted, stored, stubApi, wrap } from './testing'
import az from '../locales/az.json'

/* The document structure: one tree from any document of the chain, the documents' own amounts, and the payments under it,
   left out (with a note) when the user may not read them. */

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const order = {
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  number: 'SF/2026/0007',
  orderDate: '2026-12-04',
  status: 'invoiced',
  invoiceId: 'i-1',
  markedForDeletion: false,
  lines: [],
  version: 2,
}
const invoice = posted({ id: 'i-1', orderId: 'o-1', number: 'INV/2026/000001', gross: '236.00' })
const note = (id: string, number: string, gross: string) =>
  posted({ id, kind: 'credit_note', number, correctsInvoiceId: 'i-1', gross, issueDate: '2026-12-06' })
const notes = [note('k-2', 'KOR/2026/0002', '23.60'), note('k-1', 'KOR/2026/0001', '47.20')]
// Another invoice's credit note: the list answers it only when the request forgets to name the invoice.
const foreign = note('k-9', 'KOR/2026/0009', '999.00')
const payments = [{ id: 'p-1', invoiceId: 'i-1', paymentDate: '2026-12-07', method: 'bank', amount: '100.00', currency: 'AZN' }]
const receivable = { invoiceId: 'i-1', gross: '236.00', credited: '70.80', paid: '100.00', outstanding: '65.20', currency: 'AZN' }

function chainApi(paymentsAllowed = true) {
  const api = stubApi({
    'GET /api/sales/orders/o-1': () => json(200, order),
    'GET /api/sales/invoices/i-1': () => json(200, invoice),
    'GET /api/sales/invoices/k-1': () => json(200, notes[1]),
    'GET /api/sales/invoices/k-2': () => json(200, notes[0]),
    'GET /api/sales/invoices': () => {
      const query = api.calls[api.calls.length - 1].query
      return json(200, query.get('correctsInvoiceId') === 'i-1' ? notes : [foreign, ...notes, invoice])
    },
    'GET /api/payments/payments': () => (paymentsAllowed ? json(200, payments) : json(403, { title: 'Forbidden' })),
    'GET /api/payments/receivables/i-1': () => (paymentsAllowed ? json(200, receivable) : json(403, { title: 'Forbidden' })),
  })
  return api
}

async function open(start: StructureStart) {
  wrap(<DocumentStructureDialog start={start} onClose={() => undefined} />)
  const dialog = await screen.findByRole('dialog', { name: 'Sənəd strukturu' })
  const tree = await within(dialog).findByRole('list', { name: 'Sənəd strukturu' })
  return { dialog, tree }
}

/** The tree's rows without the "this document" marker, so trees opened from different documents compare equal. */
const rows = (tree: HTMLElement) =>
  [...tree.querySelectorAll('.structure-row')].map((row) => row.textContent!.replace('(bu sənəd)', '').trim())

describe('document structure', () => {
  it('names the order by its number and date (ERPCO-584)', async () => {
    chainApi()
    const { tree } = await open({ kind: 'invoice', id: 'i-1' })
    expect(rows(tree)[0]).toBe('Sifariş SF/2026/0007, 04.12.2026')
  })

  it('shows the same chain from the order, the invoice and a credit note, marking where it was opened', async () => {
    const trees: string[][] = []
    for (const start of [
      { kind: 'order', id: 'o-1' },
      { kind: 'invoice', id: 'i-1' },
      { kind: 'credit_note', id: 'k-1' },
    ] as const) {
      chainApi()
      const { tree } = await open(start)
      await screen.findByRole('table', { name: 'Ödənişlər' })
      trees.push(rows(tree))
      expect(tree.querySelector('[aria-current="true"]')!.textContent).toContain(
        start.kind === 'order' ? 'Sifariş' : start.kind === 'invoice' ? 'INV/2026/000001' : 'KOR/2026/0001',
      )
      cleanup()
      vi.unstubAllGlobals()
    }

    expect(trees[0]).toHaveLength(4) // order, invoice, two credit notes
    expect(trees[1]).toEqual(trees[0])
    expect(trees[2]).toEqual(trees[0])
  })

  it('marks an undone payment and shows the undo with its reason (GH #95)', async () => {
    const undone = [
      { ...payments[0], id: 'p-2', kind: 'payment_undo', amount: '-100.00', reversesId: 'p-1', reason: 'Səhv məbləğ' },
      { ...payments[0], reversedById: 'p-2' },
    ]
    stubApi({
      'GET /api/sales/orders/o-1': () => json(200, order),
      'GET /api/sales/invoices/i-1': () => json(200, invoice),
      'GET /api/sales/invoices': () => json(200, []),
      'GET /api/payments/payments': () => json(200, undone),
      'GET /api/payments/receivables/i-1': () => json(200, receivable),
    })
    const { dialog } = await open({ kind: 'invoice', id: 'i-1' })
    const table = await within(dialog).findByRole('table', { name: 'Ödənişlər' })

    // Oldest first: the payment, then its undo.
    const [original, undo] = [...table.querySelectorAll('tbody tr')].map((row) => row.querySelectorAll('td')[1].textContent)
    expect(original).toBe(az['journal.entry.payment'] + az['journal.entry.reversed'])
    expect(undo).toBe(az['journal.entry.reversal'] + 'Səhv məbləğ')
  })

  it('lists only the credit notes of this invoice, and its amounts are the documents\' and the receivable\'s own', async () => {
    const api = chainApi()
    const { dialog, tree } = await open({ kind: 'invoice', id: 'i-1' })
    await within(dialog).findByRole('table', { name: 'Ödənişlər' })

    const [listCall] = api.sent('GET', '/api/sales/invoices')
    expect(listCall.query.get('correctsInvoiceId')).toBe('i-1')
    expect(tree.textContent).not.toContain('KOR/2026/0009')
    expect(tree.textContent).toContain('KOR/2026/0001')
    expect(tree.textContent).toContain('KOR/2026/0002')

    const text = rows(tree).join(' | ')
    for (const amount of ['236,00', '23,60', '47,20']) expect(text).toContain(amount)
    const totals = dialog.querySelector('.structure-totals')!.textContent!
    for (const amount of ['236,00', '70,80', '100,00', '65,20']) expect(totals).toContain(amount)
    expect(api.sent('GET', '/api/payments/payments')[0].query.get('invoiceId')).toBe('i-1')
  })

  it('still shows the order, the invoice and its credit notes when payments are not the user\'s to read', async () => {
    chainApi(false)
    const { dialog, tree } = await open({ kind: 'credit_note', id: 'k-2' })
    await within(dialog).findByText('Ödənişlər göstərilmir: onlara girişiniz yoxdur.')
    expect(rows(tree)).toHaveLength(4)
    expect(tree.textContent).toContain('Sifariş')
    expect(tree.textContent).toContain('INV/2026/000001')
    expect(tree.textContent).toContain('KOR/2026/0002')
    expect(within(dialog).queryByRole('table')).toBeNull()
    expect(dialog.querySelector('.structure-totals')).toBeNull()
  })
  it('lists money taken and given back from the oldest, each with the sign the server gave it', async () => {
    const row = (id: string, date: string, method: string, amount: string, kind?: string) =>
      ({ id, invoiceId: 'i-1', paymentDate: date, method, amount, currency: 'AZN', kind })
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, { ...invoice, orderId: null }),
      'GET /api/sales/invoices': () => json(200, notes),
      // The server's order: newest first. The bank row does not say what it is, so it is a payment.
      'GET /api/payments/payments': () =>
        json(200, [
          row('r-1', '2026-12-09', 'cash', '-59.00', 'refund'),
          row('p-2', '2026-12-08', 'card', '136.00', 'payment'),
          row('p-1', '2026-12-07', 'bank', '100.00'),
        ]),
      'GET /api/payments/receivables/i-1': () => json(200, receivable),
    })
    const { dialog } = await open({ kind: 'invoice', id: 'i-1' })
    const table = await within(dialog).findByRole('table', { name: 'Ödənişlər' })
    const shown = [...table.querySelectorAll('tbody tr')].map((line) =>
      [...line.querySelectorAll('td')].map((cell) => cell.textContent!.replace(/\s/g, ' ').replace('\u2212', '-')),
    )
    expect(shown).toEqual([
      ['07.12.2026', 'Ödəniş', 'Bank', '100,00 ₼'],
      ['08.12.2026', 'Ödəniş', 'Kart', '136,00 ₼'],
      ['09.12.2026', 'Pul qaytarılması', 'Nağd', '-59,00 ₼'],
    ])
    expect(dialog.textContent).not.toMatch(/[-\u2212]\s*[-\u2212]/)
  })

  it('counts only posted credit notes: drafts and marked drafts are labelled and not shown as a minus', async () => {
    const draft = { ...note('k-3', 'x', '11.80'), status: 'draft', number: null }
    const markedDraft = { ...note('k-4', 'x', '5.90'), status: 'draft', number: null, markedForDeletion: true }
    const markedInvoice = { ...invoice, markedForDeletion: true }
    stubApi({
      'GET /api/sales/orders/o-1': () => json(200, order),
      'GET /api/sales/invoices/i-1': () => json(200, markedInvoice),
      'GET /api/sales/invoices': () => json(200, [notes[1], draft, markedDraft]),
      'GET /api/payments/payments': () => json(200, []),
      'GET /api/payments/receivables/i-1': () => json(200, { ...receivable, credited: '47.20', paid: '0.00', outstanding: '188.80' }),
    })
    const { tree } = await open({ kind: 'order', id: 'o-1' })
    await waitFor(() => expect(rows(tree)).toHaveLength(5))
    const [, invoiceRow, postedRow, draftRow, markedRow] = rows(tree)

    expect(invoiceRow).toContain('Silinməyə işarəli')
    expect(postedRow).toMatch(/[-\u2212]47,20/)
    expect(postedRow).not.toContain('hesablanmır')
    for (const row of [draftRow, markedRow]) {
      expect(row).toContain('Qaralama')
      expect(row).toContain('hesablanmır')
      expect(row).not.toMatch(/[-\u2212]\s*\d/)
    }
    expect(draftRow).not.toContain('Silinməyə işarəli')
    expect(markedRow).toContain('Silinməyə işarəli')
    // The label stands apart from the date, also in the current document's bold name.
    for (const row of [invoiceRow, markedRow]) expect(row).toMatch(/\d{4} Silinməyə işarəli/)
  })
})

describe('document structure of an order sold in parts', () => {
  const second = posted({ id: 'i-2', orderId: 'o-1', number: 'INV/2026/000002', issueDate: '2026-12-08', gross: '59.00' })
  const draft = stored({ id: 'i-2', orderId: 'o-1', issueDate: '2026-12-08', gross: '59.00' })
  const listed = (id: string) => ({ id, number: null, status: 'draft', issueDate: '2026-12-04', warehouseId: 'w-1', markedForDeletion: false })
  const money: Record<string, unknown> = {
    'i-1': receivable,
    'i-2': { invoiceId: 'i-2', gross: '59.00', credited: '0.00', paid: '59.00', outstanding: '0.00', currency: 'AZN' },
  }
  // The second invoice's money is older than the first one's: the history is by date, not by invoice.
  const paid: Record<string, unknown[]> = {
    'i-1': payments,
    'i-2': [{ ...payments[0], id: 'p-2', invoiceId: 'i-2', paymentDate: '2026-12-06', method: 'cash', amount: '59.00' }],
  }
  const partsApi = (other: typeof second | typeof draft = second) => {
    const api = stubApi({
      'GET /api/sales/orders/o-1': () => json(200, { ...order, status: 'draft', invoices: [listed('i-1'), listed('i-2')] }),
      'GET /api/sales/invoices/i-1': () => json(200, invoice),
      'GET /api/sales/invoices/i-2': () => json(200, other),
      'GET /api/sales/invoices': () => json(200, []),
      'GET /api/payments/payments': () => json(200, paid[api.calls[api.calls.length - 1].query.get('invoiceId')!]),
      'GET /api/payments/receivables/i-1': () => json(200, money['i-1']),
      'GET /api/payments/receivables/i-2': () => json(200, money['i-2']),
    })
    return api
  }
  const cells = (table: HTMLElement) =>
    [...table.querySelectorAll('tbody tr')].map((line) =>
      [...line.querySelectorAll('th, td')].map((cell) => cell.textContent!.replace(/\s/g, ' ')),
    )

  it('shows the money of every posted invoice by itself, and the payments of all of them from the oldest', async () => {
    partsApi()
    const { dialog, tree } = await open({ kind: 'order', id: 'o-1' })
    expect(rows(tree)).toHaveLength(3)
    const history = await within(dialog).findByRole('table', { name: 'Ödənişlər' })

    expect(cells(dialog.querySelector<HTMLElement>('.structure-balances')!)).toEqual([
      ['INV/2026/000001', '236,00 ₼', '70,80 ₼', '100,00 ₼', '65,20 ₼'],
      ['INV/2026/000002', '59,00 ₼', '0,00 ₼', '59,00 ₼', '0,00 ₼'],
    ])
    expect(cells(history)).toEqual([
      ['06.12.2026', 'INV/2026/000002', az['journal.entry.payment'], 'Nağd', '59,00 ₼'],
      ['07.12.2026', 'INV/2026/000001', az['journal.entry.payment'], 'Bank', '100,00 ₼'],
    ])
    expect(dialog.querySelector('.structure-totals')).toBeNull()
    // On a narrow screen the word "payment" is left out of these rows.
    expect(history.querySelectorAll('tbody td[data-plain]')).toHaveLength(2)
  })

  it('names no invoice beside the money when only one of them is posted, and asks for no money of a draft', async () => {
    const api = partsApi(draft)
    const { dialog, tree } = await open({ kind: 'order', id: 'o-1' })
    expect(rows(tree)).toHaveLength(3)
    const history = await within(dialog).findByRole('table', { name: 'Ödənişlər' })

    expect(cells(history)[0]).toHaveLength(4)
    expect(dialog.querySelector('.structure-balances')).toBeNull()
    expect(dialog.querySelector('.structure-totals')!.textContent).toContain('65,20')
    expect(api.sent('GET', '/api/payments/payments').map((call) => call.query.get('invoiceId'))).toEqual(['i-1'])
  })

  it('shows only the money of the invoice it was opened from', async () => {
    const api = partsApi()
    const { dialog, tree } = await open({ kind: 'invoice', id: 'i-2' })
    expect(rows(tree)).toHaveLength(3)
    await within(dialog).findByRole('table', { name: 'Ödənişlər' })
    expect(dialog.querySelector('.structure-balances')).toBeNull()
    expect(api.sent('GET', '/api/payments/payments').map((call) => call.query.get('invoiceId'))).toEqual(['i-2'])
  })
})
