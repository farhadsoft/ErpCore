import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, posted, stored, stubApi, wrap } from './testing'

/* A sale's lines on a phone (ERPCO-964): a finished line is one row, each has its own ✕, and one button adds goods. */

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./pdfEngine', () => ({ drawPdf: async () => undefined }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L', 'p-2': 'Yağ' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null }, 'p-2': { name: 'Yağ', code: null, unit: null } }),
}))

function screenIs(phone: boolean) {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: query === 'screen and (max-width: 600px)' && phone,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }))
}

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const butter = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Yağ', quantity: '1' }
const two = () => json(200, stored({ lines: [line, butter] }))

async function open(answers: Parameters<typeof stubApi>[0] = {}, phone = true) {
  screenIs(phone)
  const api = stubApi({ 'GET /api/sales/invoices/i-1': two, ...answers })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
  return api
}

const rows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('.document-lines tbody tr'))
const quantities = () => screen.queryAllByRole<HTMLInputElement>('textbox', { name: /^Miqdar \d/ })
const folded = (name: RegExp) => screen.getByRole('button', { name, expanded: false })
const removeOf = (name: string) => screen.getByRole('button', { name: `Sətri sil: ${name}` })
const add = () => screen.getByRole('button', { name: '+ Mal əlavə et' })

describe('a sale’s lines on a phone (ERPCO-964)', () => {
  it('folds each finished line into one row with its own ✕, and one button under them adds goods', async () => {
    await open()

    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([true, true])
    expect(quantities()).toEqual([])
    const first = folded(/^Süd 1 L/)
    expect(first.textContent).toContain('× 11,80')
    expect(first.textContent).toContain('23,60')
    expect(removeOf('Süd 1 L')).toBeTruthy()
    expect(removeOf('Yağ')).toBeTruthy()
    expect(add()).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Sətir əlavə et' })).toBeNull()
  })

  it('opens the line that is tapped and folds the one that was open', async () => {
    await open()

    fireEvent.click(folded(/^Süd 1 L/))
    expect(quantities().map((box) => box.getAttribute('aria-label'))).toEqual(['Miqdar 1'])
    fireEvent.click(folded(/^Yağ/))
    expect(quantities().map((box) => box.getAttribute('aria-label'))).toEqual(['Miqdar 2'])
    expect(folded(/^Süd 1 L/)).toBeTruthy()
  })

  it('offers to put back what ✕ took away, in its old place', async () => {
    await open()

    fireEvent.click(removeOf('Süd 1 L'))
    expect(rows()).toHaveLength(1)
    const bar = screen.getByText('Silindi: Süd 1 L').closest<HTMLElement>('[role="status"]')!
    fireEvent.click(within(bar).getByRole('button', { name: 'Geri qaytar' }))

    expect(rows().map((row) => row.querySelector('.line-name')!.textContent)).toEqual(['Süd 1 L', 'Yağ'])
    expect(screen.queryByText('Silindi: Süd 1 L')).toBeNull()
  })

  it('drops the offer at the next action', async () => {
    await open()

    fireEvent.click(removeOf('Süd 1 L'))
    fireEvent.click(folded(/^Yağ/))
    fireEvent.change(quantities()[0], { target: { value: '3' } })

    expect(screen.queryByRole('button', { name: 'Geri qaytar' })).toBeNull()
  })

  it('adds the chosen goods as an open line, with the cursor in its quantity', async () => {
    await open()

    fireEvent.click(add())

    expect(rows()).toHaveLength(3)
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Miqdar 3' })))
    expect(quantities()).toHaveLength(1)
  })

  it('keeps a line with a fault open when another one is tapped', async () => {
    await open({
      'POST /api/sales/invoices/i-1/post': () => json(400, { title: 'Refused', errors: { '/lines/1/unitPrice': ['Refused'] } }),
    })

    fireEvent.click(screen.getByRole('button', { name: /^Təsdiqlə/ }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Qiymət 2' }).getAttribute('aria-invalid')).toBe('true'))
    fireEvent.click(folded(/^Süd 1 L/))

    expect(screen.getByRole('textbox', { name: 'Qiymət 2' }).getAttribute('aria-invalid')).toBe('true')
    expect(quantities()).toHaveLength(2)
  })

  it('leaves a posted sale and a computer’s table as they were', async () => {
    await open({ 'GET /api/sales/invoices/i-1': () => json(200, posted()) })
    expect(rows().some((row) => row.hasAttribute('data-folded'))).toBe(false)
    expect(quantities()).toHaveLength(1)
    cleanup()

    await open({}, false)
    expect(rows().some((row) => row.hasAttribute('data-folded'))).toBe(false)
    expect(quantities()).toHaveLength(2)
    expect(screen.queryByRole('button', { name: '+ Mal əlavə et' })).toBeNull()
  })
})
