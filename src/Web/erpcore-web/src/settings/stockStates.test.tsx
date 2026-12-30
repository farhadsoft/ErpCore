import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import type { Locale } from '../i18n/locale'
import type { StockState } from '../inventory/api'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { InventoryTab } from './InventoryTab'

/* The goods states list (plan 58 S1), against a stand-in for the server's routes. */

type Call = { method: string; path: string; body: unknown }

let states: StockState[]
let calls: Call[]
let statesStatus: number
let settingsStatus: number
let refusal: { status: number; title: string; code: string } | null

const state = (id: string, name: string, extra: Partial<StockState> = {}): StockState => ({
  id,
  name,
  canBeSold: true,
  isActive: true,
  isNew: false,
  ...extra,
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function answer(method: string, path: string, body: unknown): Response {
  if (path === '/api/inventory/settings') {
    return settingsStatus === 200 ? json({ allowNegativeStock: false }) : json({ title: 'Forbidden' }, settingsStatus)
  }
  if (method === 'GET' && path === '/api/inventory/states') {
    return statesStatus === 200 ? json(states) : json({ title: 'Not Found' }, statesStatus)
  }
  if (refusal) return json({ title: refusal.title, code: refusal.code }, refusal.status)
  if (method === 'POST' && path === '/api/inventory/states') {
    const made = state(`id-${states.length}`, '', body as Partial<StockState>)
    states = [...states, made]
    return json(made, 201)
  }
  const id = path.split('/').pop()!
  states = states.map((old) => (old.id === id ? { ...old, ...(body as Partial<StockState>) } : old))
  return json(states.find((old) => old.id === id))
}

beforeEach(() => {
  states = [
    state('id-new', 'New', { isNew: true }),
    state('id-defective', 'Defective'),
    state('id-old', 'Returned', { canBeSold: false, isActive: false }),
  ]
  calls = []
  statesStatus = 200
  settingsStatus = 200
  refusal = null
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string, init: RequestInit = {}) => {
      const method = init.method ?? 'GET'
      const path = input.split('?')[0]
      const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : undefined
      calls.push({ method, path, body })
      return answer(method, path, body)
    }),
  )
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = (locale: Locale = 'en', messages: typeof en = en) =>
  render(
    <LocaleProvider initialLocale={locale} initialMessages={messages}>
      <InventoryTab />
    </LocaleProvider>,
  )
const row = async (name: string) => (await screen.findByText(name, { selector: 'td, td button' })).closest('tr')!
const dialog = () => within(screen.getByRole('dialog'))
const writes = () => calls.filter((call) => call.method !== 'GET')
const box = (name: string) => dialog().getByRole<HTMLInputElement>('checkbox', { name })
const name = () => dialog().getByRole<HTMLInputElement>('textbox', { name: 'Name' })

describe('Goods states', () => {
  it('lists each state with whether it may be sold, and offers no change of New', async () => {
    open()

    const builtIn = (await screen.findByText('Built in')).closest('tr')!
    expect(within(builtIn).queryByRole('button')).toBeNull()
    expect(builtIn.textContent).toBe('New Built inYes')

    const returned = await row('Returned')
    expect(returned.className).toBe('inactive')
    expect(returned.textContent).toBe('ReturnedInactiveNo')
    expect(within(await row('Defective')).getByRole('button', { name: 'Defective' })).toBeTruthy()
  })

  it('words New in the app language, whatever name the server holds', async () => {
    open('az', az)

    const builtIn = (await screen.findByText('Standart')).closest('tr')!
    expect(builtIn.textContent).toBe('Yeni StandartBəli')
  })

  it('adds a state, sellable and in use unless said otherwise, and reads the list again', async () => {
    open()
    fireEvent.click(await screen.findByRole('button', { name: '+ Add state' }))
    expect(box('May be sold').checked).toBe(true)
    expect(dialog().queryByRole('checkbox', { name: 'Inactive' })).toBeNull()
    fireEvent.change(name(), { target: { value: '  Display piece ' } })
    fireEvent.click(dialog().getByRole('button', { name: 'Save' }))

    expect(await row('Display piece')).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(writes()).toEqual([
      { method: 'POST', path: '/api/inventory/states', body: { name: 'Display piece', canBeSold: true, isActive: true } },
    ])
  })

  it('renames a state, stops its sale and makes it inactive', async () => {
    open()
    fireEvent.click(await screen.findByRole('button', { name: 'Defective' }))
    expect(name().value).toBe('Defective')
    fireEvent.change(name(), { target: { value: 'Damaged' } })
    fireEvent.click(box('May be sold'))
    fireEvent.click(box('Inactive'))
    fireEvent.click(dialog().getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect((await row('Damaged')).textContent).toBe('DamagedInactiveNo')
    expect(writes()).toEqual([
      { method: 'PUT', path: '/api/inventory/states/id-defective', body: { name: 'Damaged', canBeSold: false, isActive: false } },
    ])
  })

  it('brings an inactive state back', async () => {
    open()
    fireEvent.click(await screen.findByRole('button', { name: 'Returned' }))
    expect(box('Inactive').checked).toBe(true)
    fireEvent.click(box('Inactive'))
    fireEvent.click(dialog().getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(writes()[0].body).toEqual({ name: 'Returned', canBeSold: false, isActive: true })
  })

  it('keeps the dialog and the typed name when the server refuses', async () => {
    refusal = { status: 409, title: 'Another state already has the name Defective.', code: 'inventory.state_name_taken' }
    open()
    fireEvent.click(await screen.findByRole('button', { name: '+ Add state' }))
    fireEvent.change(name(), { target: { value: 'Defective' } })
    fireEvent.click(dialog().getByRole('button', { name: 'Save' }))

    expect((await dialog().findByRole('alert')).textContent).toBe(
      `The state was not saved: ${(en as Record<string, string>)['refusal.inventory.state_name_taken']}`,
    )
    expect(name().value).toBe('Defective')
  })

  it.each([
    ['inventory.state_name_taken', 409],
    ['inventory.state_new_fixed', 409],
    ['inventory.state_stale', 409],
    ['inventory.state_not_found', 404],
    ['inventory.state_invalid', 400],
    ['inventory.state_in_use', 409],
  ])('words the refusal %s in the app language, not in the server English', async (code, status) => {
    refusal = { status, title: 'Server English.', code }
    open('az', az)
    fireEvent.click(await screen.findByRole('button', { name: az['settings.inventory.states.add'] }))
    fireEvent.change(dialog().getByRole('textbox'), { target: { value: 'Yeni' } })
    fireEvent.click(dialog().getByRole('button', { name: az['record.save'] }))

    const said = (await dialog().findByRole('alert')).textContent
    expect(said).toContain((az as Record<string, string>)[`refusal.${code}`])
    expect(said).not.toContain('Server English.')
  })

  it('takes a name of spaces only as no name and sends nothing', async () => {
    open()
    fireEvent.click(await screen.findByRole('button', { name: '+ Add state' }))
    fireEvent.change(name(), { target: { value: '   ' } })
    fireEvent.click(dialog().getByRole('button', { name: 'Save' }))

    expect(dialog().getByRole('alert').textContent).toBe('Not saved. Name: is required')
    expect(writes()).toEqual([])
  })

  it('words a refused read of the list in the app language', async () => {
    statesStatus = 403
    open('az', az)
    const said = (await screen.findByRole('alert')).textContent
    expect(said).toContain(az['inventory.forbidden'])
    expect(said).not.toContain('Not Found')
  })

  it('says the list did not load and reads it again on Retry', async () => {
    statesStatus = 404
    open()
    expect((await screen.findByRole('alert')).textContent).toBe('The list of states could not be loaded: Not Found')
    expect(screen.queryByRole('button', { name: '+ Add state' })).toBeNull()

    statesStatus = 200
    fireEvent.click(screen.getByRole('button', { name: en['journal.retry'] }))
    expect(await row('Defective')).toBeTruthy()
  })

  it('shows no list and asks for none without the right to manage the warehouse settings', async () => {
    settingsStatus = 403
    open()

    await screen.findByRole('alert')
    expect(screen.queryByText('Goods states')).toBeNull()
    expect(calls.map((call) => call.path)).toEqual(['/api/inventory/settings'])
  })
})
