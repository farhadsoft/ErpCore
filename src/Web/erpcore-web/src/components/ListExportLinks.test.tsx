import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { PriceListsJournal, UnitsJournal, VatRatesJournal, WarehousesJournal } from '../journal/CatalogJournals'
import { CountsJournal } from '../journal/CountsJournal'
import { DocumentJournal } from '../journal/DocumentJournal'
import { MovementsJournal, OrdersJournal, PaymentsJournal } from '../journal/RegisterJournals'
import az from '../locales/az.json'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from '../pages/EntityPage'

const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({}),
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const definition = (name: string) => ({
  name,
  label: { en: name },
  fields: [{ name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' }, sortable: true }],
})

const warehouses = [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true }]

/** The server of these tests. An export route is only ever a download, so no screen may request one by itself. */
function stubApi() {
  const urls: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      urls.push(url)
      if (url.pathname === '/api/inventory/warehouses') return json(warehouses)
      const entity = /^\/api\/metadata\/entities\/(\w+)$/.exec(url.pathname)
      if (entity) return json(definition(entity[1]))
      if (url.pathname.startsWith('/api/metadata/records/') || url.pathname === '/api/inventory/movements') {
        return json({ items: [], nextCursor: null })
      }
      return json([])
    }),
  )
  return { asked: (path: string) => urls.filter((url) => url.pathname === path) }
}

function show(screenUnderTest: ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {screenUnderTest}
    </IntlProvider>,
  )
}

/** The path and query of a download link, the format apart, so a test names exactly the filters it expects. */
async function downloads() {
  const group = await screen.findByRole('group', { name: az['export.group'] })
  return within(group)
    .getAllByRole('link')
    .map((link) => {
      const url = new URL(link.getAttribute('href')!, 'http://localhost')
      const { format, ...filters } = Object.fromEntries(url.searchParams)
      return { name: link.textContent, path: url.pathname, format, filters }
    })
}

const both = (path: string, filters: Record<string, string> = {}) => [
  { name: 'CSV', path, format: 'csv', filters },
  { name: 'XLSX', path, format: 'xlsx', filters },
]

const open = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))

function choosePeriod(from: string, to: string) {
  open(/^Dövr:/)
  const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: from } })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: to } })
}

const choose = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })

const none = () => {}

const screens: Array<{
  name: string
  node: ReactNode
  list: string
  path: string
  read: string
  filters?: Record<string, string>
}> = [
  {
    name: 'warehouses',
    node: <WarehousesJournal onOpen={none} onCreate={none} />,
    list: '/api/inventory/warehouses',
    path: '/api/inventory/warehouses/export', read: 'inventory.read',
  },
  { name: 'stock movements', node: <MovementsJournal />, list: '/api/inventory/movements', path: '/api/inventory/movements/export', read: 'inventory.read' },
  {
    name: 'stock counts',
    node: <CountsJournal onOpen={none} onCreate={none} />,
    list: '/api/inventory/counts',
    path: '/api/inventory/counts/export', read: 'inventory.read',
  },
  { name: 'payments', node: <PaymentsJournal />, list: '/api/payments/payments', path: '/api/payments/payments/export', read: 'payments.read' },
  { name: 'price lists', node: <PriceListsJournal />, list: '/api/catalog/price-lists', path: '/api/catalog/price-lists/export', read: 'catalog.read' },
  { name: 'VAT rates', node: <VatRatesJournal />, list: '/api/catalog/vat-rates', path: '/api/catalog/vat-rates/export', read: 'catalog.read' },
  { name: 'customer orders', node: <OrdersJournal />, list: '/api/sales/orders', path: '/api/sales/orders/export', read: 'sales.read' },
  {
    name: 'sales documents',
    node: <DocumentJournal kind="invoice" />,
    list: '/api/sales/invoices',
    path: '/api/sales/invoices/export', read: 'sales.read',
    filters: { kind: 'invoice' },
  },
  {
    name: 'returns',
    node: <DocumentJournal kind="credit_note" />,
    list: '/api/sales/invoices',
    path: '/api/sales/invoices/export', read: 'sales.read',
    filters: { kind: 'credit_note' },
  },
  ...[
    ['customer', 'parties.read'],
    ['supplier', 'parties.read'],
    ['product', 'catalog.read'],
    ['x_lease', 'metadata.records.read'],
  ].map(([entity, read]) => ({
    name: `${entity} records`,
    read,
    node: (
      <InWindows>
        <EntityPage entity={entity} />
      </InWindows>
    ),
    list: `/api/metadata/records/${entity}`,
    path: `/api/metadata/records/${entity}/export`,
  })),
]

describe('CSV and XLSX on the lists (ERPCO-253)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    session.permissions = ['*']
  })

  it.each(screens)('offers the $name file in both formats', async ({ node, path, filters }) => {
    stubApi()
    show(node)

    expect(await downloads()).toEqual(both(path, filters))
  })

  it.each(screens)('needs the list permission and reporting.export for the $name file', async ({ node, path, read, filters }) => {
    session.permissions = [read, 'reporting.export']
    stubApi()
    show(node)

    expect(await downloads()).toEqual(both(path, filters))
  })

  it.each(screens)('offers no $name file without either permission', async ({ node, list, read }) => {
    for (const permissions of [[read], ['reporting.export']]) {
      session.permissions = permissions
      const api = stubApi()
      show(node)

      await waitFor(() => expect(api.asked(list)).not.toHaveLength(0))
      await new Promise((resolve) => setTimeout(resolve, 0))
      expect(screen.queryByRole('group', { name: az['export.group'] })).toBeNull()
      expect(screen.queryByRole('link', { name: /CSV|XLSX/ })).toBeNull()
      cleanup()
    }
  })

  // A new bundle can meet a host that does not send them yet: the screen stays up, without the buttons.
  it('offers no file when the session names no permissions', async () => {
    session.permissions = undefined as unknown as string[]
    const api = stubApi()
    show(<PaymentsJournal />)

    await waitFor(() => expect(api.asked('/api/payments/payments')).not.toHaveLength(0))
    expect(screen.queryByRole('link', { name: /CSV|XLSX/ })).toBeNull()
  })

  // The buttons come from the session: showing them asks no export route anything.
  it.each(screens)('requests nothing from the $name export route', async ({ node, path }) => {
    const api = stubApi()
    show(node)
    await downloads()

    expect(api.asked(path)).toHaveLength(0)
  })

  it('takes the period and the warehouse of the stock movements', async () => {
    stubApi()
    show(<MovementsJournal />)
    await downloads()

    choosePeriod('2026-12-01', '2026-12-31')
    await screen.findByRole('option', { name: 'Əsas anbar' })
    choose(az['journal.column.warehouse'], 'w-1')

    expect(await downloads()).toEqual(
      both('/api/inventory/movements/export', { from: '2026-12-01', to: '2026-12-31', warehouseId: 'w-1' }),
    )
  })

  it('takes the period, the status and the warehouse of the stock counts', async () => {
    stubApi()
    show(<CountsJournal onOpen={none} onCreate={none} />)
    await downloads()

    choosePeriod('2026-12-01', '2026-12-31')
    await screen.findByRole('option', { name: 'Əsas anbar' })
    choose(az['journal.filter.status'], 'posted')
    choose(az['journal.column.warehouse'], 'w-1')

    expect(await downloads()).toEqual(
      both('/api/inventory/counts/export', { from: '2026-12-01', to: '2026-12-31', status: 'posted', warehouseId: 'w-1' }),
    )
  })

  it('takes the period of the payments', async () => {
    stubApi()
    show(<PaymentsJournal />)
    await downloads()

    choosePeriod('2026-12-01', '2026-12-31')

    expect(await downloads()).toEqual(both('/api/payments/payments/export', { from: '2026-12-01', to: '2026-12-31' }))
  })

  it('takes the period and the search of the customer orders', async () => {
    stubApi()
    show(<OrdersJournal />)
    await downloads()

    choosePeriod('2026-12-01', '2026-12-31')
    choose(az['journal.filter.text'], ' Alıcı ')

    await waitFor(async () =>
      expect(await downloads()).toEqual(
        both('/api/sales/orders/export', { from: '2026-12-01', to: '2026-12-31', q: 'Alıcı' }),
      ),
    )
  })

  it('takes the period, the search, the status and the warehouse of the sales documents', async () => {
    stubApi()
    show(<DocumentJournal kind="invoice" />)
    await downloads()

    choosePeriod('2026-12-01', '2026-12-31')
    await screen.findByRole('option', { name: 'Əsas anbar' })
    choose(az['journal.filter.text'], 'INV')
    choose(az['journal.filter.status'], 'draft')
    choose(az['journal.column.warehouse'], 'w-1')

    await waitFor(async () =>
      expect(await downloads()).toEqual(
        both('/api/sales/invoices/export', {
          kind: 'invoice',
          status: 'draft',
          from: '2026-12-01',
          to: '2026-12-31',
          q: 'INV',
          warehouseId: 'w-1',
        }),
      ),
    )
  })

  it('takes the sort of the record list, and keeps it over a visit to a card window (decision 175)', async () => {
    stubApi()
    show(
      <InWindows>
        <EntityPage entity="customer" />
      </InWindows>,
    )
    await downloads()

    fireEvent.click(await screen.findByRole('button', { name: 'Kod' }))
    fireEvent.click(screen.getByRole('button', { name: /^Kod/ }))
    expect(await downloads()).toEqual(both('/api/metadata/records/customer/export', { sort: '-code' }))

    // The list stays as it was under the card's window, so the file still follows its sort.
    open(az['journal.action.create'])
    fireEvent.click(await screen.findByRole('button', { name: az['product.close'] }))
    expect(await downloads()).toEqual(both('/api/metadata/records/customer/export', { sort: '-code' }))
  })

  it('offers no file for the units, which have no export route', async () => {
    const api = stubApi()
    show(<UnitsJournal />)

    await waitFor(() => expect(api.asked('/api/catalog/units')).toHaveLength(1))
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(screen.queryByRole('link', { name: /CSV|XLSX/ })).toBeNull()
    expect(api.asked('/api/catalog/units/export')).toHaveLength(0)
  })
})
