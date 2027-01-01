import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, stubApi, wrap } from '../documents/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { WarehouseForm } from './WarehouseForm'

/* The warehouse card behaves like the other catalog cards (GH #831). */

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['inventory.read', 'inventory.write'] } }),
}))

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  localStorage.clear()
  vi.unstubAllGlobals()
})

const stored = { id: 'w-1', code: 'MAIN', name: 'Əsas anbar', kind: 'warehouse', isActive: true, version: 1 }
const PUT = 'PUT /api/inventory/warehouses/w-1'

function open(initial: object | null = stored, put = () => json(200, stored)) {
  const api = stubApi({ [PUT]: put, 'GET /api/inventory/settings/warehouse-code': () => json(200, { enabled: true }) })
  const onClose = vi.fn()
  wrap(<WarehouseForm initial={initial as never} onClose={onClose} />)
  return { api, onClose }
}

const name = () => screen.getByRole<HTMLInputElement>('textbox', { name: `${az['journal.column.name']} *` })
const active = () => screen.getByRole<HTMLInputElement>('checkbox', { name: az['warehouse.active'] })
const button = (label: string) => screen.getByRole('button', { name: label })
const key = (init: KeyboardEventInit) => fireEvent.keyDown(document.body, init)

describe('the warehouse card', () => {
  it('is titled by the warehouse’s name, not by its code or what is being typed', () => {
    open()
    expect(screen.getByRole('heading', { level: 2 }).textContent).toBe('Əsas anbar')
    fireEvent.change(name(), { target: { value: 'Başqa ad' } })
    expect(screen.getByRole('heading', { level: 2 }).textContent).toBe('Əsas anbar')
    expect(screen.getByText(az['form.unsaved'])).toBeTruthy()
  })

  it('has the catalog cards’ buttons and no way back to the journal of its own', () => {
    open()
    expect(button(az['product.saveClose'])).toBeTruthy()
    expect(button(az['record.save'])).toBeTruthy()
    expect(button(az['product.close'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['form.back'] })).toBeNull()
  })

  it('starts a new warehouse in its name box, and leaves an opened one unfocused (ERPCO-1040)', () => {
    open(null)
    expect(document.activeElement).toBe(name())
    cleanup()

    open()
    expect(document.activeElement).toBe(document.body)
  })

  it('closes on Esc, and asks first when something was typed', () => {
    const { onClose } = open()
    key({ key: 'Escape' })
    expect(onClose).toHaveBeenCalledTimes(1)

    fireEvent.change(name(), { target: { value: 'Başqa ad' } })
    key({ key: 'Escape' })
    expect(screen.getByRole('alertdialog', { name: az['form.leave.confirm'] })).toBeTruthy()
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it.each([
    ['Ctrl+Enter', () => key({ key: 'Enter', ctrlKey: true })],
    ['the "save and close" button', () => fireEvent.click(button(az['product.saveClose']))],
  ])('saves and closes on %s', async (_, press) => {
    const { api, onClose } = open()
    fireEvent.change(name(), { target: { value: 'Başqa ad' } })
    press()
    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1))
    expect(api.sent('PUT', '/api/inventory/warehouses/w-1')).toHaveLength(1)
  })

  it('stays open after "save"', async () => {
    const { onClose } = open()
    fireEvent.click(button(az['record.save']))
    await screen.findByText(az['form.saved'])
    expect(onClose).not.toHaveBeenCalled()
  })

  it('marks what is required and, on an empty save, says so on each field', () => {
    const { api, onClose } = open({ ...stored, code: '', name: '' })
    fireEvent.click(button(az['record.save']))

    const alert = screen.getByRole('alert')
    expect(alert.textContent).toContain(`${az['journal.column.name']}: ${az['validation.required']}`)
    expect(alert.textContent).toContain(`${az['journal.column.code']}: ${az['validation.required']}`)
    expect(name().getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(name())
    expect(api.sent('PUT', '/api/inventory/warehouses/w-1')).toEqual([])
    expect(onClose).not.toHaveBeenCalled()
  })

  it('keeps the red mark on a box the server refused and you then emptied', async () => {
    open(stored, () => json(400, { code: 'inventory.warehouse_invalid', errors: { '/name': ['taken'] } }))
    fireEvent.click(button(az['record.save']))
    await screen.findByText(az['warehouse.fault.name'])
    fireEvent.change(name(), { target: { value: '' } })
    key({ key: 's', code: 'KeyS', ctrlKey: true })

    expect(screen.getByRole('alert').textContent).toContain(`${az['journal.column.name']}: ${az['validation.required']}`)
    expect(name().getAttribute('aria-invalid')).toBe('true')
    expect(name().getAttribute('aria-describedby')).toBeTruthy()
  })

  it('reads "active" when ticked, and writes it that way round', async () => {
    const { api } = open()
    expect(active().checked).toBe(true)
    fireEvent.click(active())
    fireEvent.click(button(az['record.save']))
    await screen.findByText(az['form.saved'])
    expect(api.sent('PUT', '/api/inventory/warehouses/w-1')[0].body).toMatchObject({ isActive: false })
  })
})
