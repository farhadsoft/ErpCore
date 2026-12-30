import { cleanup, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, stubApi, wrap } from '../documents/testing'
import az from '../locales/az.json'
import { WarehouseForm } from './WarehouseForm'

/* A new warehouse leaves its code to the program, as a product does; only a rule switched off asks for one. */

const signedIn = vi.hoisted(() => ({ permissions: ['identity.company.manage', 'parties.read', 'inventory.read', 'inventory.write'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: signedIn.permissions } }) }))

afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

const saved = { id: 'w-9', code: 'ANB-00001', name: 'Gənclik', kind: 'storage', isActive: true, version: 1 }
const RULE = 'GET /api/inventory/settings/warehouse-code'
const rule = (enabled: boolean) => () => json(200, { enabled })
const codeOff = az['record.refusal.numbering.code_series_disabled']
// The box is starred only where a code must be typed.
const codeBox = () => screen.getByRole('textbox', { name: new RegExp(`^${az['journal.column.code']}( \\*)?$`) }) as HTMLInputElement
const type = (label: string, value: string) =>
  fireEvent.change(screen.getByRole('textbox', { name: new RegExp(`^${label}( \\*)?$`) }), { target: { value } })
const save = () => fireEvent.click(screen.getByRole('button', { name: az['record.save'] }))

describe('the code of a new warehouse', () => {
  it('may be left out: the box says the program gives it, and shows it after saving, the retail tick too', async () => {
    const api = stubApi({
      [RULE]: rule(true),
      // With a shop already, a new warehouse starts as a warehouse and has the retail tick.
      'GET /api/inventory/warehouses': () => json(200, [{ ...saved, id: 'w-1', kind: 'shop' }]),
      'POST /api/inventory/warehouses': () => json(201, saved),
      'GET /api/parties/retail-buyers': () => json(200, []),
      'PUT /api/parties/retail-buyers/w-9': () => new Response(null, { status: 204 }),
    })
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)
    expect(codeBox().placeholder).toBe(az['record.code.auto'])

    type(az['journal.column.name'], 'Gənclik')
    fireEvent.click(await screen.findByRole('checkbox', { name: az['retail.admin.toggle'] }))
    save()

    await screen.findByText(az['form.saved'])
    expect(api.sent('POST', '/api/inventory/warehouses')[0].body).toMatchObject({ code: '', name: 'Gənclik' })
    expect(api.sent('PUT', '/api/parties/retail-buyers/w-9')).toHaveLength(1)
    expect(codeBox().value).toBe('ANB-00001')
    expect(codeBox().placeholder).toBe('')
  })

  it('is asked for, with the reason, when the company’s rule is off', async () => {
    const api = stubApi({ [RULE]: rule(false) })
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)
    await vi.waitFor(() => expect(codeBox().placeholder).toBe(''))

    type(az['journal.column.name'], 'Gənclik')
    save()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(az['journal.column.code'])
    expect(screen.getByText(codeOff)).toBeTruthy()
    expect(api.sent('POST', '/api/inventory/warehouses')).toEqual([])
  })

  it('is asked for under its box when the server refuses the empty one', async () => {
    const api = stubApi({
      [RULE]: rule(true),
      'POST /api/inventory/warehouses': () => json(422, { title: 'Codes are off', code: 'numbering.code_series_disabled' }),
    })
    wrap(<WarehouseForm initial={null} onClose={() => {}} />)

    type(az['journal.column.name'], 'Gənclik')
    save()

    await screen.findByText(codeOff)
    expect(codeBox().getAttribute('aria-invalid')).toBe('true')
    save()
    expect((await screen.findByRole('alert')).textContent).toContain(az['journal.column.code'])
    expect(screen.getByText(codeOff)).toBeTruthy()
    expect(api.sent('POST', '/api/inventory/warehouses')).toHaveLength(1)
  })
})

describe('the code of a warehouse that exists', () => {
  it('stays required', async () => {
    const api = stubApi()
    wrap(<WarehouseForm initial={saved as never} onClose={() => {}} />)
    expect(codeBox().placeholder).toBe('')

    type(az['journal.column.code'], '')
    save()

    expect((await screen.findByRole('alert')).textContent).toContain(az['journal.column.code'])
    expect(api.sent('PUT', '/api/inventory/warehouses/w-9')).toEqual([])
    expect(api.calls.some((call) => call.path === '/api/inventory/settings/warehouse-code')).toBe(false)
  })
})
