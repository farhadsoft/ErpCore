import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, onTestFinished, vi } from 'vitest'
import { StatusBar } from '../../components/StatusBar'
import { WindowContext } from '../../components/windowContext'
import { InWindows } from '../../documents/testingWindows'
import az from '../../locales/az.json'
import { resetUnsavedChanges } from '../../unsaved'
import type { PriceDocument, PriceDocumentStatus } from './api'
import { PriceSetting } from './PriceSetting'
import { PriceSettingForm } from './PriceSettingForm'

// A query by role walks the whole accessibility tree, which takes several times as long on a machine busy with other work.
vi.setConfig({ testTimeout: 20_000 })

const ADMIN = ['catalog.read', 'catalog.write', 'catalog.prices.post']
const permissions = { current: ADMIN }

vi.mock('../../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-1', permissions: permissions.current } }),
}))
vi.mock('../../documents/ReferenceSelect', async () => await import('../../documents/testingSelect'))

const TODAY = '2026-12-24'
const LISTS = [
  { id: 'retail', name: 'Satış', isDefault: true, currency: 'AZN' },
  { id: 'trade', name: 'Topdan', isDefault: false, currency: 'AZN' },
]

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const found = (productId: string, name: string, extra: object = {}) => ({
  productId,
  code: productId,
  name,
  unitCode: 'PCS',
  prices: [{ priceListId: 'retail', unitPrice: '10' }],
  ...extra,
})

const document = (status: PriceDocumentStatus, extra: Partial<PriceDocument> = {}): PriceDocument => ({
  id: 'd-1',
  number: status === 'draft' ? null : 'PRS/2026/0001',
  documentDate: TODAY,
  status,
  comment: null,
  zeroPricesOff: true,
  createdBy: 'u-1',
  version: 1,
  lists: [{ priceListId: 'retail', name: 'Satış', position: 0 }],
  lines: [{ productId: 'p-1', code: 'p-1', name: 'Süd 1 L', unitCode: 'PCS', cells: [{ priceListId: 'retail', newUnitPrice: '12' }] }],
  ...extra,
})

const NOTHING_ODD = { faults: [], belowCost: [], wholesaleAboveSale: [] }

type Sent = { method: string; path: string; search: URLSearchParams; body: unknown }

/** The routes the screen reads and writes; `answer` takes over a request the case is about. */
function stubServer(answer?: (sent: Sent) => Response | Promise<Response> | undefined, stored?: PriceDocument) {
  const sent: Sent[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const request = {
        method: init?.method ?? 'GET',
        path: url.pathname,
        search: url.searchParams,
        body: init?.body ? (JSON.parse(String(init.body)) as unknown) : null,
      }
      sent.push(request)
      const own = await answer?.(request)
      if (own) return own
      const { path, method } = request
      if (path === '/api/identity/company/calendar') return json({ today: TODAY })
      if (path === '/api/identity/members') return json([{ userId: 'u-1', email: 'a@example.com' }])
      if (path === '/api/catalog/price-lists') return json(LISTS)
      if (path === '/api/catalog/price-settings') return json({ allowPastDates: false })
      if (path === '/api/catalog/price-setting/current-prices') return json({ products: [found('p-1', 'Süd 1 L')] })
      if (path === '/api/catalog/price-setting/fill') return json({ products: [found('p-1', 'Süd 1 L'), found('p-2', 'Çörək')] })
      if (path === '/api/catalog/product-groups') return json([{ id: 'g-1', name: 'Ərzaq', parentId: null }])
      if (path.endsWith('/post')) return json(document('posted'))
      if (path.endsWith('/unpost')) return json(document('unposted'))
      if (path.endsWith('/check')) return json(NOTHING_ODD)
      if (path.startsWith('/api/catalog/price-setting/documents')) {
        if (method === 'GET' && path.endsWith('/documents')) {
          return json(
            stored
              ? [{ id: stored.id, number: stored.number, documentDate: stored.documentDate, status: stored.status, comment: null, createdBy: 'u-1', listCount: 1, productCount: 1 }]
              : [],
          )
        }
        return json(stored ?? document('draft'), method === 'POST' ? 201 : 200)
      }
      return json({}, 404)
    }),
  )
  return sent
}

/** The journal, with the windows of its documents; `id` starts with one document's window already open. */
function show(id?: string) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={id ? { type: 'priceDocument', id } : undefined}>
        <PriceSetting />
      </InWindows>
    </IntlProvider>,
  )
}

/** The form of one document in a window that can be left and returned to: each call of the result is one return. */
function showInWindow() {
  const screenAt = (visit: number) => (
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <WindowContext.Provider value={{ key: 'document:1', shown: true, visit }}>
        <PriceSettingForm id="d-1" onClose={() => {}} onCopy={() => {}} onOpenDocument={() => {}} />
      </WindowContext.Provider>
    </IntlProvider>
  )
  let visit = 0
  const { rerender } = render(screenAt(visit))
  return () => rerender(screenAt(++visit))
}

const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name: new RegExp(`^${escape(name)}`) })
const queryButton = (name: string) => screen.queryByRole('button', { name: new RegExp(`^${escape(name)}`) })
/** The post button's name is also the start of "post and close". */
const postButton = () => screen.getByRole<HTMLButtonElement>('button', { name: az['priceSetting.post'] })
const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
const cell = (list: string, row: number) =>
  screen.getByRole<HTMLInputElement>('textbox', { name: az['priceSetting.cell.new'].replace('{list}', list).replace('{n}', String(row)) })

async function newDraft() {
  fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${az['journal.action.create']}`) }))
  await screen.findByRole('heading', { name: az['priceSetting.title.draft'] })
  await waitFor(() => expect(screen.getByDisplayValue(TODAY)).toBeTruthy())
}

async function openStored() {
  const row = await waitFor(() => {
    const first = window.document.querySelector('tbody tr')
    expect(first).not.toBeNull()
    return first!
  })
  fireEvent.doubleClick(row)
  await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
}

/** A menu item's name is its label; its description is not part of it. */
async function fillFrom(item: string) {
  fireEvent.click(button(az['priceSetting.fill']))
  fireEvent.click(await screen.findByRole('menuitem', { name: new RegExp(`^${escape(item)}`) }))
}

const fills = (sent: Sent[]) => sent.filter((request) => request.path === '/api/catalog/price-setting/fill')

describe('the price setting screen (GH #775 PR D)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
    permissions.current = ADMIN
  })

  it('names Del in the key bar as deleting a draft, not as a deletion mark', async () => {
    stubServer()
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <main>
          <InWindows>
            <PriceSetting />
          </InWindows>
        </main>
        <StatusBar />
      </IntlProvider>,
    )

    const bar = await screen.findByRole('list', { name: az['status.shortcuts'] })

    await waitFor(() => expect(bar.textContent).toContain(`Del${az['status.deleteDraft']}`))
    expect(bar.textContent).not.toContain(az['status.markRow'])
  })

  it('says to tap the number, not to click it, on a phone', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    stubServer()
    show()

    expect(await screen.findByText(az['journal.hint.tap'])).toBeTruthy()
    expect(screen.queryByText(az['journal.hint.open'])).toBeNull()
  })

  it('starts a draft with a column per price type and the company date, and saves what was typed', async () => {
    const sent = stubServer()
    show()
    await newDraft()

    fireEvent.click(screen.getByRole('button', { name: az['priceSetting.product.row'].replace('{n}', '1') }))
    fireEvent.change(cell('Topdan', 1), { target: { value: '9,5' } })
    fireEvent.click(button(az['record.save']))

    await waitFor(() => expect(sent.some((request) => request.method === 'POST')).toBe(true))
    expect(sent.find((request) => request.method === 'POST')?.body).toEqual({
      documentDate: TODAY,
      comment: '',
      zeroPricesOff: true,
      priceListIds: ['retail', 'trade'],
      lines: [{ productId: 'p-1', cells: [{ priceListId: 'trade', newUnitPrice: '9.5' }] }],
    })
  })

  it('starts a draft without the cost list, which is added by hand (decision 222)', async () => {
    const lists = [{ id: 'cost', name: 'Maya', isDefault: false, currency: 'AZN', standardKind: 'cost' }, ...LISTS]
    const sent = stubServer((request) => (request.path === '/api/catalog/price-lists' ? json(lists) : undefined))
    show()
    await newDraft()

    fireEvent.click(screen.getByRole('button', { name: az['priceSetting.product.row'].replace('{n}', '1') }))
    expect(screen.queryByRole('button', { name: az['priceSetting.priceType.remove'].replace('{name}', 'Maya') })).toBeNull()
    fireEvent.change(cell('Topdan', 1), { target: { value: '9,5' } })
    fireEvent.click(button(az['record.save']))

    await waitFor(() => expect(sent.some((request) => request.method === 'POST')).toBe(true))
    expect(sent.find((request) => request.method === 'POST')?.body).toMatchObject({ priceListIds: ['retail', 'trade'] })
    fireEvent.click(screen.getByRole('button', { name: `${az['priceSetting.priceType.add']} ▾` }))
    expect(await screen.findByRole('menuitem', { name: 'Maya' })).toBeTruthy()
  })

  it('fills all products, and locks the form while the request runs', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => (release = resolve))
    const sent = stubServer((request) =>
      request.path === '/api/catalog/price-setting/fill'
        ? held.then(() => json({ products: [found('p-1', 'Süd 1 L'), found('p-2', 'Çörək')] }))
        : undefined,
    )
    show()
    await newDraft()

    await fillFrom(az['priceSetting.fill.all'])

    await waitFor(() => expect(window.document.querySelector('fieldset.form-body')?.hasAttribute('disabled')).toBe(true))
    expect(button(az['record.save']).disabled).toBe(true)
    expect(postButton().disabled).toBe(true)
    release()
    await screen.findByText(az['priceSetting.products'].replace('{n}', '2'))
    expect(fills(sent)[0].search.get('mode')).toBe('all')
    expect(fills(sent)[0].search.getAll('priceListId')).toEqual(['retail', 'trade'])
    expect(button(az['record.save']).disabled).toBe(false)
  })

  it('goes with Enter and the arrows to the same price type of the next line (decision 222)', async () => {
    stubServer()
    show()
    await newDraft()
    await fillFrom(az['priceSetting.fill.all'])
    await screen.findByText(az['priceSetting.products'].replace('{n}', '2'))
    const press = (key: string) => fireEvent.keyDown(window.document.activeElement!, { key })

    cell('Topdan', 1).focus()
    press('Enter')
    expect(window.document.activeElement).toBe(cell('Topdan', 2))
    // The last line has none under it: the cursor stays in its box.
    press('ArrowDown')
    expect(window.document.activeElement).toBe(cell('Topdan', 2))
    press('ArrowUp')
    expect(window.document.activeElement).toBe(cell('Topdan', 1))
    press('ArrowDown')
    expect(window.document.activeElement).toBe(cell('Topdan', 2))
  })

  it('stops the box it goes to above the key bar at the foot', () => {
    // jsdom has no layout: without this rule the sixth line of a 720px screen took the cursor under the bar.
    const css = readFileSync(resolve(process.cwd(), 'src/styles/components.css'), 'utf8')
    expect(css).toContain(".document-lines input[inputmode='decimal'] {\n  scroll-margin-block-end: 6rem;\n}")
  })

  it('leaves Enter in the product box to the product, and Ctrl+Enter in a price to posting', async () => {
    stubServer()
    show()
    await newDraft()
    await fillFrom(az['priceSetting.fill.all'])
    await screen.findByText(az['priceSetting.products'].replace('{n}', '2'))

    const product = screen.getByRole('button', { name: az['priceSetting.product.row'].replace('{n}', '1') })
    product.focus()
    fireEvent.keyDown(product, { key: 'Enter' })
    expect(window.document.activeElement).toBe(product)

    fireEvent.change(cell('Satış', 1), { target: { value: '12' } })
    cell('Satış', 1).focus()
    fireEvent.keyDown(cell('Satış', 1), { key: 'Enter', ctrlKey: true })
    expect(await screen.findByRole('alertdialog')).toBeTruthy()
  })

  it('gives every price type of a line a row of its own on a phone: the current price, then the new one', async () => {
    stubServer()
    show()
    await newDraft()

    const cells = [...window.document.querySelectorAll<HTMLElement>('.price-lines tbody tr:first-child td[data-price]')]
    const label = (key: 'priceSetting.card.current' | 'priceSetting.card.new', list: string) => az[key].replace('{list}', list)
    expect(cells.map((found) => [found.dataset.price, found.dataset.label])).toEqual([
      ['unit', az['form.line.unit']],
      ['now', label('priceSetting.card.current', 'Satış')],
      ['new', label('priceSetting.card.new', 'Satış')],
      ['now', label('priceSetting.card.current', 'Topdan')],
      ['new', label('priceSetting.card.new', 'Topdan')],
    ])
    // jsdom has no layout, so the columns are read from the stylesheet; the pictures are in the pull request.
    const phone = readFileSync(resolve(process.cwd(), 'src/styles/phone.css'), 'utf8')
    for (const [part, column] of [['unit', '1 / -1'], ['now', '1'], ['new', '2']]) {
      expect(phone).toContain(`.price-lines[data-cards] tbody td[data-price='${part}'] {\n    grid-column: ${column};\n  }`)
    }
  })

  it('shows no empty number on a draft: the room goes to the lines', async () => {
    stubServer()
    show()
    await newDraft()

    expect(screen.queryByRole('textbox', { name: az['journal.column.number'] })).toBeNull()
  })

  it('fills by product group and by missing price with the chosen request', async () => {
    const sent = stubServer()
    show()
    await newDraft()

    await fillFrom(az['priceSetting.fill.group'])
    let dialog = within(await screen.findByRole('dialog'))
    await dialog.findByRole('option', { name: 'Ərzaq' })
    fireEvent.change(dialog.getByRole('combobox'), { target: { value: 'g-1' } })
    fireEvent.click(dialog.getByRole('button', { name: az['priceSetting.fill.run'] }))
    await screen.findByText(az['priceSetting.products'].replace('{n}', '2'))

    await fillFrom(az['priceSetting.fill.withoutPrice'])
    dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByRole('combobox'), { target: { value: 'trade' } })
    fireEvent.click(dialog.getByRole('button', { name: az['priceSetting.fill.run'] }))
    await waitFor(() => expect(fills(sent)).toHaveLength(2))

    expect([fills(sent)[0].search.get('mode'), fills(sent)[0].search.get('groupId')]).toEqual(['group', 'g-1'])
    expect([fills(sent)[1].search.get('mode'), fills(sent)[1].search.getAll('priceListId')]).toEqual(['without-price', ['trade']])
  })

  it('copies from another price type into a column', async () => {
    const sent = stubServer((request) =>
      request.path === '/api/catalog/price-setting/fill'
        ? json({ products: [found('p-2', 'Çörək', { fromPrice: '7.50' })] })
        : undefined,
    )
    show()
    await newDraft()

    await fillFrom(az['priceSetting.fill.copy'])
    const dialog = within(await screen.findByRole('dialog'))
    fireEvent.click(dialog.getByRole('button', { name: az['priceSetting.fill.run'] }))

    await waitFor(() => expect(cell('Satış', 1).value).toBe('7,50'))
    const [request] = fills(sent)
    expect([request.search.get('mode'), request.search.get('fromListId'), request.search.getAll('priceListId')]).toEqual([
      'copy',
      'trade',
      ['retail'],
    ])
  })

  it('changes the prices by %, and applies nothing that would go below zero', async () => {
    stubServer(undefined, document('draft'))
    show()
    await openStored()

    await waitFor(() => expect(button(az['priceSetting.percent.open']).disabled).toBe(false))
    fireEvent.click(button(az['priceSetting.percent.open']))
    const dialog = within(await screen.findByRole('dialog'))
    const value = dialog.getByLabelText(az['priceSetting.percent.value'])
    fireEvent.change(value, { target: { value: '-150' } })
    expect(dialog.getByRole<HTMLButtonElement>('button', { name: az['priceSetting.percent.apply'] }).disabled).toBe(true)
    fireEvent.change(value, { target: { value: '10' } })
    fireEvent.click(dialog.getByRole('button', { name: az['priceSetting.percent.apply'] }))

    await waitFor(() => expect(cell('Satış', 1).value).toBe('13,20'))
  })

  it('posts after the question, and shows the posted document read only', async () => {
    const sent = stubServer(undefined, document('draft'))
    show()
    await openStored()

    fireEvent.click(postButton())
    expect(sent.some((request) => request.path.endsWith('/post'))).toBe(false)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await screen.findByRole('heading', { name: az['priceSetting.title.numbered'].replace('{number}', 'PRS/2026/0001') })
    expect(screen.queryByRole('textbox', { name: /sətir 1/ })).toBeNull()
    expect(queryButton(az['record.save'])).toBeNull()
    expect(queryButton(az['priceSetting.fill'])).toBeNull()
    expect(button(az['priceSetting.unpost'])).toBeTruthy()
    // An unchanged draft is posted as it is.
    expect(sent.some((request) => request.method === 'PUT')).toBe(false)
  })

  it('posts the version on screen, and after a save the version the save answered (decision 122)', async () => {
    const sent = stubServer(
      (request) => (request.method === 'PUT' ? json(document('draft', { version: 6 })) : undefined),
      document('draft', { version: 5 }),
    )
    show()
    await openStored()
    const post = async () => {
      fireEvent.click(postButton())
      fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
      await waitFor(() => expect(sent.some((request) => request.path.endsWith('/post'))).toBe(true))
      return sent.find((request) => request.path.endsWith('/post'))!.body
    }
    expect(await post()).toEqual({ version: 5 })

    cleanup()
    sent.length = 0
    show()
    await openStored()
    fireEvent.change(cell('Satış', 1), { target: { value: '15' } })
    expect(await post()).toEqual({ version: 6 })
  })

  it('shows the stored document when it was changed elsewhere, and posts that one next (decision 122)', async () => {
    let posts = 0
    let stored = document('draft', { version: 1 })
    const sent = stubServer((request) => {
      if (request.path.endsWith('/post')) {
        posts += 1
        if (posts > 1) return undefined
        stored = document('draft', {
          version: 2,
          lines: [{ ...stored.lines[0], cells: [{ priceListId: 'retail', newUnitPrice: '99' }] }],
        })
        return json({ code: 'catalog.write_contended', title: 'Changed.' }, 409)
      }
      return request.method === 'GET' && request.path.endsWith('/documents/d-1') ? json(stored) : undefined
    }, stored)
    show()
    await openStored()
    const post = async () => {
      fireEvent.click(postButton())
      fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
    }
    await post()

    expect(await screen.findByText(az['priceSetting.changedElsewhere'])).toBeTruthy()
    expect(cell('Satış', 1).value).toMatch(/^99/)

    await post()
    await screen.findByRole('heading', { name: az['priceSetting.title.numbered'].replace('{number}', 'PRS/2026/0001') })
    expect(sent.filter((request) => request.path.endsWith('/post')).map((request) => request.body)).toEqual([
      { version: 1 },
      { version: 2 },
    ])
  })

  it('shows the documents that hold a price from this one when unposting is refused', async () => {
    stubServer(
      (request) =>
        request.path.endsWith('/unpost')
          ? json(
              { code: 'catalog.price_setting.in_use', title: 'In use.', errors: { '/documents': ['FV/2026/0007, 22.12.2026'] } },
              409,
            )
          : undefined,
      document('posted'),
    )
    show()
    await openStored()

    fireEvent.click(button(az['priceSetting.unpost']))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['priceSetting.unpost'] }))

    expect(await screen.findByText('FV/2026/0007, 22.12.2026')).toBeTruthy()
    expect(
      screen.getByText(`${az['record.refusal.catalog.price_setting.in_use']} ${az['priceSetting.unpost.todo.newDocument']}`),
    ).toBeTruthy()
  })

  it('posts and closes with Ctrl+Enter, and saves with Ctrl+S', async () => {
    const sent = stubServer(undefined, document('draft'))
    show()
    await openStored()
    const form = window.document.querySelector('.document')!

    fireEvent.keyDown(form, { key: 's', code: 'KeyS', ctrlKey: true })
    await waitFor(() => expect(sent.some((request) => request.method === 'PUT')).toBe(true))
    await waitFor(() => expect(button(az['record.save']).disabled).toBe(false))
    fireEvent.keyDown(form, { key: 'Enter', ctrlKey: true })

    expect(await screen.findByRole('alertdialog')).toBeTruthy()
  })

  it('offers a member without catalog.prices.post a draft to save, and no posting', async () => {
    permissions.current = ['catalog.read', 'catalog.write']
    stubServer()
    show()
    await newDraft()

    expect(button(az['record.save'])).toBeTruthy()
    expect(queryButton(az['priceSetting.post'])).toBeNull()
    expect(queryButton(az['priceSetting.postClose'])).toBeNull()
  })

  it('refuses a past date while back-dating is off, and offers today', async () => {
    stubServer()
    show()
    await newDraft()

    fireEvent.change(screen.getByDisplayValue(TODAY), { target: { value: '2026-12-01' } })
    fireEvent.click(await screen.findByRole('button', { name: az['priceSetting.date.today'] }))

    expect(screen.getByDisplayValue(TODAY)).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['priceSetting.date.today'] })).toBeNull()
  })

  it('refuses the day before today at once: the server counts the same day, the company\'s', async () => {
    const sent = stubServer(undefined, document('draft', { documentDate: '2026-12-23' }))
    showInWindow()

    expect(await screen.findByRole('button', { name: az['priceSetting.date.today'] })).toBeTruthy()
    expect(postButton().getAttribute('aria-disabled')).toBe('true')
    fireEvent.click(postButton())
    expect(sent.some((request) => request.path.endsWith('/post') || request.path.endsWith('/check'))).toBe(false)
  })

  it('posts again after past dates are switched on for a date the server refused', async () => {
    let allowPastDates = false
    stubServer(
      (request) => {
        if (request.path === '/api/catalog/price-settings') return json({ allowPastDates })
        if (request.path.endsWith('/post')) return json({ code: 'catalog.price_date_past' }, 422)
        return undefined
      },
      // Today on this screen: midnight has passed since it was opened, so only the server can refuse this day.
      document('draft', { documentDate: '2026-12-24' }),
    )
    const comeBack = showInWindow()
    await waitFor(() => expect(postButton().getAttribute('aria-disabled')).not.toBe('true'))
    fireEvent.click(postButton())
    fireEvent.click(await screen.findByRole('button', { name: az['journal.confirm.yes'] }))
    await screen.findByRole('button', { name: az['priceSetting.date.today'] })

    allowPastDates = true
    comeBack()

    await waitFor(() => expect(screen.queryByRole('button', { name: az['priceSetting.date.today'] })).toBeNull())
    expect(postButton().disabled).toBe(false)
    expect(postButton().getAttribute('aria-disabled')).not.toBe('true')
  })

  it.each([
    ['posting', '/post', json({ code: 'catalog.price_date_past' }, 422)],
    ['the check before posting', '/check', json({ ...NOTHING_ODD, faults: [{ kind: 'date_past', date: TODAY }] })],
  ])('reads the company date again when %s refuses the date as past, and offers the new day (ERPCO-1045)', async (_, route, refusal) => {
    let today = TODAY
    stubServer(
      (request) => {
        if (request.path === '/api/identity/company/calendar') return json({ today })
        if (request.path.endsWith(route)) return refusal.clone()
        return undefined
      },
      document('draft', { documentDate: TODAY }),
    )
    showInWindow()
    await waitFor(() => expect(postButton().getAttribute('aria-disabled')).not.toBe('true'))

    // Midnight passes with the window left in front.
    today = '2026-12-25'
    fireEvent.click(postButton())
    if (route === '/post') fireEvent.click(await screen.findByRole('button', { name: az['journal.confirm.yes'] }))

    expect(await screen.findByText(az['priceSetting.date.refused'].replace('{date}', '25.12.2026'))).toBeTruthy()
    fireEvent.click(button(az['priceSetting.date.today']))
    expect(screen.getByDisplayValue('2026-12-25')).toBeTruthy()
    expect(queryButton(az['priceSetting.date.today'])).toBeNull()
  })

  it('reads the current prices again when the window is returned to', async () => {
    const sent = stubServer(undefined, document('draft'))
    const comeBack = showInWindow()
    const reads = () => sent.filter((request) => request.path === '/api/catalog/price-setting/current-prices').length
    await waitFor(() => expect(reads()).toBe(1))

    comeBack()

    await waitFor(() => expect(reads()).toBe(2))
  })

  it('reads a document with nothing typed again when its window is shown again (decision 122)', async () => {
    let stored = document('draft', { version: 1 })
    stubServer((request) => (request.method === 'GET' && request.path.endsWith('/documents/d-1') ? json(stored) : undefined))
    const comeBack = showInWindow()
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    stored = document('posted', { version: 2 })

    comeBack()

    expect(await screen.findByRole('heading', { name: az['priceSetting.title.numbered'].replace('{number}', 'PRS/2026/0001') })).toBeTruthy()
    expect(queryButton(az['record.save'])).toBeNull()
  })

  it('keeps what was typed when its window is shown again', async () => {
    let stored = document('draft', { version: 1 })
    const sent = stubServer((request) => (request.method === 'GET' && request.path.endsWith('/documents/d-1') ? json(stored) : undefined))
    const comeBack = showInWindow()
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.change(cell('Satış', 1), { target: { value: '15' } })
    stored = document('posted', { version: 2 })
    const reads = () => sent.filter((request) => request.path === '/api/catalog/price-setting/current-prices').length
    await waitFor(() => expect(reads()).toBe(1))

    comeBack()

    // The prices are read again on the return, the document is not.
    await waitFor(() => expect(reads()).toBe(2))
    expect(cell('Satış', 1).value).toBe('15,00')
    expect(sent.filter((request) => request.path.endsWith('/documents/d-1'))).toHaveLength(1)
  })

  it('opens a document in a window of its own, and closing it goes back to the journal as it was', async () => {
    stubServer(undefined, document('draft'))
    show()
    fireEvent.change(await screen.findByRole('combobox', { name: az['journal.filter.status'] }), { target: { value: 'draft' } })
    const row = await waitFor(() => {
      const first = window.document.querySelector('tbody tr')
      expect(first).not.toBeNull()
      return first!
    })

    fireEvent.doubleClick(row)
    await screen.findByRole('button', { name: az['priceSetting.post'] })
    // Still mounted, out of sight.
    expect(row.isConnected).toBe(true)
    fireEvent.click(button(az['form.close']))

    expect(queryButton(az['priceSetting.post'])).toBeNull()
    expect(window.document.querySelector('tbody tr')).toBe(row)
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: az['journal.filter.status'] }).value).toBe('draft')
  })
})

describe('the hint over the price grid says what a price means (ERPCO-700)', () => {
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  const status = (isVatPayer: boolean) => (sent: Sent) =>
    sent.path === '/api/sales/vat-status' ? json({ today: TODAY, isVatPayer, since: null, nextChange: null }) : undefined

  it('is what the buyer pays for a company that is not a VAT payer', async () => {
    stubServer(status(false))
    show()
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(az['journal.action.create']) }))
    expect(await screen.findByText(/^Qiymət alıcının ödədiyi qiymətdir, AZN\./)).toBeTruthy()
    expect(screen.queryByText(/ƏDV-siz/)).toBeNull()
  })

  it('stays "without VAT" for a payer', async () => {
    stubServer(status(true))
    show()
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(az['journal.action.create']) }))
    expect(await screen.findByText(/^Qiymətlər ƏDV-siz, AZN\./)).toBeTruthy()
  })
})

describe('posting says what is wrong and what looks odd (decisions 171 and 174)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  const line = (productId: string, name: string, price: string) => ({
    productId,
    code: productId,
    name,
    unitCode: 'PCS',
    cells: [{ priceListId: 'retail', newUnitPrice: price }],
  })
  const two = document('draft', { lines: [line('p-1', 'Süd 1 L', '12'), line('p-2', 'Çörək', '3')] })
  const alreadySet = (row: number, productId: string, productName: string, extra: object = {}) => ({
    kind: 'already_set',
    message: 'English text',
    row,
    productId,
    productCode: productId,
    productName,
    priceListId: 'retail',
    priceListName: 'Satış',
    date: TODAY,
    price: '12',
    setPrice: '9.5',
    documentId: 'd-9',
    documentNumber: 'PRS/2026/0009',
    fix: 'line',
    ...extra,
  })
  const checkAnswers = (body: unknown) => (request: Sent) => (request.path.endsWith('/check') ? json(body) : undefined)
  const posted = (sent: Sent[]) => sent.some((request) => request.path.endsWith('/post'))
  const warning = (extra: object = {}) => ({
    row: 2,
    productId: 'p-2',
    productCode: 'p-2',
    productName: 'Çörək',
    price: { priceListId: 'retail', priceListName: 'Satış', price: '3', inForce: false },
    other: { priceListId: 'cost', priceListName: 'Maya', price: '82', inForce: true },
    ...extra,
  })

  it('opens the document it was asked for', async () => {
    stubServer(undefined, two)
    show('d-1')

    expect((await screen.findAllByDisplayValue(/^12/)).length).toBe(1)
  })

  it('saves what was typed before the check, and checks before the question', async () => {
    const sent = stubServer(undefined, two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.change(cell('Satış', 1), { target: { value: '15' } })

    fireEvent.click(postButton())
    await screen.findByRole('alertdialog')

    const written = sent.filter((request) => request.method === 'PUT' || request.path.endsWith('/check'))
    expect(written.map((request) => [request.method, request.path])).toEqual([
      ['PUT', '/api/catalog/price-setting/documents/d-1'],
      ['GET', '/api/catalog/price-setting/documents/d-1/check'],
    ])
  })

  it('lists every fault with its row, price, document and what to do, and asks nothing', async () => {
    const sent = stubServer(checkAnswers({ ...NOTHING_ODD, faults: [alreadySet(1, 'p-1', 'Süd 1 L'), alreadySet(2, 'p-2', 'Çörək', { fix: 'cell' })] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })

    fireEvent.click(postButton())

    const list = await screen.findByRole('alert')
    expect(list.textContent).toContain('Sənəd təsdiqlənmədi. Heç nə yazılmadı. Səhvlər: 2')
    const items = within(list).getAllByRole('listitem')
    expect(items[0].textContent).toBe(
      'Sətir 1, Süd 1 L (p-1): Satış qiyməti 24.12.2026 tarixinə artıq qoyulub, 9,50 (PRS/2026/0009). Sətri çıxarın və ya həmin sənədin təsdiqini ləğv edin.',
    )
    expect(items[1].textContent).toContain('Satış xanasını boşaltın və ya həmin sənədin təsdiqini ləğv edin.')
    expect(cell('Satış', 2).getAttribute('aria-invalid')).toBe('true')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(posted(sent)).toBe(false)
  })

  it('goes to the box of a fault, and clears the refusal at the first edit (ERPCO-752)', async () => {
    // jsdom lays nothing out: what is checked is that the box is asked to scroll into the middle of the view (decision 174).
    const scrolled: [Element, unknown][] = []
    Element.prototype.scrollIntoView = function (this: Element, options?: unknown) {
      scrolled.push([this, options])
    }
    onTestFinished(() => void Reflect.deleteProperty(Element.prototype, 'scrollIntoView'))
    stubServer(checkAnswers({ ...NOTHING_ODD, faults: [alreadySet(1, 'p-1', 'Süd 1 L'), alreadySet(2, 'p-2', 'Çörək')] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())

    fireEvent.click(await screen.findByRole('button', { name: 'Sətir 2, Çörək (p-2):' }))
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 2)))
    expect(scrolled.at(-1)).toEqual([cell('Satış', 2), { block: 'center', inline: 'nearest' }])
    const faults = within(screen.getByRole('alert')).getAllByRole('listitem')
    expect(faults.map((item) => item.getAttribute('aria-current'))).toEqual([null, 'true'])
    fireEvent.change(cell('Satış', 2), { target: { value: '' } })

    expect(screen.queryByRole('alert')).toBeNull()
    expect(cell('Satış', 1).getAttribute('aria-invalid')).toBeNull()
  })

  it.each([
    ['Təsdiqlə', () => postButton()],
    ['Yadda saxla', () => button(az['record.save'])],
  ])('clears the old refusal on a new try with nothing edited: %s (ERPCO-752)', async (_name, press) => {
    let checks = 0
    stubServer(
      (request) =>
        request.path.endsWith('/check')
          ? json({ ...NOTHING_ODD, faults: ++checks === 1 ? [alreadySet(1, 'p-1', 'Süd 1 L')] : [] })
          : undefined,
      two,
    )
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())
    await screen.findByRole('alert')

    await waitFor(() => expect(press().hasAttribute('disabled')).toBe(false))
    fireEvent.click(press())

    await waitFor(() => expect(screen.queryByText(/Sənəd təsdiqlənmədi/)).toBeNull())
  })

  it('shows one refusal when a wrong price follows a refused posting (ERPCO-752)', async () => {
    stubServer(checkAnswers({ ...NOTHING_ODD, faults: [alreadySet(1, 'p-1', 'Süd 1 L')] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())
    await screen.findByRole('alert')

    fireEvent.change(cell('Satış', 1), { target: { value: '5-5' } })
    fireEvent.click(postButton())

    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.getByRole('alert').textContent).toContain('«5-5»')
  })

  it('shows the faults posting itself was refused with', async () => {
    stubServer(
      (request) =>
        request.path.endsWith('/post')
          ? json({ code: 'catalog.price_setting.already_set', title: 'Set.', faults: [alreadySet(1, 'p-1', 'Süd 1 L')] }, 409)
          : undefined,
      two,
    )
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    expect(await screen.findByRole('button', { name: 'Sətir 1, Süd 1 L (p-1):' })).toBeTruthy()
  })

  it('opens the document that set the price in a window of its own, keeping what was typed', async () => {
    const sent = stubServer(checkAnswers({ ...NOTHING_ODD, faults: [alreadySet(1, 'p-1', 'Süd 1 L')] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())
    const link = await screen.findByRole('button', { name: 'PRS/2026/0009' })
    const typed = cell('Satış', 2)
    const before = typed.value

    fireEvent.click(link)

    await waitFor(() => expect(sent.some((request) => request.path.endsWith('/documents/d-9'))).toBe(true))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(typed.isConnected).toBe(true)
    expect(typed.value).toBe(before)
  })

  const productButton = (row: number) =>
    screen.getByRole('button', { name: az['priceSetting.product.row'].replace('{n}', String(row)) })
  const alertLines = () => within(screen.getByRole('alert')).getAllByRole('listitem').map((item) => item.textContent)

  it('names each wrong row on Save with its product and what was typed, and goes to it', async () => {
    const sent = stubServer(
      undefined,
      document('draft', { lines: [line('p-1', 'Süd 1 L', '12'), line('p-2', 'Çörək', '3'), line('p-1', 'Süd 1 L', '4')] }),
    )
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.change(cell('Satış', 2), { target: { value: '1,23456' } })

    fireEvent.click(button(az['record.save']))

    expect(alertLines()).toEqual([
      'Sətir 2, Çörək: Satış qiyməti «1,23456» düzgün deyil. 0 və ya daha böyük, ən çox 4 onluq rəqəmli qiymət yazın.',
      'Sətir 3, Süd 1 L: bu məhsul artıq 1 nömrəli sətirdədir. İki sətirdən birini silin.',
    ])
    fireEvent.click(screen.getByRole('button', { name: 'Sətir 2, Çörək:' }))
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 2)))
    expect(sent.some((request) => request.method === 'PUT')).toBe(false)
  })

  it('names the row whose product the server no longer takes, and goes to it', async () => {
    stubServer(
      (request) =>
        request.method === 'PUT'
          ? json({ code: 'catalog.price_setting.invalid', title: 'Gone.', errors: { '/lines/1/productId': ['Gone.'] } }, 422)
          : undefined,
      two,
    )
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.change(cell('Satış', 1), { target: { value: '15' } })

    fireEvent.click(button(az['record.save']))

    const where = await screen.findByRole('button', { name: 'Sətir 2, Çörək:' })
    expect(alertLines()).toEqual(['Sətir 2, Çörək: məhsul artıq yoxdur və ya deaktiv edilib. Sətri silin.'])
    await waitFor(() => expect(button(az['record.save']).disabled).toBe(false))
    fireEvent.click(where)
    await waitFor(() => expect(window.document.activeElement).toBe(productButton(2)))
  })

  it('names every cell a change by % cannot make, and goes to the box', async () => {
    stubServer(undefined, two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    await waitFor(() => expect(button(az['priceSetting.percent.open']).disabled).toBe(false))
    fireEvent.click(button(az['priceSetting.percent.open']))
    const dialog = within(await screen.findByRole('dialog'))

    fireEvent.change(dialog.getByLabelText(az['priceSetting.percent.value']), { target: { value: '-150' } })

    const refused = dialog.getAllByRole('listitem').map((item) => item.textContent)
    expect(refused).toHaveLength(2)
    expect(refused[0]).toMatch(/^Sətir 1, Süd 1 L: Satış: 12,00 → [-−]6,00$/)
    expect(refused[1]).toMatch(/^Sətir 2, Çörək: Satış: 3,00 → [-−]1,50$/)
    expect(dialog.getByText(az['priceSetting.percent.todo'])).toBeTruthy()
    fireEvent.click(dialog.getByRole('button', { name: 'Sətir 2, Çörək:' }))
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 2)))
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  const unpostAnswers = (code: string, errors: Record<string, string[]>) => (request: Sent) =>
    request.path.endsWith('/unpost') ? json({ code, title: 'Refused.', errors }, 409) : undefined
  const unpost = async () => {
    fireEvent.click(button(az['priceSetting.unpost']))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['priceSetting.unpost'] }))
  }
  const postedTwo = document('posted', { lines: two.lines })

  it.each([
    ['replaced by document PRS/2026/0009', az['priceSetting.unpost.todo.laterFirst']],
    ['replaced by a price set on the product card', az['priceSetting.unpost.todo.newDocument']],
  ])('names the row of a price %s, says what to do and goes to the row', async (reason, todo) => {
    stubServer(unpostAnswers('catalog.price_setting.price_changed_later', { '/lines/1/cells/retail': [reason] }), postedTwo)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })

    await unpost()

    const where = await screen.findByRole('button', { name: /^Sətir 2, Çörək: Satış — / })
    expect(screen.getByText(`${az['record.refusal.catalog.price_setting.price_changed_later']} ${todo}`)).toBeTruthy()
    fireEvent.click(where)
    await waitFor(() => expect(window.document.activeElement?.textContent).toContain('Çörək'))
    expect(window.document.activeElement?.tagName).toBe('TR')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('opens an invoice that holds a price from the document when unposting is refused', async () => {
    permissions.current = [...ADMIN, 'sales.read']
    onTestFinished(() => void (permissions.current = ADMIN))
    stubServer(
      unpostAnswers('catalog.price_setting.in_use', {
        '/documents': ['Invoice FV/2026/0007, 22.12.2026'],
        '/documentIds': ['inv-1'],
        '/documentKinds': ['Invoice'],
      }),
      postedTwo,
    )
    const openItem = vi.fn()
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <PriceSettingForm id="d-1" onClose={() => {}} onCopy={() => {}} onOpenDocument={() => {}} openItem={openItem} />
      </IntlProvider>,
    )
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })

    await unpost()
    fireEvent.click(await screen.findByRole('button', { name: 'Qaimə FV/2026/0007, 22.12.2026' }))

    expect(openItem).toHaveBeenCalledWith('sales', 'sales.documents', 'inv-1')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('names the rows posted documents stand on, each invoice with its rows, and how many are not listed (decision 174)', async () => {
    stubServer(
      (request) =>
        request.path.endsWith('/unpost')
          ? json(
              {
                code: 'catalog.price_setting.in_use',
                title: 'In use.',
                errors: { '/documents': ['Invoice FV/2026/0007, 22.12.2026'], '/documentIds': ['inv-1'], '/documentKinds': ['Invoice'] },
                total: 3,
                rows: [{ line: 1, productName: 'Çörək' }],
                blockers: [{ id: 'inv-1', lines: [1] }],
              },
              409,
            )
          : undefined,
      postedTwo,
    )
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })

    await unpost()

    expect(await screen.findByText('Qaimə FV/2026/0007, 22.12.2026 — bu qiymət sənədinin sətirləri: 2')).toBeTruthy()
    expect(screen.getByText('Burada göstərilməyən təsdiqlənmiş sənədlər: 2')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Sətir 2, Çörək' }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('names both odd prices in the question, still offers Yes, and leads to the box', async () => {
    stubServer(checkAnswers({ faults: [], belowCost: [warning()], wholesaleAboveSale: [] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())

    const dialog = within(await screen.findByRole('alertdialog'))
    expect(dialog.getByText(az['priceWarn.belowCost'])).toBeTruthy()
    expect(dialog.queryByText(az['priceWarn.aboveSale'])).toBeNull()
    expect(dialog.getByRole('listitem').textContent).toMatch(/^Sətir 2, Çörək \(p-2\)Satış: 3,00\s₼ Maya: 82,00\s₼ \(qüvvədə olan\)$/)
    expect(dialog.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] }).disabled).toBe(false)

    fireEvent.click(dialog.getByRole('button', { name: 'Sətir 2, Çörək (p-2)' }))
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 2)))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('says nothing about costs when the server sent none', async () => {
    stubServer(checkAnswers({ faults: [], wholesaleAboveSale: [warning()] }), two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())

    const dialog = within(await screen.findByRole('alertdialog'))
    expect(dialog.getByText(az['priceWarn.aboveSale'])).toBeTruthy()
    expect(dialog.queryByText(az['priceWarn.belowCost'])).toBeNull()
  })

  it('still offers Yes when the check fails, and checks again on demand', async () => {
    let checks = 0
    stubServer((request) => {
      if (!request.path.endsWith('/check')) return undefined
      checks += 1
      return checks === 1 ? json({}, 500) : json({ ...NOTHING_ODD, belowCost: [warning()] })
    }, two)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    fireEvent.click(postButton())

    const dialog = within(await screen.findByRole('alertdialog'))
    expect(dialog.getByText(az['priceWarn.failed'])).toBeTruthy()
    expect(dialog.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] }).disabled).toBe(false)
    fireEvent.click(dialog.getByRole('button', { name: az['priceWarn.retry'] }))

    expect(await screen.findByText(az['priceWarn.belowCost'])).toBeTruthy()
    expect(screen.queryByText(az['priceWarn.failed'])).toBeNull()
  })

  it('leads from a posted document to the next one', async () => {
    const sent = stubServer(undefined, document('posted', { next: { id: 'd-7', number: 'PRS/2026/0007' } }))
    show('d-1')

    fireEvent.click(await screen.findByRole('button', { name: 'PRS/2026/0007' }))

    await waitFor(() => expect(sent.some((request) => request.path.endsWith('/documents/d-7'))).toBe(true))
  })

  it('names the product the next document prices again (ERPCO-752)', async () => {
    const line = (productId: string, name: string, newUnitPrice: string | null) => ({
      productId,
      code: productId,
      name,
      unitCode: 'PCS',
      cells: [{ priceListId: 'retail', newUnitPrice }],
    })
    stubServer(
      (request) =>
        request.path.endsWith('/documents/d-7')
          ? json(document('posted', { id: 'd-7', lines: [line('p-2', 'Kefir', '3'), line('p-3', 'Ayran', '1'), line('p-4', 'Qatıq', '1'), line('p-5', 'Şor', '0')] }))
          : undefined,
      document('posted', {
        next: { id: 'd-7', number: 'PRS/2026/0007' },
        // Zero prices are off in both documents, so a zero is no price: not here (Qatıq), not in the later one (Şor).
        lines: [line('p-1', 'Süd 1 L', '12'), line('p-2', 'Kefir', '2'), line('p-4', 'Qatıq', '0'), line('p-5', 'Şor', '4')],
      }),
    )
    show('d-1')

    const link = await screen.findByRole('button', { name: 'PRS/2026/0007' })
    const expected = az['priceSetting.nextFor']
      .replace('{product}', 'Kefir')
      .replace('{more, plural, =0 {} other { və daha # məhsul}}', '')
      .replace('{number}', 'PRS/2026/0007')
    await waitFor(() => expect(link.parentElement!.textContent).toBe(expected))
  })
})

describe('the price documents list opens with no end date (ERPCO-1089)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it.each([
    ['on the last day of a year', '2026-12-31', '2026-07-01', ['2027-01-01', '2026-12-15'], ['01.01.2027', '15.12.2026']],
    ['in the first days of a year', '2027-01-02', '2026-10-01', ['2027-01-03', '2026-12-15'], ['03.01.2027', '15.12.2026']],
  ])('keeps tomorrow and December on it %s', async (_, today, from, dates, shown) => {
    // The server's own filter: a document outside the bounds asked for is not answered.
    const sent = stubServer(({ method, path, search }) => {
      if (path === '/api/identity/company/calendar') return json({ today })
      if (method !== 'GET' || path !== '/api/catalog/price-setting/documents') return undefined
      const [start, end] = [search.get('from'), search.get('to')]
      return json(
        dates
          .filter((date) => (!start || date >= start) && (!end || date <= end))
          .map((documentDate, n) => ({
            id: `d-${n}`,
            number: `PRS/2026/000${n + 1}`,
            documentDate,
            status: 'posted',
            comment: null,
            createdBy: 'u-1',
            listCount: 1,
            productCount: 1,
          })),
      )
    })
    show()
    const lists = () => sent.filter((request) => request.path === '/api/catalog/price-setting/documents')

    await waitFor(() => expect(Object.fromEntries(lists().at(-1)!.search)).toEqual({ from }))
    for (const date of shown) expect(await screen.findByText(date)).toBeTruthy()
  })
})

describe('a large draft is drawn a page at a time (ERPCO-1119)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  const lines = (count: number) =>
    Array.from({ length: count }, (_, index) => ({
      productId: `p-${index + 1}`,
      code: `SKU-${index + 1}`,
      name: index === 119 ? 'Şəfəq yağı' : `Mal ${index + 1}`,
      unitCode: 'PCS',
      cells: [{ priceListId: 'retail', newUnitPrice: '12' }],
    }))
  const large = (count = 150) => document('draft', { lines: lines(count) })

  async function open(stored: PriceDocument, answer?: (sent: Sent) => Response | undefined) {
    const sent = stubServer(answer, stored)
    show('d-1')
    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    await waitFor(() => expect(drawn().length).toBeGreaterThan(0))
    return sent
  }

  /** The document's row numbers as drawn. */
  const drawn = () => Array.from(window.document.querySelectorAll('td[data-card="index"]'), (td) => Number(td.textContent))
  const range = (from: number, to: number) => Array.from({ length: to - from + 1 }, (_, index) => from + index)
  const next = () => fireEvent.click(screen.getAllByRole('button', { name: az['records.pager.next'] })[0]!)
  const previous = () => fireEvent.click(screen.getAllByRole('button', { name: az['records.pager.previous'] })[0]!)
  const searchBox = () => screen.getByRole<HTMLInputElement>('searchbox', { name: az['priceSetting.find'] })
  const search = (typed: string) => fireEvent.change(searchBox(), { target: { value: typed } })
  const saved = (sent: Sent[]) =>
    (sent.find((request) => request.method === 'PUT')!.body as { lines: { productId: string; cells: { newUnitPrice: string }[] }[] }).lines
  const onPhone = () =>
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))

  it('tells a fault on a page not shown by its row and product before that page opens', async () => {
    const sent = await open(large())
    next()
    fireEvent.change(cell('Satış', 130), { target: { value: '1,23456' } })
    previous()

    fireEvent.click(button(az['record.save']))

    expect(within(screen.getByRole('alert')).getByRole('listitem').textContent).toBe(
      'Sətir 130, Mal 130: Satış qiyməti «1,23456» düzgün deyil. 0 və ya daha böyük, ən çox 4 onluq rəqəmli qiymət yazın.',
    )
    // The list names the row while its page is still the other one.
    expect(drawn()).toEqual(range(1, 100))
    expect(sent.some((request) => request.method === 'PUT')).toBe(false)

    fireEvent.click(screen.getByRole('button', { name: 'Sətir 130, Mal 130:' }))

    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 130)))
    expect(drawn()).toEqual(range(101, 150))
  })

  it('empties the search and opens the page of a fault the search hides', async () => {
    await open(large(), (request) =>
      request.path.endsWith('/check')
        ? json({
            ...NOTHING_ODD,
            faults: [
              {
                kind: 'already_set',
                message: 'English text',
                row: 130,
                productId: 'p-130',
                productCode: 'SKU-130',
                productName: 'Mal 130',
                priceListId: 'retail',
                priceListName: 'Satış',
                date: TODAY,
                price: '12',
                setPrice: '9.5',
                documentId: 'd-9',
                documentNumber: 'PRS/2026/0009',
                fix: 'line',
              },
            ],
          })
        : undefined,
    )
    search('SKU-7')

    fireEvent.click(postButton())
    const where = await screen.findByRole('button', { name: 'Sətir 130, Mal 130 (SKU-130):' })
    expect(drawn()).not.toContain(130)
    fireEvent.click(where)

    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 130)))
    expect(searchBox().value).toBe('')
    expect(drawn()).toEqual(range(101, 150))
  })

  it('saves every line, the ones the search hides among them', async () => {
    const sent = await open(large())
    search('SKU-149')
    expect(drawn()).toEqual([149])
    fireEvent.change(cell('Satış', 149), { target: { value: '15' } })

    fireEvent.click(button(az['record.save']))

    await waitFor(() => expect(sent.some((request) => request.method === 'PUT')).toBe(true))
    expect(saved(sent).map((line) => line.productId)).toEqual(range(1, 150).map((n) => `p-${n}`))
    expect(saved(sent).map((line) => line.cells[0]!.newUnitPrice)).toEqual(range(1, 150).map((n) => (n === 149 ? '15' : '12')))
  })

  it('draws 100 lines on a computer, numbered as in the document', async () => {
    await open(large())
    expect(drawn()).toEqual(range(1, 100))
    expect(screen.getAllByText('1–100 / 150')).toHaveLength(2)

    next()

    expect(drawn()).toEqual(range(101, 150))
    expect(screen.getAllByText('101–150 / 150')).toHaveLength(2)
  })

  it('draws 50 lines on a phone, and keeps the count and saving at the foot', async () => {
    onPhone()
    await open(large())

    expect(drawn()).toEqual(range(1, 50))
    expect(screen.getAllByText('1–50 / 150')).toHaveLength(1)
    const foot = window.document.querySelector<HTMLElement>('.document-primary')!
    expect(foot.textContent).toContain('150')
    expect(within(foot).getByRole('button', { name: new RegExp(`^${escape(az['priceSetting.postClose'])}`) })).toBeTruthy()
    expect(within(foot).getByRole('button', { name: new RegExp(`^${escape(az['record.save'])}`) })).toBeTruthy()
    expect(foot.contains(postButton())).toBe(false)
  })

  it('draws no pages for a short draft', async () => {
    await open(large(100))

    expect(drawn()).toEqual(range(1, 100))
    expect(screen.queryByRole('button', { name: az['records.pager.next'] })).toBeNull()
  })

  it('finds goods by name without Azerbaijani letters and by article, and says how many', async () => {
    await open(large())

    search('sefeq')
    expect(drawn()).toEqual([120])
    expect(screen.getByRole('status').textContent).toContain('Göstərilən mal: 1 / 150')

    search('SKU-14')
    expect(drawn()).toEqual([14, ...range(140, 149)])

    fireEvent.keyDown(searchBox(), { key: 'Escape' })
    expect(drawn()).toEqual(range(1, 100))
  })

  it('keeps a line given its product during a search in view after Save', async () => {
    const [first, second] = lines(2)
    const chosen = { ...first!, productId: 'p-1', code: 'p-1', name: 'Süd 1 L' }
    const stored = document('draft', { lines: [{ ...first!, productId: 'p-7', name: 'Çörək' }, second!] })
    const sent = await open(stored, (request) =>
      request.method === 'PUT' ? json({ ...stored, version: 2, lines: [...stored.lines, chosen] }) : undefined,
    )
    fireEvent.keyDown(cell('Satış', 1), { key: 'Insert' })
    search('corek')
    fireEvent.click(screen.getByRole('button', { name: az['priceSetting.product.row'].replace('{n}', '3') }))
    expect(drawn()).toEqual([1, 3])

    fireEvent.click(button(az['record.save']))

    await waitFor(() => expect(sent.some((request) => request.method === 'PUT')).toBe(true))
    await waitFor(() => expect(screen.queryByText(az['form.unsaved'])).toBeNull())
    expect(drawn()).toEqual([1, 3])
  })

  it('goes with Enter and the arrows from one page to the next in the same column', async () => {
    await open(large())
    cell('Satış', 100).focus()

    fireEvent.keyDown(cell('Satış', 100), { key: 'Enter' })
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 101)))
    expect(drawn()).toEqual(range(101, 150))

    fireEvent.keyDown(cell('Satış', 101), { key: 'ArrowUp' })
    await waitFor(() => expect(window.document.activeElement).toBe(cell('Satış', 100)))
  })

  it('adds a line with Ins on the last page, with nothing hidden', async () => {
    await open(large())
    search('SKU-7')

    fireEvent.keyDown(cell('Satış', 7), { key: 'Insert' })

    await waitFor(() => expect(drawn()).toEqual(range(101, 151)))
    expect(searchBox().value).toBe('')
    // The first field of the new line; the product's own box is a stand-in button here.
    expect(window.document.activeElement).toBe(cell('Satış', 151))
  })

  it('never deletes a line that is not drawn', async () => {
    const sent = await open(large())
    cell('Satış', 1).focus()
    next()

    fireEvent.click(window.document.querySelector<HTMLButtonElement>('.line-toolbar [aria-keyshortcuts="Delete"]')!)
    fireEvent.click(button(az['record.save']))

    await waitFor(() => expect(sent.some((request) => request.method === 'PUT')).toBe(true))
    expect(saved(sent).map((line) => line.productId)).toEqual(range(1, 150).filter((n) => n !== 101).map((n) => `p-${n}`))
  })
})
