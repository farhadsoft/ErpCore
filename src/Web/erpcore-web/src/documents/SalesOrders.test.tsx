import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { SalesOrders } from './SalesOrders'
import { watchScrolling } from '../testingScroll'
import { json, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

// The orders list offers Create only with the right (GH #980).
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', permissions: ['sales.write'] } }) }))

vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: 'K-001' } }),
}))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const ORDERS = '/api/sales/orders'
const order = (patch: object = {}) => ({
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  status: 'draft',
  invoiceId: null,
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
  ...patch,
})

const button = (name: string | RegExp) => screen.getByRole('button', { name })
const type = (name: string, value: string) => fireEvent.change(screen.getByRole('textbox', { name }), { target: { value } })
const off = (element: HTMLElement) => element.getAttribute('aria-disabled') === 'true'
const api = (answers: Record<string, () => Response | Promise<Response>> = {}) =>
  stubApi({
    [`GET ${ORDERS}`]: () => json(200, [order()]),
    [`GET ${ORDERS}/o-1`]: () => json(200, order()),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })

/** Opens the stored order from its row in the journal. */
async function openOrder() {
  wrap(<InWindows><SalesOrders /></InWindows>)
  const row = (await screen.findByText('Demo Müştəri MMC')).closest('tr')!
  fireEvent.doubleClick(row)
  await screen.findByRole('heading', { name: /^Sifariş/ })
}

async function createFrom() {
  fireEvent.click(button('Əsasında yarat ▾'))
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
  const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
  fireEvent.change(within(dialog).getByRole('combobox', { name: 'Anbar' }), { target: { value: 'Əsas' } })
  fireEvent.click(await within(dialog).findByRole('option', { name: 'Əsas anbar' }))
  // The invoice's date is the company's today, which arrives after the window; created before it, nothing is sent.
  await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
  return dialog
}

describe('the order form', () => {
  it('shows the order\'s number in the title, and on a new order once it is saved (ERPCO-584)', async () => {
    const saved = order({ number: 'SF/2026/0007' })
    api({ [`POST ${ORDERS}`]: () => json(201, saved), [`GET ${ORDERS}/o-1`]: () => json(200, saved) })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    expect(screen.getByRole('heading', { name: 'Yeni sifariş' })).toBeTruthy()

    fireEvent.click(button('Müştəri'))
    fireEvent.click(button('Məhsul 1'))
    type('Qiymət 1', '10')
    await waitFor(() => expect(document.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    fireEvent.click(button('Yadda saxla'))

    expect(await screen.findByRole('heading', { name: 'Sifariş SF/2026/0007, 05.12.2026' })).toBeTruthy()
  })

  it('names the order by its number in the deletion question (ERPCO-584)', async () => {
    api({ [`GET ${ORDERS}/o-1`]: () => json(200, order({ number: 'SF/2026/0007' })) })
    await openOrder()
    fireEvent.click(button('Silinməyə işarələ'))
    expect(screen.getByRole('alertdialog').textContent).toContain('Sifariş SF/2026/0007')
  })

  it('creates an order from + Yarat, with decimal strings and an Idempotency-Key', async () => {
    const server = api({ [`POST ${ORDERS}`]: () => json(201, order()) })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
    fireEvent.click(button('Yadda saxla'))
    expect(screen.getByRole('alert').textContent).toContain('Müştəri')
    expect(server.sent('POST', ORDERS)).toHaveLength(0)

    // What is filled leaves the sentence at once (GH #881).
    fireEvent.click(button('Müştəri'))
    expect(screen.getByRole('alert').textContent).not.toContain('Müştəri')
    fireEvent.click(button('Məhsul 1'))
    type('Qiymət 1', '10,5')
    // The date is the server's answer.
    await waitFor(() => expect(document.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    expect(screen.queryByRole('alert')).toBeNull()
    fireEvent.click(button('Yadda saxla'))
    await screen.findByText('Yadda saxlandı.')
    const [sent] = server.sent('POST', ORDERS)
    expect(sent.body).toMatchObject({
      customerId: 'c-1',
      lines: [{ productId: 'p-1', quantity: '1', unitPrice: '10.5', discountPercent: '0' }],
    })
    expect((sent.body as { orderDate: string }).orderDate).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(sent.key).toBeTruthy()
  })

  it('shows the product name and unit the server gives with the order', async () => {
    const line = { ...order().lines[0], productName: 'Süd, serverdən', unitCode: 'LTR' }
    api({ [`GET ${ORDERS}/o-1`]: () => json(200, order({ lines: [line] })) })
    await openOrder()
    expect(button('Məhsul 1').textContent).toBe('Süd, serverdən')
    expect([...document.querySelectorAll('td')].map((cell) => cell.textContent)).toContain('Litr')
  })

  it('prints numbers without their idle zeros, a price keeping the money decimals (GH #813, ERPCO-739)', async () => {
    const line = { ...order().lines[0], quantity: '10.0000', unitPrice: '10.0000', discountPercent: '0.0000' }
    api({ [`GET ${ORDERS}/o-1`]: () => json(200, order({ lines: [line] })) })
    await openOrder()
    const value = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name }).value
    expect(value('Miqdar 1')).toBe('10')
    expect(value('Endirim (%) 1')).toBe('0')
    expect(value('Qiymət 1')).toBe('10,00')
  })

  it('opens a stored order with the server\'s prices and totals, and saves a change with its version', async () => {
    const server = api({ [`PUT ${ORDERS}/o-1`]: () => json(200, order({ version: 3 })) })
    await openOrder()
    expect(button('Məhsul 1').textContent).toBe('Süd 1 L')
    await waitFor(() => expect(document.querySelector('.document-totals')!.textContent).toContain('133,33'))
    type('Miqdar 1', '3')
    fireEvent.click(button('Yadda saxla'))
    await screen.findByText('Yadda saxlandı.')
    expect(server.sent('PUT', `${ORDERS}/o-1`)[0].body).toMatchObject({ version: 2 })
  })

  it('asks before leaving unsaved changes', async () => {
    api()
    await openOrder()
    expect(hasUnsavedChanges()).toBe(false)
    type('Miqdar 1', '3')
    expect(hasUnsavedChanges()).toBe(true)
    expect(off(button('Əsasında yarat ▾'))).toBe(true)
    fireEvent.click(button('Bağla'))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Qal' }))
    expect(screen.getByRole('heading', { name: /^Sifariş/ })).toBeTruthy()
  })

  it('creates the invoice from the order and opens it', async () => {
    const server = api({
      [`POST ${ORDERS}/o-1/invoice`]: () => json(201, stored()),
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
    })
    await openOrder()
    const dialog = await createFrom()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yarat' }))
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    const [sent] = server.sent('POST', `${ORDERS}/o-1/invoice`)
    expect(sent.body).toMatchObject({ warehouseId: 'w-1', version: order().version })
    expect((sent.body as { issueDate: string }).issueDate).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(sent.key).toBeTruthy()
  })

  it('says nothing is left when the answer to the creation was lost, and opens the invoice only when asked', async () => {
    let invoiced = false
    const invoices = [
      { id: 'i-1', number: null, status: 'draft', issueDate: '2026-12-05', warehouseId: 'w-1', markedForDeletion: false },
    ]
    api({
      [`GET ${ORDERS}/o-1`]: () => json(200, invoiced ? order({ status: 'invoiced', invoiceId: 'i-1', invoices }) : order()),
      [`POST ${ORDERS}/o-1/invoice`]: () => {
        invoiced = true
        return json(409, { title: 'Already invoiced.', code: 'sales.order_already_invoiced' })
      },
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
    })
    await openOrder()
    const dialog = await createFrom()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yarat' }))
    await within(dialog).findByText(az['order.sell.done'])
    expect(screen.queryByRole('heading', { name: 'Qaimə (qaralama)' })).toBeNull()

    fireEvent.click(within(dialog).getByRole('button', { name: `${az['sales.kind.invoice']} ${az['sales.status.draft']}` }))
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
  })

  it('brings the list of what is missing into view at Save, and stays put while typing (GH #946)', async () => {
    const view = watchScrolling()
    api()
    await openOrder()
    type('Miqdar 1', '')
    fireEvent.click(button(/^Yadda saxla/))

    // The box is at the top; the cursor and the view go to the first field it names (GH #822).
    await screen.findByRole('alert')
    const quantity = screen.getByRole('textbox', { name: 'Miqdar 1' })
    await waitFor(() => expect(document.activeElement).toBe(quantity))
    expect(view.scrolled).toHaveBeenLastCalledWith(quantity)
    view.scrolled.mockClear()
    type('Miqdar 1', '3')
    expect(view.scrolled).not.toHaveBeenCalled()
    view.restore()
  })

  it('brings a refused save into view (GH #946)', async () => {
    const view = watchScrolling()
    api({ [`PUT ${ORDERS}/o-1`]: () => json(409, { title: 'Changed by someone else.', code: 'concurrency.conflict' }) })
    await openOrder()
    fireEvent.click(button(/^Yadda saxla/))

    const alert = await screen.findByRole('alert')
    expect(view.scrolled).toHaveBeenLastCalledWith(alert)
    view.restore()
  })

  it('shows an invoiced order read-only, with its invoice one click away', async () => {
    api({
      [`GET ${ORDERS}/o-1`]: () => json(200, order({ status: 'invoiced', invoiceId: 'i-1' })),
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
    })
    await openOrder()
    expect(off(button('Yadda saxla'))).toBe(true)
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' }).disabled).toBe(true)
    // Said in words under the toolbar, not only on the greyed button (GH #820).
    expect(document.querySelector('.window-pane:not([hidden]) .off-reasons')!.textContent).toContain(`${az['order.invoiced'].replace(/\.$/, '')}: Yadda saxla`)
    fireEvent.click(button('Qaiməni aç'))
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
  })
})

/* The warehouse an order reserves its goods in. A save replaces the order, so the form sends it back. */
describe('the order’s warehouse', () => {
  const warehouse = () => screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' })
  const saved = async (server: ReturnType<typeof api>) => {
    type('Miqdar 1', '3')
    fireEvent.click(button('Yadda saxla'))
    await screen.findByText('Yadda saxlandı.')
    return server.sent('PUT', `${ORDERS}/o-1`)[0].body as Record<string, unknown>
  }
  const reserved = () => json(200, order({ warehouseId: 'w-1' }))
  const named = () => waitFor(() => expect(warehouse().value).toBe('Əsas anbar'))
  const choose = async () => {
    fireEvent.change(warehouse(), { target: { value: 'Əsas' } })
    fireEvent.click(await screen.findByRole('option', { name: 'Əsas anbar' }))
  }

  it('shows the stored warehouse and sends it back with a save that does not touch it', async () => {
    const server = api({ [`GET ${ORDERS}/o-1`]: reserved, [`PUT ${ORDERS}/o-1`]: reserved })
    await openOrder()
    await named()
    expect(hasUnsavedChanges()).toBe(false)
    expect(await saved(server)).toMatchObject({ warehouseId: 'w-1' })
  })

  it('names the stored warehouse in words to a user who may not read the list, and still sends it back', async () => {
    const server = api({
      [`GET ${ORDERS}/o-1`]: reserved,
      [`PUT ${ORDERS}/o-1`]: reserved,
      'GET /api/inventory/warehouses': () => json(403, { title: 'Forbidden' }),
    })
    await openOrder()
    await waitFor(() => expect(warehouse().value).toBe('Seçilmiş anbar'))
    expect(await saved(server)).toMatchObject({ warehouseId: 'w-1' })
  })

  it('takes the warehouse off the order when none is chosen', async () => {
    const server = api({ [`GET ${ORDERS}/o-1`]: reserved, [`PUT ${ORDERS}/o-1`]: () => json(200, order()) })
    await openOrder()
    await named()
    fireEvent.change(warehouse(), { target: { value: '' } })
    expect(hasUnsavedChanges()).toBe(true)
    expect(await saved(server)).not.toHaveProperty('warehouseId')
  })

  it('reserves a stored order in the chosen warehouse', async () => {
    const server = api({ [`PUT ${ORDERS}/o-1`]: reserved })
    await openOrder()
    await choose()
    expect(await saved(server)).toMatchObject({ warehouseId: 'w-1' })
  })

  it('offers the order’s warehouse first when the invoice is made from it', async () => {
    const server = api({
      [`GET ${ORDERS}/o-1`]: reserved,
      [`POST ${ORDERS}/o-1/invoice`]: () => json(201, stored()),
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
    })
    await openOrder()
    fireEvent.click(button('Əsasında yarat ▾'))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
    const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
    await waitFor(() =>
      expect(within(dialog).getByRole<HTMLInputElement>('combobox', { name: 'Anbar' }).value).toBe('Əsas anbar'),
    )
    // The invoice's date is the company's today, which arrives after the window; created before it, nothing is sent.
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yarat' }))
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    expect(server.sent('POST', `${ORDERS}/o-1/invoice`)[0].body).toMatchObject({ warehouseId: 'w-1' })
  })
})

describe('the order form amounts', () => {
  const pause = () => new Promise((resolve) => setTimeout(resolve, 600))
  const totals = () => document.querySelector('.document-totals')!.textContent!

  it('does not price an invoiced order again: its amounts are those of the invoice', async () => {
    const server = api({ [`GET ${ORDERS}/o-1`]: () => json(200, order({ status: 'invoiced', invoiceId: 'i-1' })) })
    await openOrder()
    await pause()
    expect(server.sent('POST', '/api/sales/invoices/preview')).toHaveLength(0)
    expect(totals()).not.toContain('133,33')
    expect(totals()).toContain('—')
  })

  it('shows no amounts and no error to a user who may not price the order', async () => {
    const server = api({ 'POST /api/sales/invoices/preview': () => json(403, { title: 'Forbidden' }) })
    await openOrder()
    await waitFor(() => expect(server.sent('POST', '/api/sales/invoices/preview')).toHaveLength(1))
    await pause()
    expect(screen.queryByText(/Məbləğlər hesablanmadı/)).toBeNull()
    expect(totals()).toContain('—')
  })
})

describe('the orders journal', () => {
  it('marks an order for deletion and takes the mark off again', async () => {
    let marked = false
    const server = api({
      [`GET ${ORDERS}`]: () => json(200, [order({ markedForDeletion: marked })]),
      [`POST ${ORDERS}/o-1/mark-for-deletion`]: () => {
        marked = true
        return json(200, order({ markedForDeletion: true }))
      },
      [`POST ${ORDERS}/o-1/unmark-for-deletion`]: () => {
        marked = false
        return json(200, order())
      },
    })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    fireEvent.click(button('Silinməyə işarələ'))
    expect(server.sent('POST', `${ORDERS}/o-1/mark-for-deletion`)).toHaveLength(0)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(document.querySelector('tbody [data-state="marked"]')?.textContent).toBe('Silinəcək'))
    fireEvent.click(await screen.findByRole('button', { name: 'İşarəni götür' }))
    await screen.findByText('Qaralama')
    expect(server.sent('POST', `${ORDERS}/o-1/unmark-for-deletion`)).toHaveLength(1)
  })
})

describe('a mark the server refuses in the orders journal', () => {
  it('names the draft invoice, not the sale that keeps an order from being changed', async () => {
    api({ [`POST ${ORDERS}/o-1/mark-for-deletion`]: () => json(409, { title: 'Refused.', code: 'sales.order_has_documents' }) })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    fireEvent.click(button('Silinməyə işarələ'))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(az['order.mark.draft']))
    expect(screen.getByRole('alert').textContent).not.toContain(az['refusal.sales.order_has_documents'])
  })

  it('names the order and the documents that keep it from being marked (decision 174)', async () => {
    api({
      [`GET ${ORDERS}/o-1`]: () =>
        json(
          200,
          order({
            number: 'ZAM/7',
            invoices: [
              { id: 'i-1', number: 'INV/9', status: 'posted', issueDate: '2026-12-20', warehouseId: 'w-1', markedForDeletion: false },
              { id: 'i-2', number: null, status: 'draft', issueDate: '2026-12-20', warehouseId: 'w-1', markedForDeletion: false },
            ],
            transfers: [{ documentId: 't-1', number: 'YR/4', documentDate: '2026-12-20' }],
          }),
        ),
      [`POST ${ORDERS}/o-1/mark-for-deletion`]: () => json(409, { title: 'Refused.', code: 'sales.order_has_documents' }),
    })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    fireEvent.click(button('Silinməyə işarələ'))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    // The posted invoice and the transfer do not hold a mark.
    await waitFor(() =>
      expect(screen.getByRole('alert').textContent).toContain(
        `${az['order.mark.draft']} Sifariş ZAM/7 üzrə sənədlər: ${az['form.title.draft']}.`,
      ),
    )
  })

  it('says the goods are on the way and names the transfers, not the posted invoice', async () => {
    api({
      [`GET ${ORDERS}/o-1`]: () =>
        json(
          200,
          order({
            number: 'ZAM/7',
            invoices: [
              { id: 'i-1', number: 'INV/9', status: 'posted', issueDate: '2026-12-20', warehouseId: 'w-1', markedForDeletion: false },
            ],
            transfers: [
              { documentId: 't-0', number: 'YR/3', documentDate: '2026-12-19', onTheWay: false },
              { documentId: 't-1', number: 'YR/4', documentDate: '2026-12-20', onTheWay: true },
            ],
            toSend: [{ productId: 'p-1', productName: 'Süd', quantity: '2', moved: '0', inTransit: '2', leftToSend: '0' }],
          }),
        ),
      [`POST ${ORDERS}/o-1/mark-for-deletion`]: () => json(409, { title: 'Refused.', code: 'sales.order_has_documents' }),
    })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    fireEvent.click(button('Silinməyə işarələ'))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() =>
      expect(screen.getByRole('alert').textContent).toContain(
        `${az['order.send.markInTransit']} Sifariş ZAM/7 üzrə sənədlər: Yerdəyişmə YR/4.`,
      ),
    )
    expect(screen.getByRole('alert').textContent).not.toContain('INV/9')
    expect(screen.getByRole('alert').textContent).not.toContain(az['order.mark.draft'])
    // YR/3 has been received, so it does not hold the mark (GH #1440).
    expect(screen.getByRole('alert').textContent).not.toContain('YR/3,')
  })

  it.each(['sales.order_money_held', 'sales.order_money_recorded'] as const)('says in the app language that the order has money: %s', async (code) => {
    api({ [`POST ${ORDERS}/o-1/mark-for-deletion`]: () => json(409, { title: 'Refused.', code }) })
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    fireEvent.click(button('Silinməyə işarələ'))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(az[`refusal.${code}`]))
    expect(screen.getByRole('alert').textContent).not.toContain('Refused.')
  })
})

describe('the order’s comment', () => {
  const comment = () => screen.getByRole('textbox', { name: 'Şərh' }) as HTMLTextAreaElement
  const stored = () => order({ comment: 'Zəng edin' })
  const save = async (server: ReturnType<typeof api>) => {
    fireEvent.click(button('Yadda saxla'))
    await screen.findByText('Yadda saxlandı.')
    return server.sent('PUT', `${ORDERS}/o-1`)[0].body as { comment?: string }
  }
  const answers = () => ({
    [`GET ${ORDERS}/o-1`]: () => json(200, stored()),
    [`PUT ${ORDERS}/o-1`]: () => json(200, stored()),
  })

  it('shows the stored comment and sends it back with another change', async () => {
    const server = api(answers())
    await openOrder()
    expect(comment().value).toBe('Zəng edin')
    expect(document.getElementById(comment().getAttribute('aria-describedby')!)?.textContent).toBe('Şəxsi məlumat yazmayın: təsdiqlənmiş sənəddə şərh dəyişdirilmir.')
    type('Miqdar 1', '3')

    expect((await save(server)).comment).toBe('Zəng edin')
  })

  it('sends the typed comment trimmed', async () => {
    const server = api(answers())
    await openOrder()
    type('Şərh', '  Səhər çatdırın ')

    expect((await save(server)).comment).toBe('Səhər çatdırın')
  })

  it('leaves an emptied comment out, which clears it', async () => {
    const server = api(answers())
    await openOrder()
    type('Şərh', '')

    expect(await save(server)).not.toHaveProperty('comment')
  })
})
