import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesOrders } from './SalesOrders'
import { json, preview, stored, stubApi, wrap } from './testing'

// The orders list offers Create only with the right (GH #980).
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', permissions: ['sales.write', 'sales.post'] } }) }))

vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/* A refusal that points at a line or at the date marks what it points at (GH #841). */

const ORDERS = '/api/sales/orders'
const PREVIEW = { 'POST /api/sales/invoices/preview': () => json(200, preview) }
const refusal = (status: number, pointer: string, code = 'sales.lines_invalid') => () =>
  json(status, { title: 'Refused', code, errors: { [pointer]: ['Refused'] } })

const field = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const type = (name: string, value: string) => fireEvent.change(field(name), { target: { value } })
const invalid = (element: HTMLElement) => element.getAttribute('aria-invalid') === 'true'
const rowOf = (element: HTMLElement) => element.closest('tr')!
const alerts = () => screen.queryAllByRole('alert').map((alert) => alert.textContent)

/** A new order with a blank first row and two filled rows below it. */
async function newOrder(answer: () => Response) {
  const server = stubApi({ [`GET ${ORDERS}`]: () => json(200, []), [`POST ${ORDERS}`]: answer, ...PREVIEW })
  wrap(<SalesOrders />)
  fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Müştəri' }))
  fireEvent.click(screen.getByRole('button', { name: 'Sətir əlavə et' }))
  fireEvent.click(screen.getByRole('button', { name: 'Sətir əlavə et' }))
  for (const row of [2, 3]) {
    fireEvent.click(screen.getByRole('button', { name: `Məhsul ${row}` }))
    type(`Qiymət ${row}`, '10')
  }
  // The order's date is the company's today, which arrives after the form; saved before it, the form only asks for the date.
  await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>('Tarix').value).not.toBe(''))
  return server
}

const save = () => fireEvent.click(screen.getByRole('button', { name: /^Yadda saxla/ }))

describe('a refused order line', () => {
  it('marks the row the server means, counting past a blank row that was not sent', async () => {
    const server = await newOrder(refusal(409, '/lines/1/unitPrice'))
    save()
    await screen.findByRole('alert')

    expect((server.sent('POST', ORDERS)[0].body as { lines: unknown[] }).lines).toHaveLength(2)
    expect(invalid(field('Qiymət 3'))).toBe(true)
    expect(rowOf(field('Qiymət 3')).hasAttribute('data-refused')).toBe(true)
    expect(invalid(field('Qiymət 2'))).toBe(false)
    expect(rowOf(field('Qiymət 2')).hasAttribute('data-refused')).toBe(false)
    expect(invalid(field('Miqdar 3'))).toBe(false)
    expect(alerts()[0]).toContain('Sənəd saxlanmadı (sətir 3): ')
  })

  it.each([
    ['quantity', 'Miqdar 2'],
    ['discountPercent', 'Endirim (%) 2'],
  ])('marks the %s field it points at, on a refusal of today too', async (name, label) => {
    await newOrder(refusal(422, `/lines/0/${name}`))
    save()
    await screen.findByRole('alert')

    expect(invalid(field(label))).toBe(true)
    expect(alerts()[0]).toContain('(sətir 2)')
  })

  it('marks the product it points at', async () => {
    await newOrder(refusal(400, '/lines/1/productId', 'sales.product_invalid'))
    save()
    await screen.findByRole('alert')

    expect(invalid(screen.getByRole('button', { name: 'Məhsul 3' }))).toBe(true)
  })

  it('marks the date for a header pointer, with no line number', async () => {
    await newOrder(refusal(409, '/orderDate', 'sales.price_date_not_allowed'))
    save()
    await screen.findByRole('alert')

    expect(invalid(screen.getByLabelText('Tarix'))).toBe(true)
    expect(alerts()[0]).toMatch(/^Sənəd saxlanmadı: /)
  })

  it('drops the mark when the form is edited', async () => {
    await newOrder(refusal(409, '/lines/1/unitPrice'))
    save()
    await screen.findByRole('alert')
    type('Qiymət 3', '11')

    expect(invalid(field('Qiymət 3'))).toBe(false)
  })
})

describe('a refused invoice line', () => {
  it('marks the row and names it in the error box of a save', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refusal(409, '/lines/0/unitPrice'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    save()
    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })

    expect(box.textContent).toContain('Sənəd saxlanmadı (sətir 1): ')
    fireEvent.click(within(box).getByRole('button'))
    expect(invalid(field('Qiymət 1'))).toBe(true)
  })

  it('marks the issue date for its pointer', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refusal(409, '/issueDate', 'sales.price_date_not_allowed'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    save()
    await screen.findByRole('alertdialog', { name: 'Xəta' })

    expect(invalid(screen.getByLabelText('Tarix'))).toBe(true)
  })

  it('marks the row when posting is refused, after the draft was saved', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ version: 4 })),
      'POST /api/sales/invoices/i-1/post': refusal(400, '/lines/0/productId', 'sales.product_invalid'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })

    expect(box.textContent).toContain('Sənəd təsdiqlənmədi (sətir 1): ')
    fireEvent.click(within(box).getByRole('button'))
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 1' }))).toBe(true)
  })
})
