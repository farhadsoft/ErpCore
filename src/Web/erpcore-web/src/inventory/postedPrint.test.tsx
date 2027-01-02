import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { LookupInputProps } from '../documents/LookupField'
import { resetUnsavedChanges } from '../unsaved'
import type { PostingKind, StockDocument } from './api'
import { CountForm } from './CountForm'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-772: Print on the form right after its post. ERPCO-783: the refused warehouse box of a count is marked. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['inventory.read', 'inventory.write'] } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))

type PickerProps = { ariaLabel: string; value: string; onChange: (id: string, label: string) => void; inputProps?: LookupInputProps }
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({ ariaLabel, onChange }: PickerProps) => (
    <button type="button" aria-label={ariaLabel} onClick={() => onChange('p-1', 'Süd 1 L')} />
  ),
}))
vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange, inputProps }: PickerProps) => (
    <select aria-label={ariaLabel} aria-invalid={inputProps?.['aria-invalid']} value={value} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Arxa anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** The document as the server keeps it: not the figures that were typed. */
const stored = (kind: PostingKind): StockDocument => ({
  id: 'd-1',
  kind,
  status: 'posted',
  number: 'MD/2026/0007',
  documentDate: '2026-12-28',
  warehouseId: 'w-1',
  targetWarehouseId: kind === 'transfer' ? 'w-2' : null,
  comment: null,
  lines: [{ lineNo: 1, productId: 'p-1', quantity: '9.0000' }],
})

const printed = vi.fn()
let readDocument: () => Response | Promise<Response>
let refuseCount: () => Response
let reads: number

beforeEach(() => {
  resetUnsavedChanges()
  printed.mockReset()
  reads = 0
  refuseCount = () =>
    json(404, { title: 'Not found', code: 'inventory.warehouse_not_found', errors: { '/warehouseId': ['The warehouse was not found.'] } })
  loadRecords.mockResolvedValue({ 'p-1': { name: 'Süd 1 L', code: null, unit: 'C62' } })
  vi.stubGlobal('print', printed)
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST' && /\/(receipts|issues|transfers)$/.test(pathname))
        return json(201, { documentId: 'd-1', number: 'MD/2026/0007', documentDate: '2026-12-28', movements: [] })
      if (init?.method === 'POST' && pathname === '/api/inventory/counts') return refuseCount()
      if (pathname === '/api/inventory/counts/c-1/post') return refuseCount()
      if (pathname === '/api/inventory/counts/c-1' || pathname === '/api/inventory/counts/c-1/lines')
        return json(200, {
          id: 'c-1',
          warehouseId: 'w-1',
          status: 'draft',
          version: 1,
          lines: [{ id: 'l-1', productId: 'p-1', countedQuantity: '7.0000', expectedQuantity: null, difference: null }],
        })
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (pathname === '/api/metadata/records/product') return json(200, { items: [], nextCursor: null })
      if (pathname === '/api/inventory/stock') return json(200, [])
      if (pathname === '/api/inventory/stock/goods') return json(200, [])
      if (pathname === '/api/inventory/counts/unposted-documents') return json(200, { total: 0, documents: [] })
      if (pathname === '/api/inventory/documents/d-1') {
        reads += 1
        return readDocument()
      }
      if (pathname === '/api/inventory/warehouses')
        return json(200, [
          { id: 'w-1', code: '1', name: 'Arxa anbar', isActive: true },
          { id: 'w-2', code: '2', name: 'Mağaza', isActive: true },
        ])
      if (pathname === '/api/identity/company') return json(200, { name: 'Demo MMC', baseCurrency: 'AZN' })
      if (pathname === '/api/identity/company/calendar') return json(200, { today: '2026-12-28' })
      return json(200, [])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = (node: React.ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const toolbar = () => within(screen.getByRole('toolbar'))
const printButton = () => toolbar().queryByRole('button', { name: az['reports.print'] })
const sheet = (kind: PostingKind) => document.querySelector<HTMLElement>(`.${kind}-print`)
const ctrlP = () => {
  const event = new KeyboardEvent('keydown', { key: 'p', ctrlKey: true, bubbles: true, cancelable: true })
  act(() => void window.dispatchEvent(event))
  return event
}

async function post(kind: PostingKind, action: 'journal.action.post' | 'form.action.postClose' = 'journal.action.post', onClose = () => {}) {
  show(<StockPostingForm kind={kind} onClose={onClose} />)
  type(kind === 'transfer' ? az['posting.from'] : az['form.field.warehouse'], 'w-1')
  if (kind === 'transfer') type(az['posting.to'], 'w-2')
  fireEvent.click(screen.getByLabelText('Məhsul (sətir 1)'))
  type(`${az['posting.quantity']} (sətir 1)`, '2,5')
  if (kind === 'receipt') type(`${az['posting.unitCost']} (sətir 1)`, '1,2')
  expect(printButton()).toBeNull()
  fireEvent.click(toolbar().getByRole('button', { name: az[action] }))
  fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
}

describe.each(['receipt', 'transfer'] as const)('Print right after a %s is posted (ERPCO-772)', (kind) => {
  beforeEach(() => {
    readDocument = () => json(200, stored(kind))
  })

  it('prints the sheet of the stored document, with its number and names', async () => {
    await post(kind)
    fireEvent.click(await toolbar().findByRole('button', { name: az['reports.print'] }))
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))

    const paper = sheet(kind)!
    expect(paper.textContent).toContain('MD/2026/0007')
    expect(paper.textContent).toContain('Arxa anbar')
    if (kind === 'transfer') expect(paper.textContent).toContain('Mağaza')
    const line = [...paper.querySelector('tbody tr')!.children].map((cell) => cell.textContent)
    expect(line).toEqual(expect.arrayContaining(['Süd 1 L', '9']))
    // What was typed is not what is printed.
    expect(line).not.toContain('2,5')
  })

  it('gives Ctrl+P the sheet too, once the slow document is there', async () => {
    let release = () => {}
    const gate = new Promise<void>((resolve) => (release = resolve))
    readDocument = async () => {
      await gate
      return json(200, stored(kind))
    }
    await post(kind)
    await waitFor(() => expect(printButton()).not.toBeNull())

    expect(ctrlP().defaultPrevented).toBe(true)
    expect(await screen.findByText(az['print.waiting'])).toBeTruthy()
    expect(printed).not.toHaveBeenCalled()

    await act(async () => release())
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(sheet(kind)).not.toBeNull()
  })

  it('prints nothing when the document cannot be read, says so, and reads again on the next press', async () => {
    readDocument = () => json(500, {})
    await post(kind)
    fireEvent.click(await toolbar().findByRole('button', { name: az['reports.print'] }))
    const said = await screen.findByText(az['print.namesFailed'])
    expect(said.closest('[role="toolbar"]')).toBeNull()
    expect(printed).not.toHaveBeenCalled()

    readDocument = () => json(200, stored(kind))
    fireEvent.click(printButton()!)
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(screen.queryByText(az['print.namesFailed'])).toBeNull()
  })

  it('reads nothing for paper when the window closes with the post', async () => {
    const onClose = vi.fn()
    await post(kind, 'form.action.postClose', onClose)
    await waitFor(() => expect(onClose).toHaveBeenCalled())

    expect(printButton()).toBeNull()
    expect(reads).toBe(0)
  })
})

it('has no Print after a goods issue: it has no sheet', async () => {
  readDocument = () => json(200, stored('issue'))
  await post('issue')
  await screen.findByText(az['posting.done'].replace('{journal}', az['nav.item.goodsIssue']))

  expect(printButton()).toBeNull()
  expect(reads).toBe(0)
})

describe('a count whose warehouse is refused (ERPCO-783)', () => {
  const box = () => screen.getByLabelText(az['form.field.warehouse'])
  const refusal = () => screen.queryByText(new RegExp(az['refusal.inventory.warehouse_not_found'].split('.')[0]))
  const fill = () => {
    show(<CountForm id={null} onClose={() => {}} />)
    type(az['form.field.warehouse'], 'w-1')
    fireEvent.click(screen.getByLabelText('Məhsul (sətir 1)'))
    type(`${az['count.counted']} (sətir 1)`, '7')
    expect(box().getAttribute('aria-invalid')).toBeNull()
  }
  const save = () => fireEvent.click(toolbar().getByRole('button', { name: new RegExp(`^${az['form.action.save']}`) }))

  it('marks the box when the count is saved, until another warehouse is chosen', async () => {
    fill()
    save()
    await waitFor(() => expect(box().getAttribute('aria-invalid')).toBe('true'))
    expect(refusal()).not.toBeNull()

    // The quantity is not what was refused.
    type(`${az['count.counted']} (sətir 1)`, '8')
    expect(box().getAttribute('aria-invalid')).toBe('true')

    type(az['form.field.warehouse'], 'w-2')
    expect(box().getAttribute('aria-invalid')).toBeNull()
    expect(refusal()).toBeNull()
  })

  it('marks it when the count is posted', async () => {
    fill()
    fireEvent.click(toolbar().getByRole('button', { name: new RegExp(`^${az['journal.action.post']}$`) }))
    const yes = () => within(screen.getByRole('alertdialog')).getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
    await waitFor(() => expect(yes().disabled).toBe(false))
    fireEvent.click(yes())

    await waitFor(() => expect(box().getAttribute('aria-invalid')).toBe('true'))
  })

  it('marks it when a stored count is posted, and says to switch the warehouse on: it cannot be changed there', async () => {
    show(<CountForm id="c-1" onClose={() => {}} />)
    await screen.findByLabelText(`${az['count.counted']} (sətir 1)`)
    fireEvent.click(toolbar().getByRole('button', { name: new RegExp(`^${az['journal.action.post']}$`) }))
    const yes = () => within(screen.getByRole('alertdialog')).getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
    await waitFor(() => expect(yes().disabled).toBe(false))
    fireEvent.click(yes())

    await waitFor(() => expect(box().getAttribute('aria-invalid')).toBe('true'))
    expect(screen.getByRole('alert').textContent).toContain(az['count.warehouseOff'].replace('{warehouse}', 'Arxa anbar'))
    expect(refusal()).toBeNull()
  })

  it('leaves the box alone when something else is refused', async () => {
    refuseCount = () => json(400, { title: 'Refused', code: 'inventory.failed' })
    fill()
    save()
    await screen.findByRole('alert')

    expect(box().getAttribute('aria-invalid')).toBeNull()
  })
})
