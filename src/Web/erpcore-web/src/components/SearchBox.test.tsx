import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { json } from '../documents/testing'
import { visibleNavigation } from '../navigation'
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
    { id: 'i-1', kind: 'invoice', number: 'INV/2026/000001', date: '2026-12-05', name: 'Demo Müştəri MMC', reference: null },
    { id: 'n-1', kind: 'credit_note', number: 'CN/2026/000002', date: '2026-12-06', name: null, reference: null },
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

const member = (...permissions: string[]) => ({ userId: 'u-1', email: 'leyla@example.az', tenantId: 't-a', permissions })

function renderBox(locale: 'en' | 'az' = 'en', user = member('*'), onOpen = vi.fn()) {
  render(
    <LocaleProvider initialLocale={locale} initialMessages={locale === 'en' ? en : { ...en, ...az }}>
      <SearchBox menu={visibleNavigation(user)} onOpen={onOpen} />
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

    type('z')
    type(' zq ')
    await options()

    expect(asked).toEqual(['zq'])
  })

  it('waits for a pause of 300 ms before it asks', async () => {
    vi.useFakeTimers()
    try {
      const asked = stubSearch()
      renderBox()

      type('zq')
      await act(() => vi.advanceTimersByTimeAsync(299))
      expect(asked).toEqual([])
      await act(() => vi.advanceTimersByTimeAsync(1))
      expect(asked).toEqual(['zq'])
    } finally {
      vi.useRealTimers()
    }
  })

  it('aborts the request still running when the text changes', async () => {
    const signals: AbortSignal[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn((_input: RequestInfo | URL, init?: RequestInit) => {
        signals.push(init!.signal!)
        return new Promise<Response>(() => undefined)
      }),
    )
    renderBox()

    type('zq1')
    await pause()
    expect(signals.map((signal) => signal.aborted)).toEqual([false])

    type('zq2')

    expect(signals.map((signal) => signal.aborted)).toEqual([true])
  })

  it('groups the hits by kind, with the number, date, code, tax id and buyer a user tells them apart by', async () => {
    stubSearch()
    renderBox()

    type('zq')
    await options()

    const names = screen.getAllByRole('group').map((group) => group.getAttribute('aria-labelledby'))
    expect(names.map((id) => document.getElementById(id ?? '')?.textContent)).toEqual([
      'Customers',
      'Suppliers',
      'Products',
      'Sales documents',
      'Returns',
    ])
    const within_ = (name: string) => within(screen.getByRole('group', { name })).getAllByRole('option').map((o) => o.textContent)
    expect(within_('Customers')).toEqual(['Demo Müştəri MMC1234567890', 'Delta RetailInactive'])
    expect(within_('Products')).toEqual(['Süd 1 LSUD-1'])
    expect(within_('Sales documents')).toEqual(['INV/2026/0000012026-12-05 · Demo Müştəri MMC'])
    expect(within_('Returns')).toEqual(['CN/2026/0000022026-12-06'])
  })

  it('leaves out a kind the caller may not read and a kind with no hit', async () => {
    stubSearch(() => json(200, { query: 'de', products: hits.products, documents: [] }))
    renderBox()

    type('zq')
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

    await waitFor(() => expect(screen.getByRole('status').textContent).toContain('Nothing found.'))
    expect(screen.queryAllByRole('option')).toEqual([])
  })

  it('says a lost connection in the language of the screen', async () => {
    stubSearch(() => Promise.reject(new TypeError('Failed to fetch')))
    renderBox('az')
    type('de')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(az['problem.noAnswer'])
    expect(alert.textContent).not.toContain('fetch')
  })

  it('shows a failed search and searches again on request', async () => {
    let calls = 0
    stubSearch(() => (++calls === 1 ? json(500, { title: 'Boom', code: 'search.failed' }) : json(200, hits)))
    renderBox()

    type('zq')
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

    type('zq1')
    await pause()
    type('zq2')
    await pause()
    answers.get('zq2')!(json(200, { query: 'zq2', products: hits.products }))
    await options()
    answers.get('zq1')!(json(200, hits))
    await pause()

    expect(screen.getAllByRole('option')).toHaveLength(1)

    type('zq3')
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

    type('zq')

    const [kept, marked] = await options()
    expect(marked.textContent).toContain('SUD-2 · Marked for deletion')
    expect(kept.textContent).not.toContain('Marked for deletion')
  })

  it('opens the record a click chooses, then closes and empties the box', async () => {
    stubSearch()
    const onOpen = renderBox()

    type('zq')
    await options()
    fireEvent.click(screen.getByRole('option', { name: /INV\/2026\/000001/ }))

    expect(onOpen).toHaveBeenCalledExactlyOnceWith('sales', 'sales.documents', 'i-1')
    expect(box()).toHaveProperty('value', '')
    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it.each([
    [/Demo Müştəri MMC1234567890/, ['sales', 'sales.customers', 'c-1']],
    [/Dənizkənarı/, ['purchases', 'purchases.suppliers', 's-1']],
    [/Süd 1 L/, ['warehouse', 'warehouse.products', 'p-1']],
    [/CN\/2026/, ['sales', 'sales.returns', 'n-1']],
  ])('opens the screen of the record %s', async (name, target) => {
    stubSearch()
    const onOpen = renderBox()

    type('zq')
    await options()
    fireEvent.click(screen.getByRole('option', { name }))

    expect(onOpen).toHaveBeenCalledExactlyOnceWith(...target)
  })

  it('moves through the hits with the arrows, wrapping, and opens the active one with Enter', async () => {
    stubSearch()
    const onOpen = renderBox()

    type('zq')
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

    expect(onOpen).toHaveBeenCalledExactlyOnceWith('purchases', 'purchases.suppliers', 's-1')
  })

  it('closes on Escape, empties on a second Escape, and comes back on ArrowDown', async () => {
    stubSearch()
    renderBox()

    type('zq')
    await options()
    press('Escape')
    expect(screen.queryByRole('listbox')).toBeNull()
    expect(box()).toHaveProperty('value', 'zq')

    press('ArrowDown')
    expect(await options()).toHaveLength(6)

    press('Escape')
    press('Escape')
    expect(box()).toHaveProperty('value', '')
  })

  it('closes when the focus leaves it', async () => {
    stubSearch()
    renderBox()

    type('zq')
    await options()
    fireEvent.blur(box(), { relatedTarget: document.body })

    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it('holds no more text than the server searches', () => {
    stubSearch()
    renderBox()

    expect(box()).toHaveProperty('maxLength', 100)
  })

  it('names no keyboard shortcut on a phone (ERPCO-1026)', () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    stubSearch()
    renderBox('az')

    expect(box().getAttribute('placeholder')).toBe('Hər yerdə axtar')
  })

  it('speaks Azerbaijani, and passes axe with hits on screen', async () => {
    stubSearch()
    renderBox('az')

    type('zq')
    await options()

    expect(box().getAttribute('placeholder')).toBe('Hər yerdə axtar (Ctrl+F)')
    expect(screen.getByRole('combobox', { name: 'Axtarış' })).toBeTruthy()
    expect(screen.getByRole('group', { name: 'Müştərilər' })).toBeTruthy()
    expect(screen.getByRole('group', { name: 'Satış sənədləri' })).toBeTruthy()
    expect((await axe.run(document.body, { rules: { region: { enabled: false } } })).violations).toEqual([])
  })
})

describe('SearchBox: menu places and every document', () => {
  const nothing = () => json(200, { query: 'x', documents: [] })
  const titles = async () => (await options()).map((option) => option.textContent)

  it.each(['sifaris', 'SİFARİŞ', 'musteri sifaris'])('offers the menu place for "%s" without waiting for the server', async (typed) => {
    stubSearch(() => new Promise<Response>(() => undefined))
    const onOpen = renderBox('az')

    type(typed)

    expect(await titles()).toContain('Satış > Müştəri sifarişləri')
    fireEvent.click(screen.getByRole('option', { name: 'Satış > Müştəri sifarişləri' }))
    expect(onOpen).toHaveBeenCalledExactlyOnceWith('sales', 'sales.orders', undefined)
  })

  it('reads ö, ə and ş as plain letters', async () => {
    stubSearch(nothing)
    renderBox('az')

    type('odenis')

    expect(await titles()).toContain('Pul vəsaitləri > Təchizatçılara ödənişlər')
  })

  it('offers one place for a screen that stands in several sections', async () => {
    stubSearch(nothing)
    renderBox()

    type('products')

    expect((await titles()).filter((title) => title?.endsWith('> Products'))).toEqual(['Sales > Products'])
  })

  it('leads to the delivery under Warehouse, and under Purchases when the section is typed (ERPCO-1039)', async () => {
    stubSearch(nothing)
    renderBox('az')

    type('mədaxil')
    expect(await titles()).toContain('Anbar > Mədaxil')
    expect(await titles()).not.toContain('Alış > Mədaxil')

    type('alış mədaxil')
    expect(await titles()).toEqual(['Alış > Mədaxil'])
  })

  it('offers neither a menu place nor a record of a screen the member does not see', async () => {
    stubSearch(() =>
      json(200, {
        query: 'orders',
        documents: [
          { id: 'o-1', kind: 'order', number: 'SO/1', date: '2026-12-05', name: null, reference: null },
          { id: 'd-1', kind: 'price_document', number: 'PR/1', date: '2026-12-05', name: null, reference: null },
        ],
        more: ['price_document'],
      }),
    )
    renderBox('en', member('sales.read', 'catalog.read'))

    type('orders')
    await screen.findByRole('option', { name: /SO\/1/ })

    expect(screen.queryByRole('option', { name: /PR\/1/ })).toBeNull()
    expect(screen.queryByRole('group', { name: 'Price setting' })).toBeNull()
    type('tills')
    await pause()
    expect(screen.queryByRole('option', { name: /Tills/ })).toBeNull()
  })

  it('ends a kind that holds more with "all in the list", which opens the list afresh', async () => {
    stubSearch(() =>
      json(200, {
        query: 'zq',
        documents: [{ id: 'o-1', kind: 'order', number: null, date: '2026-12-05', name: 'Demo', reference: null }],
        more: ['order'],
      }),
    )
    const onOpen = renderBox()

    type('zq')

    expect(await titles()).toEqual(['Draft2026-12-05 · Demo', 'All in the list'])
    expect(screen.getByRole('status').textContent).toBe('1 result')
    fireEvent.click(screen.getByRole('option', { name: 'All in the list' }))
    expect(onOpen).toHaveBeenCalledExactlyOnceWith('sales', 'sales.orders', '')
  })

  it.each([
    ['supplier_payment', 'cash.supplierPayments'],
    ['expense', 'cash.expenses'],
    ['money_transfer', 'cash.tills'],
    ['owner_money', 'cash.tills'],
  ])('opens the list of a %s at its date', async (kind, itemId) => {
    stubSearch(() =>
      json(200, { query: 'zq', documents: [{ id: 'm-1', kind, number: 'M/1', date: '2026-12-07', name: null, reference: null }] }),
    )
    const onOpen = renderBox()

    type('zq')
    fireEvent.click(await screen.findByRole('option', { name: /M\/1/ }))

    expect(onOpen).toHaveBeenCalledExactlyOnceWith('cash', itemId, '2026-12-07')
  })

  it('asks for a second letter after one, and does not say that nothing was found', async () => {
    stubSearch(nothing)
    renderBox('en', member('sales.read'))

    type('k')

    await waitFor(() =>
      expect(screen.getByRole('status').textContent).toBe('Type at least two characters to search menu items and documents.'),
    )
  })

  it('says after an empty search what this member can search, and nothing they cannot open', async () => {
    stubSearch(nothing)
    renderBox('en', member('sales.read'))

    type('zq')

    await waitFor(() =>
      expect(screen.getByRole('status').textContent).toBe(
        'Nothing found. You can search menu items and: Customer orders, Sales documents, Returns.',
      ),
    )
  })
})
