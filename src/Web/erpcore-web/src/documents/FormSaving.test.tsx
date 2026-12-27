import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesOrders } from './SalesOrders'
import { json, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* The answer to a save replaces what is on screen, so nothing may be edited while one is on its way. */

// A member who may write and post sales documents: without sales.write the form opens locked (GH #1178).
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write', 'sales.post'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** A request that stays open until `answer` is called, so the screen can be looked at while it waits. */
function held() {
  let answer!: (response: Response) => void
  const response = new Promise<Response>((resolve) => (answer = resolve))
  return { response: () => response, answer }
}

const button = (name: string) => screen.getByRole('button', { name })
const textbox = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const date = (label: string) => screen.getByLabelText<HTMLInputElement>(label)
const tab = (name: RegExp) => screen.getByRole<HTMLButtonElement>('tab', { name })

// A field is disabled by itself or by the fieldset around it; only the selector knows both.
const locked = (element: HTMLElement) => element.matches(':disabled')

/** Everything on the lines tab that changes a document. */
const lineControls = () => [
  button('Məhsul 1'),
  textbox('Miqdar 1'),
  textbox('Qiymət 1'),
  textbox('Endirim (%) 1'),
  button('Sətri sil: Süd 1 L'),
  button('Sətir əlavə et'),
]

const INVOICE = '/api/sales/invoices/i-1'
const invoiceControls = () => [
  button('Müştəri'),
  button('Anbar: siyahıdan seç'),
  screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' }),
  date('Tarix'),
  date('Satış tarixi'),
  ...lineControls(),
]

async function openInvoice(answers: Parameters<typeof stubApi>[0]) {
  const server = stubApi({
    [`GET ${INVOICE}`]: () => json(200, stored()),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('button', { name: 'Yadda saxla' })
  return server
}

describe('an invoice while it is saving', () => {
  it('cannot be edited until the answer arrives, on any of its tabs', async () => {
    const put = held()
    await openInvoice({ [`PUT ${INVOICE}`]: put.response })
    expect(invoiceControls().filter(locked)).toEqual([])

    fireEvent.click(button('Yadda saxla'))

    await waitFor(() => expect(locked(textbox('Miqdar 1'))).toBe(true))
    expect(invoiceControls().filter((control) => !locked(control))).toEqual([])
    // The tabs only change what is shown, so they stay usable.
    fireEvent.click(tab(/Əlavə/))
    expect(locked(date('Ödəniş tarixi'))).toBe(true)
    expect(locked(textbox('ƏDV azadolma əsası'))).toBe(true)

    put.answer(json(200, stored({ version: 4 })))

    await screen.findByText('Yadda saxlandı.')
    expect(locked(textbox('ƏDV azadolma əsası'))).toBe(false)
  })

  it('cannot be edited while it is being posted', async () => {
    const post = held()
    await openInvoice({ [`POST ${INVOICE}/post`]: post.response })

    fireEvent.click(button('Təsdiqlə'))
    fireEvent.click(await screen.findByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(locked(textbox('Miqdar 1'))).toBe(true))
    expect(invoiceControls().filter((control) => !locked(control))).toEqual([])

    post.answer(json(409, { title: 'Not enough stock.' }))

    // The refusal is a modal that hides the page from the accessibility tree until it is closed.
    await screen.findByRole('alertdialog')
    fireEvent.click(button('Tamam'))
    expect(invoiceControls().filter(locked)).toEqual([])
  })
})

const ORDERS = '/api/sales/orders'
const order = {
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  status: 'draft',
  invoiceId: null,
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
}
const orderControls = () => [button('Müştəri'), date('Tarix'), ...lineControls()]

describe('a customer order while it is saving', () => {
  it('cannot be edited until the answer arrives, and can again after a refusal', async () => {
    const put = held()
    stubApi({
      [`GET ${ORDERS}`]: () => json(200, [order]),
      [`GET ${ORDERS}/o-1`]: () => json(200, order),
      'POST /api/sales/invoices/preview': () => json(200, preview),
      [`PUT ${ORDERS}/o-1`]: put.response,
    })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.doubleClick((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    await screen.findByRole('heading', { name: /^Sifariş/ })
    expect(orderControls().filter(locked)).toEqual([])

    fireEvent.click(button('Yadda saxla'))

    await waitFor(() => expect(locked(textbox('Miqdar 1'))).toBe(true))
    expect(orderControls().filter((control) => !locked(control))).toEqual([])

    put.answer(json(409, { title: 'Changed by someone else.' }))

    await screen.findByRole('alert')
    expect(orderControls().filter(locked)).toEqual([])
  })
})
