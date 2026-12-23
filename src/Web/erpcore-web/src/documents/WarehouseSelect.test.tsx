import { cleanup, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WarehouseSelect } from './WarehouseSelect'
import { wrap } from './testing'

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
