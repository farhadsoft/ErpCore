import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { RecordSummary } from '../metadata/references'
import { resetUnsavedChanges } from '../unsaved'
import type { StockDocument } from './api'
import { StockDocumentView } from './StockDocumentView'

/* ERPCO-772: the goods receipt on paper, as drawn in ERPCO-773. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))

const records: Record<string, Record<string, RecordSummary>> = {
  product: {
    'p-oil': { name: 'Qarğıdalı yağı', code: null, unit: 'C62' },
    'p-pan': { name: 'Tava', code: null, unit: 'C62' },
    'p-rice': { name: 'Düyü', code: null, unit: 'KGM' },
  },
}
const money = (amount: string) => ({ amount, currency: 'AZN' })
const posted = (): StockDocument => ({
  id: 'd-1',
  kind: 'receipt',
  status: 'posted',
  number: 'MD/2026/0001',
  documentDate: '2026-12-27',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  supplierName: 'Xəzər Topdan',
  comment: 'daxili qeyd',
  lines: [
    { lineNo: 1, productId: 'p-oil', quantity: '200.0000', unitCost: '4.5000', totalCost: money('900.00') },
    { lineNo: 2, productId: 'p-pan', quantity: '71.0000', unitCost: '3.1255', totalCost: money('221.91') },
    { lineNo: 3, productId: 'p-rice', quantity: '12.5000', unitCost: '2.0000', totalCost: money('25.00') },
  ],
})
/** What the server sends to a person who may not see costs. */
const withoutCosts = (): StockDocument => ({
  ...posted(),
  lines: posted().lines.map(({ lineNo, productId, quantity }) => ({ lineNo, productId, quantity })),
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const printed = vi.fn()
let current: StockDocument

beforeEach(() => {
  resetUnsavedChanges()
  printed.mockReset()
  current = posted()
  loadRecords.mockImplementation(async (_tenant: string, entity: string) => records[entity] ?? {})
  vi.stubGlobal('print', printed)
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input)
      if (url.includes('/warehouses')) return json([{ id: 'w-1', code: '1', name: 'Arxa anbar', isActive: true }])
      if (url.endsWith('/api/identity/company')) return json({ name: 'Demo MMC' })
      if (url.includes('/documents/d-1')) return json(current)
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
})

const view = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <StockDocumentView kind="receipt" id="d-1" onClose={() => {}} />
    </IntlProvider>,
  )
const sheet = () => document.querySelector<HTMLElement>('.receipt-print')!
const plain = (value: string | null | undefined) => value?.replace(/\s/g, ' ')
const headings = () => [...sheet().querySelectorAll('th')].map((cell) => plain(cell.textContent))
const cells = (line: number) => [...sheet().querySelectorAll('tbody tr')[line].children].map((cell) => plain(cell.textContent))
const sums = () => [...sheet().querySelector('.print-sums')!.children].map((part) => plain(part.textContent))
const press = async () => fireEvent.click(await screen.findByRole('button', { name: az['reports.print'] }))
const print = async () => {
  view()
  await press()
  await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
}

describe('the printed goods receipt (ERPCO-772)', () => {
  it('shows price and amount to a person who may see costs, and the total', async () => {
    await print()

    expect(sheet().querySelector('h1')!.textContent).toBe('Mədaxil')
    expect(sheet().querySelector('.print-number')!.textContent).toBe('№ MD/2026/0001 · 27.12.2026')
    expect(sheet().querySelector('.print-company')!.textContent).toBe('Demo MMC')
    expect([...sheet().querySelectorAll('dl > div')].map((fact) => [...fact.children].map((part) => part.textContent))).toEqual([
      ['Təchizatçı', 'Xəzər Topdan'],
      ['Anbar', 'Arxa anbar'],
    ])
    expect(headings()).toEqual(['№', 'Məhsul', 'Miqdar', 'Vahid', 'Qiymət (AZN)', 'Məbləğ (AZN)'])
    expect(cells(0)).toEqual(['1', 'Qarğıdalı yağı', '200', 'ədəd', '4,50', '900,00'])
    // A unit cost is never rounded on the way to paper.
    expect(cells(1)).toEqual(['2', 'Tava', '71', 'ədəd', '3,1255', '221,91'])
    expect(sums()).toEqual(['3 sətir · 271 ədəd · 12,5 kq', 'Cəmi: 1 146,91 ₼'])
  })

  it('has no price, amount or total for a person the server sends no costs', async () => {
    current = withoutCosts()
    await print()

    expect(headings()).toEqual(['№', 'Məhsul', 'Miqdar', 'Vahid'])
    expect(cells(1)).toEqual(['2', 'Tava', '71', 'ədəd'])
    expect(sums()).toEqual(['3 sətir · 271 ədəd · 12,5 kq'])
    expect(sheet().textContent).not.toMatch(/AZN|₼|Cəmi/)
  })

  it('is signed by who brought the goods and who took them in, in one block with the last two lines', async () => {
    await print()

    const end = sheet().querySelector('.print-end')!
    expect(cells(1)[0]).toBe('2')
    expect(end.firstElementChild!.firstElementChild!.textContent).toBe('2')
    expect([...end.querySelectorAll('.print-signatures p')].map((line) => line.textContent)).toEqual([
      'Təhvil verdi (təchizatçı):',
      'Qəbul etdi (anbar):',
    ])
    expect(end.querySelector('.print-stamp')!.textContent).toContain('Çap edildi')
  })

  it('keeps the comment off the paper: the supplier signs it', async () => {
    await print()
    expect(sheet().textContent).not.toContain('daxili qeyd')
  })

  it('says that it is cancelled, and then has nothing to sign', async () => {
    current = { ...posted(), cancelledAt: '2026-12-27T09:00:00Z', cancelReason: 'Səhv' } as StockDocument
    await print()

    expect(sheet().querySelector('.print-state')!.textContent).toBe(az['journal.status.cancelled'])
    expect(sheet().querySelector('.print-signatures')).toBeNull()
  })

  it('leaves the supplier out when there is none', async () => {
    current = { ...posted(), supplierName: undefined }
    await print()
    expect([...sheet().querySelectorAll('dt')].map((label) => label.textContent)).toEqual(['Anbar'])
  })

  it('is what Ctrl+P gives too', async () => {
    view()
    await screen.findByText('Tava')
    await waitFor(() => expect(fireEvent.keyDown(window, { ctrlKey: true, key: 'p', code: 'KeyP', repeat: true })).toBe(true))

    fireEvent(window, new Event('beforeprint'))
    expect(cells(0)[1]).toBe('Qarğıdalı yağı')
    fireEvent(window, new Event('afterprint'))
    expect(sheet()).toBeNull()
  })

  it('waits for the names, and prints nothing when they cannot be read', async () => {
    let answer!: () => void
    let fail!: () => void
    loadRecords.mockImplementation(
      () =>
        new Promise((resolve, reject) => {
          answer = () => resolve(records.product)
          fail = () => reject(new Error('offline'))
        }),
    )
    view()
    await press()
    expect(await screen.findByText(az['print.waiting'])).toBeTruthy()
    await act(async () => fail())
    expect(await screen.findByText(az['print.namesFailed'])).toBeTruthy()
    expect(printed).not.toHaveBeenCalled()
    expect(sheet()).toBeNull()

    await press()
    await screen.findByText(az['print.waiting'])
    await act(async () => answer())
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(cells(0)[1]).toBe('Qarğıdalı yağı')
  })
})
