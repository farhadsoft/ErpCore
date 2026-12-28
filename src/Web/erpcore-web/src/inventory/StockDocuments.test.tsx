import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import type { PostingKind, StockDocument, StockDocumentRow } from './api'
import { StockDocuments } from './StockDocuments'

/* GH #772: the journals of the three posted stock documents and the read-only view. The server half is not merged yet, so
 * these answers are the shapes of the approved plan. */

vi.mock('../metadata/useRecordNames', () => ({
  useRecordSummaries: () => ({
    'p-1': { name: 'Süd 1 L', code: 'SD-1', unit: 'C62' },
    'p-2': { name: 'Çörək', code: null, unit: 'KGM' },
    'p-3': { name: '', code: null, unit: null },
    'p-4': { name: 'Paket', code: 'PK', unit: 'PAK' },
  }),
}))

const DOCUMENTS = '/api/inventory/documents'
const warehouses = [
  { id: 'w-1', code: '01', name: 'Əsas anbar', isActive: true, negativeStockPolicy: 'block' },
  { id: 'w-2', code: '02', name: 'Mağaza', isActive: true, negativeStockPolicy: 'block' },
]

const row: StockDocumentRow = {
  id: 'd-1',
  kind: 'receipt',
  number: 'MD-000012',
  documentDate: '2026-12-22',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  comment: 'Təchizatçıdan',
  lineCount: 2,
  hasZeroCost: false,
}

const header = { kind: row.kind, number: row.number, documentDate: row.documentDate, status: row.status, comment: row.comment }

const receipt: StockDocument = {
  ...header,
  id: 'd-1',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  lines: [
    { lineNo: 1, productId: 'p-1', quantity: '10', unitCost: '1.25', totalCost: { amount: '12.50', currency: 'AZN' } },
    { lineNo: 2, productId: 'p-2', quantity: '4', unitCost: '0', totalCost: { amount: '0.00', currency: 'AZN' } },
  ],
}

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function stubApi(rows: StockDocumentRow[], document: StockDocument = receipt, next: string | null = null) {
  const asked: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), window.location.origin)
      asked.push(url)
      if (url.pathname === '/api/inventory/warehouses') return json(200, warehouses)
      if (url.pathname === DOCUMENTS) return json(200, { items: rows, nextCursor: url.searchParams.has('cursor') ? null : next })
      if (url.pathname === `${DOCUMENTS}/${document.id}`) return json(200, document)
      return json(404, { title: 'Not stubbed' })
    }),
  )
  return { lists: () => asked.filter((url) => url.pathname === DOCUMENTS) }
}

function show(kind: PostingKind) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <InWindows>
          <StockDocuments kind={kind} />
        </InWindows>
      </main>
    </IntlProvider>,
  )
}

const toolbarButtons = () => Array.from(screen.getByRole('toolbar').querySelectorAll('button'), (button) => button.textContent)
// The list stays mounted under a document's window: the tables that count are those of the window in front.
const front = () => document.querySelector('.window-pane:not([hidden])')!
const bodyRows = () => Array.from(front().querySelectorAll<HTMLTableRowElement>('tbody tr'))
const headers = () => Array.from(front().querySelectorAll('thead th'), (cell) => cell.textContent)
const cells = (index: number) =>
  Array.from(bodyRows()[index].querySelectorAll('td'), (cell) => cell.textContent?.replace(/\s/g, ' '))
const open = async (number: string) => {
  fireEvent.click(await screen.findByRole('button', { name: number }))
  await screen.findByText(az['stockDoc.locked'])
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('stock document journals (GH #772)', () => {
  it('asks for its own kind and lists number, date, warehouse, line count and comment', async () => {
    const api = stubApi([row, { ...row, id: 'd-2', number: null, comment: null, lineCount: 1, hasZeroCost: true }])
    show('receipt')

    await waitFor(() => expect(bodyRows()).toHaveLength(2))
    await waitFor(() => expect(cells(0)).toContain('Əsas anbar'))
    expect(api.lists()[0].searchParams.get('kind')).toBe('receipt')
    // No name on a document posted before it was recorded.
    expect(cells(0).slice(1)).toEqual(['MD-000012', '22.12.2026', 'Əsas anbar', '2', '—', 'Təchizatçıdan'])
    expect(cells(1)[1]).toBe(`—${az['stockDoc.zeroCost']}`)
    // The note is beside the button, not part of its name.
    expect(screen.getByRole('button', { name: '—' })).toBeTruthy()
  })

  it('offers only the actions it has: new and open (GH #883)', async () => {
    stubApi([row])
    show('receipt')
    await waitFor(() => expect(bodyRows()).toHaveLength(1))

    expect(toolbarButtons()).toEqual([`${az['journal.action.create']}Ins`, `${az['journal.action.open']}F2`])
  })

  it('shows both warehouses of a transfer', async () => {
    const api = stubApi([{ ...row, targetWarehouseId: 'w-2' }])
    show('transfer')

    await waitFor(() => expect(cells(0)).toContain('Mağaza'))
    expect(api.lists()[0].searchParams.get('kind')).toBe('transfer')
    expect(headers()).toContain(az['posting.from'])
    expect(headers()).toContain(az['posting.to'])
  })

  it('turns the page with the cursor of the answer', async () => {
    const api = stubApi([row], receipt, 'k-2')
    show('issue')

    fireEvent.click(await screen.findByRole('button', { name: az['records.pager.next'] }))
    await waitFor(() => expect(api.lists().at(-1)!.searchParams.get('cursor')).toBe('k-2'))
  })

  it('has no accessibility violations', async () => {
    stubApi([{ ...row, hasZeroCost: true }])
    show('receipt')
    await waitFor(() => expect(cells(0)).toContain('Əsas anbar'))
    const result = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })
    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })
})

describe('a posted stock document (GH #772)', () => {
  it('opens read only with unit and total cost, and warns about a line that cost nothing', async () => {
    stubApi([row])
    show('receipt')
    await open('MD-000012')

    expect(screen.getByRole('heading').parentElement!.textContent).toBe(`${az['nav.item.goodsReceipt']} MD-000012, 22.12.2026`)
    expect(headers()).toContain(az['posting.unitCost'])
    expect(headers()).toContain(az['journal.column.totalCost'])
    expect(cells(0)[1]).toBe('Süd 1 L SD-1')
    const warnings = screen.getAllByRole('alert').map((alert) => alert.textContent)
    expect(warnings).toEqual([az['stockDoc.zeroCost.receipt'].replace('{line}', '2').replace('{product}', 'Çörək')])
    for (const field of front().querySelectorAll<HTMLInputElement>('input, textarea')) expect(field.readOnly).toBe(true)
    expect(screen.queryByRole('button', { name: az['journal.action.post'] })).toBeNull()
  })

  it('names each product with its code and unit, and drops the empty zeros but not a unit cost (GH #967)', async () => {
    const line = (lineNo: number, productId: string, quantity: string) => ({
      lineNo,
      productId,
      quantity,
      unitCost: '3.2000',
      totalCost: { amount: '1.00', currency: 'AZN' },
    })
    stubApi([row], {
      ...receipt,
      lines: [line(1, 'p-1', '100.0000'), line(2, 'p-2', '2.5000'), line(3, 'p-3', '7.0000'), line(4, 'p-4', '24.0000')],
    })
    show('receipt')
    await open('MD-000012')

    expect([0, 1, 2, 3].map((index) => cells(index).slice(1, 4))).toEqual([
      ['Süd 1 L SD-1', '100 Ədəd', '3,2000'],
      ['Çörək', '2,5 Kiloqram', '3,2000'],
      // A product the person may not read: a dash and the number alone.
      ['—', '7', '3,2000'],
      ['Paket PK', '24 PAK', '3,2000'],
    ])
    // The code stands apart so it can be grey, and on a phone go on its own line; no code, no element.
    expect([...document.querySelectorAll('tbody .product-code')].map((code) => code.textContent)).toEqual(['SD-1', 'PK'])
  })

  it('names the code in the zero-cost sentence (GH #967)', async () => {
    stubApi([row], {
      ...receipt,
      lines: [{ lineNo: 1, productId: 'p-1', quantity: '1', unitCost: '0.0000', totalCost: { amount: '0.00', currency: 'AZN' } }],
    })
    show('receipt')
    await open('MD-000012')

    expect(screen.getByRole('alert').textContent).toBe(
      az['stockDoc.zeroCost.receipt'].replace('{line}', '1').replace('{product}', 'Süd 1 L, SD-1'),
    )
  })

  it('has "Print" and "Close" on its toolbar, nothing else (GH #883, ERPCO-772)', async () => {
    stubApi([row])
    show('receipt')
    await open('MD-000012')

    expect(toolbarButtons()).toEqual([az['reports.print'], `${az['form.close']}Esc`])
  })

  it('has no cost column, total or warning when the server leaves the costs out', async () => {
    stubApi([row], { ...receipt, lines: [{ lineNo: 1, productId: 'p-1', quantity: '3' }] })
    show('issue')
    await open('MD-000012')

    expect(headers()).toEqual([az['form.line.no'], az['form.line.product'], az['posting.quantity']])
    expect(screen.queryByText(az['journal.column.totalCost'])).toBeNull()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('warns about an issue line by its total cost, not by the rounded unit cost', async () => {
    stubApi([row], {
      ...receipt,
      lines: [
        { lineNo: 1, productId: 'p-1', quantity: '1', unitCost: '0', totalCost: { amount: '0.01', currency: 'AZN' } },
        { lineNo: 2, productId: 'p-2', quantity: '1', unitCost: '0', totalCost: { amount: '0.00', currency: 'AZN' } },
      ],
    })
    show('issue')
    await open('MD-000012')

    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toEqual([
      az['stockDoc.zeroCost.issue'].replace('{line}', '2').replace('{product}', 'Çörək'),
    ])
  })

  it('goes back to the journal on "Close" and on Escape', async () => {
    stubApi([row])
    show('receipt')
    await open('MD-000012')
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${az['form.close']}`) }))
    await waitFor(() => expect(bodyRows()).toHaveLength(1))

    await open('MD-000012')
    fireEvent.keyDown(screen.getByRole('button', { name: new RegExp(`^${az['form.close']}`) }), { key: 'Escape' })
    await waitFor(() => expect(screen.queryByText(az['stockDoc.locked'])).toBeNull())
  })
})
