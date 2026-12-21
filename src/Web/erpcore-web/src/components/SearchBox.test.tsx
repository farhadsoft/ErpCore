import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { json } from '../documents/testing'
import { SearchBox } from './SearchBox'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const party = (id: string, name: string, patch: object = {}) => ({ id, name, taxId: '1234567890', isActive: true, ...patch })

const hits = {
  query: 'de',
  customers: [party('c-1', 'Demo Müştəri MMC'), party('c-2', 'Delta Retail', { taxId: null, isActive: false })],
  suppliers: [party('s-1', 'Dənizkənarı Təchizat')],
  products: [{ id: 'p-1', code: 'SUD-1', name: 'Süd 1 L', isActive: true }],
  documents: [
    { id: 'i-1', kind: 'invoice', number: 'INV/2026/000001', issueDate: '2026-12-05', customerId: 'c-1', buyerName: 'Demo Müştəri MMC' },
    { id: 'n-1', kind: 'credit_note', number: 'CN/2026/000002', issueDate: '2026-12-06', customerId: 'c-1', buyerName: null },
  ],
}

/** Every request's `q`, answered by `answer`. */
function stubSearch(answer: (q: string) => Response | Promise<Response> = () => json(200, hits)) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), window.location.origin)
      expect(url.pathname).toBe('/api/search')
      const q = url.searchParams.get('q') ?? ''
      asked.push(q)
      return answer(q)
    }),
  )
  return asked
}

function renderBox(locale: 'en' | 'az' = 'en', onOpen = vi.fn()) {
  render(
    <LocaleProvider initialLocale={locale} initialMessages={locale === 'en' ? en : { ...en, ...az }}>
      <SearchBox onOpen={onOpen} />
    </LocaleProvider>,
  )
  return onOpen
}

const box = () => screen.getByRole('combobox')
const type = (value: string) => fireEvent.change(box(), { target: { value } })
const options = () => screen.findAllByRole('option')
const press = (key: string) => fireEvent.keyDown(box(), { key })
const activeText = () => document.getElementById(box().getAttribute('aria-activedescendant') ?? '')?.textContent ?? null
const pause = () => act(() => new Promise<void>((resolve) => setTimeout(resolve, 400)))

describe('SearchBox', () => {
  it('asks nothing and shows nothing for an empty or blank text', async () => {
    const asked = stubSearch()
    renderBox()

    fireEvent.focus(box())
    type('   ')
    await pause()

    expect(asked).toEqual([])
    expect(box().getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it('asks once for the trimmed text after typing stops, not once per letter', async () => {
    const asked = stubSearch()
    renderBox()

    type('d')
    type(' de ')
    await options()

    expect(asked).toEqual(['de'])
  })

  it('groups the hits by kind, with the number, date, code, tax id and buyer a user tells them apart by', async () => {
    stubSearch()
    renderBox()

    type('de')
    await options()

    const names = screen.getAllByRole('group').map((group) => group.getAttribute('aria-labelledby'))
    expect(names.map((id) => document.getElementById(id ?? '')?.textContent)).toEqual([
      'Customers',
      'Suppliers',
      'Products',
      'Documents',
    ])
    const within_ = (name: string) => within(screen.getByRole('group', { name })).getAllByRole('option').map((o) => o.textContent)
    expect(within_('Customers')).toEqual(['Demo Müştəri MMC1234567890', 'Delta RetailInactive'])
    expect(within_('Products')).toEqual(['Süd 1 LSUD-1'])
    expect(within_('Documents')).toEqual([
      'INV/2026/000001Invoice · 2026-12-05 · Demo Müştəri MMC',
      'CN/2026/000002Credit note · 2026-12-06',
    ])
  })

  it('leaves out a kind the caller may not read and a kind with no hit', async () => {
    stubSearch(() => json(200, { query: 'de', products: hits.products, documents: [] }))
    renderBox()

    type('de')
    await options()

    expect(screen.getAllByRole('group')).toHaveLength(1)
    expect(screen.getByRole('group', { name: 'Products' })).toBeTruthy()
  })

  it('says it is searching, then that nothing was found', async () => {
    let answer: (response: Response) => void = () => undefined
    stubSearch(() => new Promise<Response>((resolve) => (answer = resolve)))
    renderBox()

    type('zzz')
    expect(screen.getByRole('status').textContent).toBe('Searching…')
    await pause()
    answer(json(200, { query: 'zzz', customers: [] }))

    await waitFor(() => expect(screen.getByRole('status').textContent).toBe('Nothing found.'))
    expect(screen.queryAllByRole('option')).toEqual([])
  })

  it('shows a failed search and searches again on request', async () => {
    let calls = 0
    stubSearch(() => (++calls === 1 ? json(500, { title: 'Boom', code: 'search.failed' }) : json(200, hits)))
    renderBox()

    type('de')
    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('The search failed: Boom')

    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await options()).toHaveLength(6)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('never shows the hits of an earlier text under a newer one', async () => {
    const answers = new Map<string, (response: Response) => void>()
    stubSearch((q) => new Promise<Response>((resolve) => answers.set(q, resolve)))
    renderBox()

    type('old')
    await pause()
    type('new')
    await pause()
    answers.get('new')!(json(200, { query: 'new', products: hits.products }))
    await options()
    answers.get('old')!(json(200, hits))
    await pause()

    expect(screen.getAllByRole('option')).toHaveLength(1)

    type('newer')
    expect(screen.queryAllByRole('option')).toEqual([])
  })

  it('labels a product marked for deletion, and only that one', async () => {
    stubSearch(() =>
      json(200, {
        query: 'su',
        products: [
          { id: 'p-1', code: 'SUD-1', name: 'Süd 1 L', isActive: true, markedForDeletion: false },
          { id: 'p-2', code: 'SUD-2', name: 'Süd 2 L', isActive: true, markedForDeletion: true },
        ],
      }),
    )
    renderBox()

    type('su')

    const [kept, marked] = await options()
    expect(marked.textContent).toContain('SUD-2 · Marked for deletion')
    expect(kept.textContent).not.toContain('Marked for deletion')
  })

  it('opens the record a click chooses, then closes and empties the box', async () => {
    stubSearch()
    const onOpen = renderBox()

    type('de')
    await options()
    fireEvent.click(screen.getByRole('option', { name: /INV\/2026\/000001/ }))

    expect(onOpen).toHaveBeenCalledExactlyOnceWith({ kind: 'invoice', id: 'i-1' })
    expect(box()).toHaveProperty('value', '')
    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it.each([
    [/Demo Müştəri MMC1234567890/, { kind: 'customer', id: 'c-1' }],
    [/Dənizkənarı/, { kind: 'supplier', id: 's-1' }],
    [/Süd 1 L/, { kind: 'product', id: 'p-1' }],
    [/CN\/2026/, { kind: 'credit_note', id: 'n-1' }],
  ])('names the kind and id of the record %s', async (name, target) => {
    stubSearch()
    const onOpen = renderBox()

    type('de')
    await options()
    fireEvent.click(screen.getByRole('option', { name }))

    expect(onOpen).toHaveBeenCalledExactlyOnceWith(target)
  })

  it('moves through the hits with the arrows, wrapping, and opens the active one with Enter', async () => {
    stubSearch()
    const onOpen = renderBox()

    type('de')
    await options()
    press('Enter')
    expect(onOpen).not.toHaveBeenCalled()

    press('ArrowDown')
    expect(activeText()).toContain('Demo Müştəri MMC')
    expect(screen.getAllByRole('option')[0].getAttribute('aria-selected')).toBe('true')
    press('ArrowUp')
    expect(activeText()).toContain('CN/2026/000002')
    press('ArrowDown')
    press('ArrowDown')
    press('ArrowDown')
    expect(activeText()).toContain('Dənizkənarı')
    press('Enter')

    expect(onOpen).toHaveBeenCalledExactlyOnceWith({ kind: 'supplier', id: 's-1' })
  })

  it('closes on Escape, empties on a second Escape, and comes back on ArrowDown', async () => {
    stubSearch()
    renderBox()

    type('de')
    await options()
    press('Escape')
    expect(screen.queryByRole('listbox')).toBeNull()
    expect(box()).toHaveProperty('value', 'de')

    press('ArrowDown')
    expect(await options()).toHaveLength(6)

    press('Escape')
    press('Escape')
    expect(box()).toHaveProperty('value', '')
  })

  it('closes when the focus leaves it', async () => {
    stubSearch()
    renderBox()

    type('de')
    await options()
    fireEvent.blur(box(), { relatedTarget: document.body })

    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it('holds no more text than the server searches', () => {
    stubSearch()
    renderBox()

    expect(box()).toHaveProperty('maxLength', 100)
  })

  it('speaks Azerbaijani, and passes axe with hits on screen', async () => {
    stubSearch()
    renderBox('az')

    type('de')
    await options()

    expect(box().getAttribute('placeholder')).toBe('Hər yerdə axtar (Ctrl+F)')
    expect(screen.getByRole('combobox', { name: 'Axtarış' })).toBeTruthy()
    expect(screen.getByRole('group', { name: 'Müştərilər' })).toBeTruthy()
    expect(screen.getByRole('group', { name: 'Sənədlər' })).toBeTruthy()
    expect((await axe.run(document.body, { rules: { region: { enabled: false } } })).violations).toEqual([])
  })
})
