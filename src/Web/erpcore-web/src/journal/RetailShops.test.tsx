import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { WarehouseForm } from '../inventory/WarehouseForm'
import az from '../locales/az.json'
import { postInvoice } from '../sales/api'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from '../pages/EntityPage'
import { WarehousesJournal } from './CatalogJournals'
import { DocumentJournal } from './DocumentJournal'

/* Shops and their retail buyers (ERPCO-512): the admin makes them, the card is read only, the list's "Post" takes the money. */

vi.setConfig({ testTimeout: 15_000 })

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: signedIn.permissions } }) }))

const NIZAMI = 'Pərakəndə alıcı, Nizami'
const today = () => new Date().toISOString().slice(0, 10)
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const warehouse = (id: string, name: string) => ({ id, code: id.toUpperCase(), name, kind: 'shop', isActive: true, version: 1 })
const nizami = warehouse('w-1', 'Nizami')
const genclik = warehouse('w-2', 'Gənclik')

type Call = { method: string; path: string; init?: RequestInit }

/** `PUT` on a shop adds its buyer to what the next read answers. */
function stubApi(answer: (method: string, url: URL) => Response | undefined = () => undefined) {
  const calls: Call[] = []
  const buyers = [{ id: 'r-1', name: NIZAMI, warehouseId: 'w-1', offered: true }]
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: today() })
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      calls.push({ method, path: url.pathname, init })
      const own = answer(method, url)
      if (own) return own
      if (method === 'PUT' && url.pathname === '/api/parties/retail-buyers/w-2') {
        buyers.push({ id: 'r-2', name: 'Pərakəndə alıcı, Gənclik', warehouseId: 'w-2', offered: true })
        return new Response(null, { status: 204 })
      }
      if (url.pathname === '/api/parties/retail-buyers') return json(buyers)
      if (url.pathname === '/api/identity/company') return json({ countryCode: 'AZ' })
      if (url.pathname === '/api/inventory/warehouses') return json([nizami, genclik])
      return json({ title: 'Not found' }, 404)
    }),
  )
  return { calls, sent: (method: string, path: string) => calls.filter((call) => call.method === method && call.path === path) }
}

const show = (node: ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )

const bodyOf = (call: Call) => JSON.parse(String(call.init?.body)) as Record<string, unknown>

beforeEach(() => {
  signedIn.permissions = ['identity.company.manage', 'parties.read', 'inventory.write']
})
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

describe('the warehouse list', () => {
  it('shows each shop’s buyer and makes a warehouse a shop in one press, without opening it', async () => {
    const api = stubApi()
    const onOpen = vi.fn()
    show(<WarehousesJournal onOpen={onOpen} onCreate={() => {}} />)
    await screen.findByText(NIZAMI)

    fireEvent.click(screen.getByRole('button', { name: az['retail.admin.createFor'].replace('{warehouse}', 'Gənclik') }))

    await screen.findByText(az['retail.admin.created'].replace('{name}', 'Pərakəndə alıcı, Gənclik'))
    expect(bodyOf(api.sent('PUT', '/api/parties/retail-buyers/w-2')[0])).toEqual({ offered: true })
    expect(onOpen).not.toHaveBeenCalled()
  })

  it('has no buyer column for a member who is not the admin', async () => {
    signedIn.permissions = ['parties.read']
    stubApi()
    show(<WarehousesJournal onOpen={() => {}} />)

    await screen.findByText('Gənclik')
    expect(screen.queryByText(az['retail.admin.column'])).toBeNull()
  })
})

describe('the warehouse form', () => {
  it('names the buyer that saving will make, and makes it after the warehouse', async () => {
    const api = stubApi((method, url) => (method === 'PUT' && url.pathname === '/api/inventory/warehouses/w-2' ? json(genclik) : undefined))
    show(<WarehouseForm initial={genclik as never} onClose={() => {}} />)

    fireEvent.click(await screen.findByRole('checkbox', { name: az['retail.admin.toggle'] }))
    await screen.findByText(az['retail.admin.willCreate'].replace('{name}', 'Pərakəndə alıcı, Gənclik'))
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))

    await screen.findByText(az['form.saved'])
    const writes = api.calls.filter((call) => call.method === 'PUT').map((call) => call.path)
    expect(writes).toEqual(['/api/inventory/warehouses/w-2', '/api/parties/retail-buyers/w-2'])
  })
})

describe('a warehouse whose kind becomes "shop"', () => {
  const depot = { ...genclik, kind: 'warehouse' }

  it('gets its buyer without a second tick', async () => {
    const api = stubApi((method, url) => (method === 'PUT' && url.pathname === '/api/inventory/warehouses/w-2' ? json(genclik) : undefined))
    show(<WarehouseForm initial={depot as never} onClose={() => {}} />)
    await screen.findByRole('checkbox', { name: az['retail.admin.toggle'] })

    fireEvent.change(screen.getByLabelText(az['journal.column.kind']), { target: { value: 'shop' } })

    expect(screen.queryByRole('checkbox', { name: az['retail.admin.toggle'] })).toBeNull()
    await screen.findByText(az['retail.admin.willCreate'].replace('{name}', 'Pərakəndə alıcı, Gənclik'))
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))
    await screen.findByText(az['form.saved'])
    const writes = api.calls.filter((call) => call.method === 'PUT').map((call) => call.path)
    expect(writes).toEqual(['/api/inventory/warehouses/w-2', '/api/parties/retail-buyers/w-2'])
  })

  it('stops saying that saving will make the buyer, also when the buyer list cannot be read again', async () => {
    let reads = 0
    stubApi((method, url) => {
      if (method === 'PUT' && url.pathname === '/api/inventory/warehouses/w-2') return json(genclik)
      if (method === 'GET' && url.pathname === '/api/parties/retail-buyers' && reads++ > 0) return json({ title: 'Alınmadı.' }, 500)
      return undefined
    })
    show(<WarehouseForm initial={depot as never} onClose={() => {}} />)
    await screen.findByRole('checkbox', { name: az['retail.admin.toggle'] })
    fireEvent.change(screen.getByLabelText(az['journal.column.kind']), { target: { value: 'shop' } })
    const willCreate = az['retail.admin.willCreate'].replace('{name}', 'Pərakəndə alıcı, Gənclik')
    await screen.findByText(willCreate)

    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))

    await screen.findByText(az['form.saved'])
    expect(screen.queryByText(willCreate)).toBeNull()
  })

  it('leaves the buyer to the server for a member who may not set it', async () => {
    signedIn.permissions = ['parties.read', 'inventory.write']
    const api = stubApi((method, url) => (method === 'PUT' && url.pathname === '/api/inventory/warehouses/w-2' ? json(genclik) : undefined))
    show(<WarehouseForm initial={depot as never} onClose={() => {}} />)

    fireEvent.change(screen.getByLabelText(az['journal.column.kind']), { target: { value: 'shop' } })
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))

    await screen.findByText(az['form.saved'])
    const writes = api.calls.filter((call) => call.method === 'PUT').map((call) => call.path)
    expect(writes).toEqual(['/api/inventory/warehouses/w-2'])
  })
})

describe('the list’s "Post" of a shop’s sale on credit', () => {
  const row = {
    id: 'i-1',
    kind: 'invoice',
    status: 'draft',
    number: null,
    issueDate: '2026-12-05',
    currency: 'AZN',
    gross: '23.60',
    buyerName: null,
    customerName: 'Demo Müştəri MMC',
    customerId: 'c-1',
    warehouseId: 'w-1',
  }
  const read = { ...row, saleDate: '2026-12-05', dueDate: null, net: '20.00', vat: '3.60', exemptionBasis: null, lines: [], version: 4 }

  it('asks it as one, posts, and opens the payment window over the list', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    let done = false
    const api = stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row])
      if (url.pathname === '/api/sales/invoices/i-1')
        return json(done ? { ...read, status: 'posted', number: 'INV/2026/000001' } : read)
      if (method === 'POST' && url.pathname === '/api/sales/invoices/i-1/post') {
        done = true
        return json({})
      }
      if (url.pathname === '/api/payments/receivables/i-1')
        return json({ currency: 'AZN', gross: '23.60', paid: '0.00', credited: '0.00', outstanding: '23.60' })
      return undefined
    })
    show(<DocumentJournal kind="invoice" />)
    await screen.findByText('Demo Müştəri MMC')
    await waitFor(() => expect(api.sent('GET', '/api/parties/retail-buyers')).not.toHaveLength(0))
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))

    const question = await screen.findByRole('alertdialog', { name: az['shopDebt.title'] })
    fireEvent.click(within(question).getByRole('button', { name: az['shopDebt.takeNow'] }))

    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    expect(bodyOf(api.sent('POST', '/api/sales/invoices/i-1/post')[0])).toEqual({ version: 4 })
    await waitFor(() => expect(window_.textContent).toContain('INV/2026/000001 təsdiqləndi'))
    await waitFor(() => expect(window_.textContent).toContain(`${az['form.field.customer']}Demo Müştəri MMC`))
    expect(within(window_).getByRole('button', { name: new RegExp(az['shopDebt.keep']) })).toBeTruthy()
  })
})

describe('the buyer’s card', () => {
  const field = (name: string) => ({ name, type: 'string', label: { az: name, en: name } })

  it('is shown read only, with the reason and no copy', async () => {
    signedIn.permissions = ['parties.read', 'parties.write']
    stubApi((_, url) => {
      if (url.pathname === '/api/metadata/entities/customer')
        return json({ name: 'customer', label: { az: 'Müştəri', en: 'Customer' }, fields: [field('name')] })
      if (url.pathname === '/api/metadata/records/customer/r-1') return json({ id: 'r-1', version: 1, data: { name: NIZAMI } })
      return undefined
    })
    show(
      <InWindows first={{ type: 'customer', id: 'r-1' }}>
        <EntityPage entity="customer" />
      </InWindows>,
    )

    await screen.findByText(az['retail.card.locked'].replace('{shop}', 'Nizami'))
    expect(screen.getByDisplayValue(NIZAMI).closest(':disabled, [readonly]')).not.toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(az['form.action.save']) })).toBeNull()
  })
})

describe('the list’s "Post"', () => {
  const row = {
    id: 'i-1',
    kind: 'invoice',
    status: 'draft',
    number: null,
    issueDate: '2026-12-05',
    currency: 'AZN',
    gross: '23.60',
    buyerName: NIZAMI,
    customerId: 'r-1',
    warehouseId: 'w-1',
  }
  const read = { ...row, saleDate: '2026-12-05', dueDate: null, net: '20.00', vat: '3.60', exemptionBasis: null, lines: [], version: 4 }

  it('takes the money of a retail invoice', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    const api = stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row])
      if (url.pathname === '/api/sales/invoices/i-1') return json(read)
      if (method === 'POST' && url.pathname === '/api/sales/invoices/i-1/post') return json({})
      return undefined
    })
    show(<DocumentJournal kind="invoice" />)
    await screen.findByText(NIZAMI)
    await waitFor(() => expect(api.sent('GET', '/api/parties/retail-buyers')).not.toHaveLength(0))
    fireEvent.click(document.querySelector('tbody tr')!)

    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
    fireEvent.click(within(window_).getByRole('button', { name: new RegExp(az['retail.pay.post']) }))

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(bodyOf(api.sent('POST', '/api/sales/invoices/i-1/post')[0])).toEqual({
      version: 4,
      payment: { method: 'cash', amount: '23.60', date: today() },
    })
  })

  // GH #1590: the list is what the cashier sees after the sale, so the change and the receipt are said there.
  it('says the change and offers the receipt over the list after a sale paid in cash', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row])
      if (url.pathname === '/api/sales/invoices/i-1') return json(read)
      if (method === 'POST' && url.pathname === '/api/sales/invoices/i-1/post') return json({})
      return undefined
    })
    show(<DocumentJournal kind="invoice" />)
    await screen.findByText(NIZAMI)
    await waitFor(() => expect(document.querySelector('tbody tr')).not.toBeNull())
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
    fireEvent.change(within(window_).getByRole('textbox', { name: az['payment.received'] }), { target: { value: '30' } })
    fireEvent.click(within(window_).getByRole('button', { name: new RegExp(az['retail.pay.post']) }))

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
    expect(document.querySelector('.paid-notice')!.textContent).toMatch(/Qaytarılacaq\s+6,40\s₼/)

    const notice = document.querySelector<HTMLElement>('.paid-notice')!
    fireEvent.click(within(notice).getByRole('button', { name: az['print.receipt.close'] }))
    expect(document.querySelector('.paid-notice')).toBeNull()
  })

  it('takes the last buyer’s change and receipt off the list when the next sale is posted', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    const api = stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row, { ...row, id: 'i-2' }])
      if (url.pathname === '/api/sales/invoices/i-1') return json(read)
      if (url.pathname === '/api/sales/invoices/i-2') return json({ ...read, id: 'i-2' })
      if (method === 'POST' && url.pathname.endsWith('/post')) return json({})
      return undefined
    })
    show(<DocumentJournal kind="invoice" />)
    await waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(2))
    await waitFor(() => expect(api.sent('GET', '/api/parties/retail-buyers')).not.toHaveLength(0))
    const sell = async (index: number) => {
      // The list is read again after a sale.
      await waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(2))
      fireEvent.click(document.querySelectorAll('tbody tr')[index])
      fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
      const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
      await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
      return window_
    }

    const first = await sell(0)
    fireEvent.change(within(first).getByRole('textbox', { name: az['payment.received'] }), { target: { value: '30' } })
    fireEvent.click(within(first).getByRole('button', { name: new RegExp(az['retail.pay.post']) }))
    await waitFor(() => expect(document.querySelector('.paid-notice')).not.toBeNull())

    const second = await sell(1)
    fireEvent.change(within(second).getByRole('combobox', { name: az['payment.method'] }), { target: { value: 'card' } })
    fireEvent.click(within(second).getByRole('button', { name: new RegExp(az['retail.pay.post']) }))

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-2/post')).toHaveLength(1))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.querySelector('.paid-notice')).toBeNull()
  })

  it('takes it off also when the next sale is posted from its own window (GH #1636)', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row])
      if (url.pathname === '/api/sales/invoices/i-1') return json(read)
      if (method === 'POST' && url.pathname.endsWith('/post')) return json({})
      return undefined
    })
    show(<DocumentJournal kind="invoice" />)
    await screen.findByText(NIZAMI)
    await waitFor(() => expect(document.querySelector('tbody tr')).not.toBeNull())
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
    fireEvent.click(within(window_).getByRole('button', { name: new RegExp(az['retail.pay.post']) }))
    await waitFor(() => expect(document.querySelector('.paid-notice')).not.toBeNull())

    // What the sale's own window calls; the list behind it only hears of it.
    await act(() => postInvoice('i-9', 1, 'key-9'))

    expect(document.querySelector('.paid-notice')).toBeNull()
  })

  it('sends another method as another request after a lost answer, and the same choice with the same key', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.write', 'payments.read']
    const api = stubApi((method, url) => {
      if (url.pathname === '/api/sales/invoices') return json([row])
      if (url.pathname === '/api/sales/invoices/i-1') return json(read)
      if (method === 'POST' && url.pathname === '/api/sales/invoices/i-1/post') throw new TypeError('Failed to fetch')
      return undefined
    })
    const posts = () => api.sent('POST', '/api/sales/invoices/i-1/post')
    const keyOf = (call: Call) => new Headers(call.init?.headers).get('Idempotency-Key')
    show(<DocumentJournal kind="invoice" />)
    await screen.findByText(NIZAMI)
    await waitFor(() => expect(api.sent('GET', '/api/parties/retail-buyers')).not.toHaveLength(0))
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
    const take = within(window_).getByRole<HTMLButtonElement>('button', { name: new RegExp(az['retail.pay.post']) })
    const again = async (count: number) => {
      await waitFor(() => expect(take.disabled).toBe(false))
      fireEvent.click(take)
      await waitFor(() => expect(posts()).toHaveLength(count))
    }

    await again(1)
    await again(2)
    expect(keyOf(posts()[0])).toBeTruthy()
    expect(keyOf(posts()[1])).toBe(keyOf(posts()[0]))

    await waitFor(() => expect(take.disabled).toBe(false))
    fireEvent.change(within(window_).getByLabelText(az['payment.method']), { target: { value: 'card' } })
    await again(3)
    expect(keyOf(posts()[2])).not.toBe(keyOf(posts()[0]))
  })
})
