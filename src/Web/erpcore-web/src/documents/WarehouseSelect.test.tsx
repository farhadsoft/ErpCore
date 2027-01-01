import { cleanup, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WarehouseSelect } from './WarehouseSelect'
import az from '../locales/az.json'
import { json, stubApi, wrap } from './testing'

const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { tenantId: 't-a', permissions: session.permissions } }) }))

vi.mock('../sales/api', async (original) => ({
  ...(await original<object>()),
  listWarehouses: async () => [
    { id: 'w-1', code: 'QIZIL', name: 'QIZIL ANBAR', isActive: true },
    { id: 'w-2', code: 'MAIN', name: 'Main', isActive: true },
    { id: 'w-3', code: 'IL', name: 'İLKİN', isActive: true },
  ],
}))

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
})

async function matches(text: string) {
  wrap(<WarehouseSelect ariaLabel="Anbar" value="" label="" onChange={() => undefined} />)
  fireEvent.change(screen.getByRole('combobox', { name: 'Anbar' }), { target: { value: text } })
  const list = await screen.findByRole('listbox', { name: 'Anbar' })
  return within(list).getAllByRole('option').map((option) => option.textContent)
}

describe('WarehouseSelect search (GH #374)', () => {
  it('finds QIZIL for qızıl', async () => {
    expect(await matches('qızıl')).toEqual(['QIZIL ANBAR'])
  })

  it('finds İLKİN for ilkin', async () => {
    expect(await matches('ilkin')).toEqual(['İLKİN'])
  })

  it('finds QIZIL ANBAR for the words in any order', async () => {
    expect(await matches('anbar qızıl')).toEqual(['QIZIL ANBAR'])
  })
})

describe('adding a warehouse from the picker (GH #919)', () => {
  async function creating(permissions: string[]) {
    session.permissions = permissions
    wrap(<WarehouseSelect ariaLabel="Anbar" value="" label="" onChange={() => undefined} />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Anbar' }), { key: 'F4' })
    const window = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
    await within(window).findByText('İLKİN')
    return within(window).queryByRole('button', { name: 'Yarat' })
  }

  it('is not offered without inventory.write', async () => {
    expect(await creating(['inventory.read'])).toBeNull()
  })

  it('is offered with inventory.write', async () => {
    expect(await creating(['inventory.read', 'inventory.write'])).toBeTruthy()
  })
})

describe('the code in the quick create', () => {
  const RULE = 'GET /api/inventory/settings/warehouse-code'

  async function openCreate(onChange: (id: string, label: string) => void = () => undefined) {
    session.permissions = ['inventory.read', 'inventory.write']
    wrap(<WarehouseSelect ariaLabel="Anbar" value="" label="" onChange={onChange} />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Anbar' }), { key: 'F4' })
    const window = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))
    const name = await screen.findByRole('textbox', { name: new RegExp(`^${az['select.name']}`) })
    fireEvent.change(name, { target: { value: 'Gənclik' } })
    return name.closest('form') as HTMLFormElement
  }
  const codeOf = (form: HTMLFormElement) =>
    within(form).getByRole('textbox', { name: new RegExp(`^${az['select.code']}`) }) as HTMLInputElement

  it('may be left to the program', async () => {
    const api = stubApi({
      [RULE]: () => json(200, { enabled: true }),
      'POST /api/inventory/warehouses': () => json(201, { id: 'w-9', code: 'ANB-00001', name: 'Gənclik', isActive: true }),
    })
    const onChange = vi.fn()
    const form = await openCreate(onChange)
    expect(codeOf(form).placeholder).toBe(az['record.code.auto'])

    fireEvent.submit(form)

    await vi.waitFor(() => expect(onChange).toHaveBeenCalled())
    expect(onChange.mock.calls[0].slice(0, 2)).toEqual(['w-9', 'Gənclik'])
    expect(api.sent('POST', '/api/inventory/warehouses')[0].body).toMatchObject({ code: '', name: 'Gənclik' })
  })

  it('is required, with the reason, when the company’s rule is off', async () => {
    const api = stubApi({ [RULE]: () => json(200, { enabled: false }) })
    const form = await openCreate()
    await vi.waitFor(() => expect(codeOf(form).required).toBe(true))

    fireEvent.submit(form)

    await screen.findByText(az['record.refusal.numbering.code_series_disabled'])
    expect(api.sent('POST', '/api/inventory/warehouses')).toEqual([])
  })

  it('takes the server’s refusal of an empty code, in the app’s language and once', async () => {
    const api = stubApi({
      [RULE]: () => json(200, { enabled: true }),
      'POST /api/inventory/warehouses': () => json(422, { title: 'Codes are off', code: 'numbering.code_series_disabled' }),
    })
    const form = await openCreate()

    fireEvent.submit(form)

    await screen.findByText(az['record.refusal.numbering.code_series_disabled'], { exact: false })
    expect(codeOf(form).required).toBe(true)
    fireEvent.submit(form)
    await vi.waitFor(() => expect(codeOf(form).getAttribute('aria-invalid')).toBe('true'))
    expect(within(form).getAllByText(az['record.refusal.numbering.code_series_disabled'], { exact: false })).toHaveLength(1)
    expect(api.sent('POST', '/api/inventory/warehouses')).toHaveLength(1)
  })
})
