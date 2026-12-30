import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json, stubApi, wrap } from '../documents/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { WarehouseForm } from './WarehouseForm'
import { Warehouses } from './Warehouses'

/* The shop step makes a shop (ERPCO-937): without an active shop a new warehouse starts as one. */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: signedIn.permissions } }) }))

beforeEach(() => {
  signedIn.permissions = ['identity.company.manage', 'parties.read', 'inventory.read', 'inventory.write']
})
afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  localStorage.clear()
  vi.unstubAllGlobals()
})

const warehouse = (id: string, kind: string, isActive = true) => ({ id, code: id, name: id, kind, isActive, version: 1 })
const saved = { id: 'w-9', code: 'ANB-00001', name: 'Gənclik', kind: 'shop', isActive: true, version: 1 }

function api(list: object[]) {
  return stubApi({
    'GET /api/inventory/warehouses': () => json(200, list),
    'GET /api/inventory/settings/warehouse-code': () => json(200, { enabled: true }),
    'POST /api/inventory/warehouses': () => json(201, saved),
    'GET /api/parties/retail-buyers': () => json(200, []),
    'GET /api/identity/company': () => json(200, { countryCode: 'AZ' }),
    'PUT /api/parties/retail-buyers/w-9': () => new Response(null, { status: 204 }),
  })
}

const kind = () => screen.getByRole<HTMLSelectElement>('combobox', { name: az['journal.column.kind'] })
const nameBox = () => screen.getByRole('textbox', { name: `${az['journal.column.name']} *` })
const press = (label: string) => fireEvent.click(screen.getByRole('button', { name: label }))
const read = (sent: ReturnType<typeof api>) => waitFor(() => expect(sent.sent('GET', '/api/inventory/warehouses').length).toBeGreaterThan(0))
/** One turn of the event loop: the answers already asked for are drawn. */
const settle = () => new Promise((resolve) => setTimeout(resolve))

describe('a new warehouse', () => {
  it('starts as a shop while there is no active shop, says who it creates, and closes without asking', async () => {
    api([warehouse('w-1', 'warehouse'), warehouse('w-2', 'shop', false)])
    const onClose = vi.fn()
    wrap(<WarehouseForm initial={null} onClose={onClose} />)

    await waitFor(() => expect(kind().value).toBe('shop'))
    press(az['product.close'])
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(onClose).toHaveBeenCalledTimes(1)

    fireEvent.change(nameBox(), { target: { value: 'Sahil' } })
    await screen.findByText(az['retail.admin.willCreate'].replace('{name}', 'Pərakəndə alıcı, Sahil'))
  })

  it('is saved as that shop, with its retail buyer', async () => {
    const sent = api([])
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)
    await waitFor(() => expect(kind().value).toBe('shop'))

    fireEvent.change(nameBox(), { target: { value: 'Gənclik' } })
    press(az['record.save'])

    await screen.findByText(az['form.saved'])
    expect(sent.sent('POST', '/api/inventory/warehouses')[0].body).toMatchObject({ name: 'Gənclik', kind: 'shop' })
    expect(sent.sent('PUT', '/api/parties/retail-buyers/w-9')).toHaveLength(1)
  })

  it('stays what was chosen', async () => {
    const sent = api([])
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)
    await waitFor(() => expect(kind().value).toBe('shop'))

    fireEvent.change(kind(), { target: { value: 'warehouse' } })
    fireEvent.change(nameBox(), { target: { value: 'Gənclik' } })
    press(az['record.save'])

    await screen.findByText(az['form.saved'])
    expect(sent.sent('POST', '/api/inventory/warehouses')[0].body).toMatchObject({ kind: 'warehouse' })
    expect(sent.sent('PUT', '/api/parties/retail-buyers/w-9')).toHaveLength(0)
  })

  it('is a warehouse once there is an active shop', async () => {
    const sent = api([warehouse('w-2', 'shop')])
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)
    await read(sent)
    await settle()

    expect(kind().value).toBe('warehouse')
  })

  it('leaves the kind of a warehouse that exists', async () => {
    const sent = api([warehouse('w-1', 'warehouse')])
    wrap(<WarehouseForm initial={warehouse('w-1', 'warehouse') as never} onClose={() => {}} />)
    await read(sent)
    await settle()

    expect(kind().value).toBe('warehouse')
    expect(screen.queryByText(az['form.unsaved'])).toBeNull()
  })
})

describe('the warehouses screen', () => {
  const newTitle = () => screen.queryByRole('heading', { name: az['warehouse.title.new'] })

  it('opens at the new form when asked to, and at the list for who may not write', () => {
    api([])
    wrap(<Warehouses startNew />)
    expect(newTitle()).toBeTruthy()

    cleanup()
    signedIn.permissions = ['inventory.read']
    wrap(<Warehouses startNew />)
    expect(newTitle()).toBeNull()
    expect(screen.getByRole('heading', { name: az['nav.item.warehouses'] })).toBeTruthy()
  })

  it('says of an empty list that a shop is needed, without the retail buyer note', async () => {
    api([])
    wrap(<Warehouses />)

    await screen.findByText(az['warehouse.noShop'])
    expect(screen.getByText(az['warehouse.noShop.hint'])).toBeTruthy()
    expect(screen.queryByText(az['retail.admin.shopsOnly'])).toBeNull()
  })

  it('keeps the retail buyer note above a list with warehouses', async () => {
    api([warehouse('w-1', 'warehouse')])
    wrap(<Warehouses />)

    await screen.findByText(az['retail.admin.shopsOnly'])
    expect(screen.queryByText(az['warehouse.noShop'])).toBeNull()
  })

  it('tells nobody to press Create who may not', async () => {
    signedIn.permissions = ['inventory.read']
    api([])
    wrap(<Warehouses />)

    await screen.findByText(az['journal.empty.rows'])
    expect(screen.queryByText(az['warehouse.noShop'])).toBeNull()
  })
})
