import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CountForm } from './inventory/CountForm'
import { StockPostingForm } from './inventory/StockPostingForm'
import { Warehouses } from './inventory/Warehouses'
import { InvoiceForm } from './documents/InvoiceForm'
import { InvoiceFromOrderDialog } from './documents/InvoiceFromOrderDialog'
import { MovementsDialog } from './documents/MovementsDialog'
import { OrderForm } from './documents/OrderForm'
import { TillField, useTill } from './documents/TillField'
import { json, stubApi, wrap } from './documents/testing'
import { WarehouseSelect } from './documents/WarehouseSelect'
import { Employees } from './employees/Employees'
import { PaymentsJournal } from './journal/RegisterJournals'
import { WarehouseSelect as WarehouseFilter } from './journal/JournalFilters'
import az from './locales/az.json'
import { ProblemError } from './metadata/api'
import { ActionKeys } from './sales/actionKeys'
import type { OrderDetail } from './sales/orders'
import { SettingsPage } from './settings/SettingsPage'
import { hasUnsavedChanges, resetUnsavedChanges } from './unsaved'

/*
 * Location scope in the web (GH #620, plan S12): a member limited to some shops is offered only those (a transfer's
 * destination offers all), a member with exactly one starts with it, and what the server refuses them is not offered.
 */

vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ user: null as unknown }))
vi.mock('./auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))

const SHOPS = [
  { id: 'w-1', code: 'A', name: 'Əsas anbar', isActive: true },
  { id: 'w-2', code: 'B', name: 'Mağaza', isActive: true },
  { id: 'w-3', code: 'C', name: 'Sədərək', isActive: true },
]

const PERMISSIONS = [
  'sales.read',
  'sales.write',
  'payments.read',
  'inventory.read',
  'inventory.write',
  'catalog.read',
  'identity.company.manage',
  'identity.employees.manage',
]

const member = (scope: string[] | null) => ({
  userId: 'u-1',
  email: 'seller@example.com',
  tenantId: 't-a',
  permissions: PERMISSIONS,
  restrictLocations: scope !== null,
  warehouseIds: scope ?? [],
})

const as = (scope: string[] | null) => {
  session.user = member(scope)
}

const shops = () => stubApi({ 'GET /api/inventory/warehouses': () => json(200, SHOPS) })

/** Answers what `list` holds at the time; tells whether the screen has read an answer. */
function shopsRead(list: () => typeof SHOPS) {
  let read = false
  stubApi({
    'GET /api/inventory/warehouses': () => {
      const response = json(200, list())
      const parse = response.json.bind(response)
      response.json = () => parse().finally(() => (read = true))
      return response
    },
  })
  return () => read
}

beforeEach(() => resetUnsavedChanges())

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const WAREHOUSE = az['form.field.warehouse']

const fieldValue = (name: string) => (screen.getByRole('combobox', { name }) as HTMLInputElement).value

/** The names a warehouse picker offers in its selection window. */
async function offered(anyWarehouse?: boolean) {
  wrap(<WarehouseSelect ariaLabel={WAREHOUSE} value="" label="" anyWarehouse={anyWarehouse} onChange={() => undefined} />)
  fireEvent.keyDown(screen.getByRole('combobox', { name: WAREHOUSE }), { key: 'F4' })
  const window = await screen.findByRole('dialog')
  await within(window).findByText('Mağaza')
  return {
    names: SHOPS.map((shop) => shop.name).filter((name) => within(window).queryByText(name) !== null),
    create: within(window).queryByRole('button', { name: az['journal.action.create'] }),
  }
}

describe('warehouse pickers', () => {
  it('offer a limited member their own shops only, and no new warehouse', async () => {
    as(['w-1', 'w-2'])
    shops()

    const { names, create } = await offered()

    expect(names).toEqual(['Əsas anbar', 'Mağaza'])
    expect(create).toBeNull()
  })

  it("offer every shop as a transfer's destination", async () => {
    as(['w-2'])
    shops()

    const { names, create } = await offered(true)

    expect(names).toEqual(['Əsas anbar', 'Mağaza', 'Sədərək'])
    expect(create).toBeNull()
  })

  it('offer a member who is not limited every shop and a new one', async () => {
    as(null)
    shops()

    const { names, create } = await offered()

    expect(names).toEqual(['Əsas anbar', 'Mağaza', 'Sədərək'])
    expect(create).not.toBeNull()
  })

  it('narrow the journal filter to the own shops', () => {
    as(['w-2'])

    wrap(<WarehouseFilter value="" options={SHOPS} onChange={() => undefined} />)

    expect(screen.getAllByRole('option').map((option) => option.textContent)).toEqual([
      az['journal.filter.warehouseAll'],
      'Mağaza',
    ])
  })

  it('offer a limited member their own tills only', async () => {
    as(['w-1', 'w-2'])
    shops()
    function Till() {
      return <TillField till={useTill('w-1', 'cash')} />
    }

    wrap(<Till />)

    const till = await screen.findByLabelText(az['payment.till'])
    expect(within(till).getAllByRole('option').map((option) => option.textContent)).toEqual(['Əsas anbar', 'Mağaza'])
  })

  /** SHOPS with these switched off. */
  const off = (...ids: string[]) => SHOPS.map((shop) => ({ ...shop, isActive: !ids.includes(shop.id) }))

  // The invoice's shop is switched off and others are in use: the server takes no till by itself (#1190).
  it("ask a limited member for their one till in use when it is not the invoice's shop", async () => {
    as(['w-1', 'w-2'])
    stubApi({ 'GET /api/inventory/warehouses': () => json(200, off('w-1')) })
    function Till() {
      return <TillField till={useTill('w-1', 'cash')} />
    }

    wrap(<Till />)

    const till = await screen.findByLabelText(az['payment.till'])
    expect(within(till).getAllByRole('option').map((option) => option.textContent)).toEqual([az['sales.missing'], 'Mağaza'])
  })

  it('ask nothing when the company has one till in use: the server takes it', async () => {
    as(['w-1', 'w-2'])
    const read = shopsRead(() => off('w-1', 'w-3'))
    function Till() {
      return <TillField till={useTill('w-1', 'cash')} />
    }

    wrap(<Till />)

    await waitFor(() => expect(read()).toBe(true))
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(screen.queryByLabelText(az['payment.till'])).toBeNull()
  })

  it('show the refusal at that field when the shop was switched off after the window opened', async () => {
    as(['w-1', 'w-2'])
    let shopsNow = off('w-2')
    const read = shopsRead(() => shopsNow)
    function Till() {
      const till = useTill('w-1', 'cash')
      return (
        <>
          <TillField till={till} />
          <button onClick={() => void till.refused(new ProblemError(400, 'Refused.', 'payments.till_required', {}))}>pay</button>
        </>
      )
    }
    wrap(<Till />)
    await waitFor(() => expect(read()).toBe(true))
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(screen.queryByLabelText(az['payment.till'])).toBeNull()

    shopsNow = off('w-1')
    fireEvent.click(screen.getByRole('button', { name: 'pay' }))

    expect(await screen.findByRole('alert')).toBeTruthy()
    expect(screen.getByLabelText(az['payment.till'])).toBeTruthy()
  })
})

/* "Prefill when there is exactly one" (decision, point 5). A prefilled new form holds nothing of the user's yet. */
describe('a new document of a member with one shop', () => {
  const NEW_FORMS = [
    ['an invoice', () => <InvoiceForm id={null} onClose={() => undefined} />, WAREHOUSE],
    ['an order', () => <OrderForm id={null} onClose={() => undefined} onOpenInvoice={() => undefined} />, WAREHOUSE],
    ['a stock count', () => <CountForm id={null} onClose={() => undefined} />, WAREHOUSE],
    ['a goods receipt', () => <StockPostingForm kind="receipt" onClose={() => undefined} />, WAREHOUSE],
    ['a goods issue', () => <StockPostingForm kind="issue" onClose={() => undefined} />, WAREHOUSE],
    ['a transfer', () => <StockPostingForm kind="transfer" onClose={() => undefined} />, az['posting.from']],
  ] as const

  it.each(NEW_FORMS)('starts %s with that shop, and it is not unsaved work', async (_, form, label) => {
    as(['w-2'])
    shops()

    wrap(form())

    await waitFor(() => expect(fieldValue(label)).toBe('Mağaza'))
    // The company's date arrives after the form opens: the shop stays, and the form is still untouched.
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(fieldValue(label)).toBe('Mağaza')
    expect(hasUnsavedChanges()).toBe(false)
  })

  it.each(NEW_FORMS)('leaves %s without a shop for a member with two', async (_, form, label) => {
    as(['w-1', 'w-2'])
    shops()

    wrap(form())

    // The picker reads the list after the form's own reads: once it shows, those have been answered.
    const field = screen.getByRole('combobox', { name: label }) as HTMLInputElement
    fireEvent.keyDown(field, { key: 'F4' })
    await within(await screen.findByRole('dialog')).findByText('Mağaza')
    expect(field.value).toBe('')
  })

  it("offers every shop in a transfer form's destination", async () => {
    as(['w-2'])
    shops()
    wrap(<StockPostingForm kind="transfer" onClose={() => undefined} />)
    await waitFor(() => expect(fieldValue(az['posting.from'])).toBe('Mağaza'))

    fireEvent.keyDown(screen.getByRole('combobox', { name: az['posting.to'] }), { key: 'F4' })

    const picker = await screen.findByRole('dialog')
    expect(await within(picker).findByText('Sədərək')).toBeTruthy()
    expect(within(picker).getByText('Əsas anbar')).toBeTruthy()
  })

  it("leaves a transfer's destination empty", async () => {
    as(['w-2'])
    shops()

    wrap(<StockPostingForm kind="transfer" onClose={() => undefined} />)

    await waitFor(() => expect(fieldValue(az['posting.from'])).toBe('Mağaza'))
    expect(fieldValue(az['posting.to'])).toBe('')
  })

  it('starts an invoice from an order that names no shop with that shop', async () => {
    as(['w-2'])
    shops()

    wrap(
      <InvoiceFromOrderDialog
        order={
          {
            id: 'o-1',
            version: 1,
            warehouseId: null,
            lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '1', openQuantity: '1', unitPrice: '5' }],
          } as unknown as OrderDetail
        }
        keys={new ActionKeys()}
        onOpenInvoice={() => undefined}
        onReread={() => undefined}
        onClose={() => undefined}
      />,
    )

    await waitFor(() => expect(fieldValue(WAREHOUSE)).toBe('Mağaza'))
  })
})

describe('what the server refuses a limited member is not offered', () => {
  it.each([
    [['w-2'] as string[] | null, false],
    [null, true],
  ])("the journal entries in a document's movements (limited to %s)", async (scope, shown) => {
    as(scope)
    const api = stubApi()

    wrap(<MovementsDialog sourceType="sales.invoice" sourceId="i-1" onClose={() => undefined} />)

    await screen.findByText(az['movements.stock'])
    expect(screen.queryByText(az['movements.ledger']) !== null).toBe(shown)
    expect(api.sent('GET', '/api/ledger/entries').length > 0).toBe(shown)
  })

  it.each([
    [['w-2'] as string[] | null, false],
    [null, true],
  ])('the day total tab (limited to %s)', (scope, shown) => {
    as(scope)
    shops()

    wrap(<PaymentsJournal userId="u-1" />)

    expect(screen.queryByRole('tab', { name: az['dayTotal.tab'] }) !== null).toBe(shown)
  })

  it.each([
    [['w-2'] as string[] | null, false],
    [null, true],
  ])('a new warehouse in the warehouse journal (limited to %s)', async (scope, shown) => {
    as(scope)
    shops()

    wrap(<Warehouses />)

    await screen.findByText('Mağaza')
    expect(screen.queryByRole('button', { name: az['journal.action.create'] }) !== null).toBe(shown)
  })

  it.each([
    [['w-2'] as string[] | null, false],
    [null, true],
  ])('adding an employee (limited to %s)', async (scope, shown) => {
    as(scope)
    stubApi({
      'GET /api/identity/employees': () =>
        json(200, [{ id: 'e-1', name: 'Aysel Məmmədova', warehouseId: null, userId: null, isActive: true }]),
    })

    wrap(<Employees />)

    await screen.findByText('Aysel Məmmədova')
    expect(screen.queryByRole('button', { name: az['employees.add'] }) !== null).toBe(shown)
  })

  it.each([
    [['w-2'] as string[] | null, false],
    [null, true],
  ])('the warehouse settings tab (limited to %s)', (scope, shown) => {
    as(scope)
    stubApi()

    wrap(<SettingsPage />)

    expect(screen.queryByRole('tab', { name: az['settings.tab.warehouse'] }) !== null).toBe(shown)
  })
})
