import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { InventoryTab } from './InventoryTab'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** The warehouse settings, holding `held`; a save is answered by `refusal` when there is one. */
function serve(held: { allowNegativeStock: boolean; useCharacteristics?: boolean }, refusal?: object) {
  const saved: unknown[] = []
  let settings = held
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string, init: RequestInit = {}) => {
      if (input.split('?')[0] !== '/api/inventory/settings') return json([])
      if ((init.method ?? 'GET') === 'GET') return json(settings)
      const body = JSON.parse(String(init.body)) as typeof held
      saved.push(body)
      if (refusal) return json({ title: 'Refused', ...refusal }, 409)
      settings = { ...settings, ...body }
      return json(settings)
    }),
  )
  return saved
}

const open = () =>
  render(
    <LocaleProvider initialLocale="en" initialMessages={en}>
      <InventoryTab />
    </LocaleProvider>,
  )

const series = () => screen.findByRole('checkbox', { name: en['settings.inventory.series'] }) as Promise<HTMLInputElement>
const negative = () => screen.getByRole('checkbox', { name: en['settings.inventory.allowNegativeStock'] })
const save = () => fireEvent.click(screen.getByRole('button', { name: en['settings.save'] }))
const failure = async () => (await screen.findByRole('alert')).textContent

describe('the company switch for stock by series', () => {
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('is switched on and saved', async () => {
    const saved = serve({ allowNegativeStock: false, useCharacteristics: false })
    open()
    const box = await series()
    expect(box.checked).toBe(false)
    expect(screen.getByRole('heading', { name: en['settings.inventory.series.title'] })).toBeTruthy()
    fireEvent.click(box)
    save()
    await screen.findByText(en['settings.saved'])
    expect(saved).toEqual([{ allowNegativeStock: false, useCharacteristics: true }])
    expect((await series()).checked).toBe(true)
  })

  it('is left out of a save that does not change it, so another manager\'s choice is not put back', async () => {
    const saved = serve({ allowNegativeStock: false, useCharacteristics: true })
    open()
    await series()
    fireEvent.click(negative())
    save()
    await screen.findByText(en['settings.saved'])
    expect(saved).toEqual([{ allowNegativeStock: true }])
  })

  it('says how many products still have stock in series when switching off is refused', async () => {
    serve({ allowNegativeStock: false, useCharacteristics: true }, { code: 'inventory.characteristics_in_stock', products: 3 })
    open()
    fireEvent.click(await series())
    save()
    expect(await failure()).toBe('Stock by series was not switched off: there is stock in series (products: 3). That stock has to be zero first.')
    // What was chosen stays on screen, unsaved, until it is discarded.
    expect((await series()).checked).toBe(false)
    fireEvent.click(screen.getByRole('button', { name: en['settings.discard'] }))
    await waitFor(async () => expect((await series()).checked).toBe(true))
  })

  it('names the unfinished orders that keep it on', async () => {
    serve({ allowNegativeStock: false, useCharacteristics: true }, { code: 'inventory.characteristics_on_orders', orders: ['SO-3', 'SO-4'] })
    open()
    fireEvent.click(await series())
    save()
    expect(await failure()).toBe('Stock by series was not switched off: unfinished orders name a series (SO-3, SO-4). Finish or change them first.')
  })

  it('words any other refusal as before', async () => {
    serve({ allowNegativeStock: false, useCharacteristics: false }, { code: 'inventory.other' })
    open()
    fireEvent.click(await series())
    save()
    expect(await failure()).toBe('Not saved: Refused (inventory.other)')
  })

  it('is not offered by a server that does not have it', async () => {
    serve({ allowNegativeStock: false })
    open()
    await screen.findByRole('checkbox', { name: en['settings.inventory.allowNegativeStock'] })
    expect(screen.queryByRole('checkbox', { name: en['settings.inventory.series'] })).toBeNull()
  })
})
