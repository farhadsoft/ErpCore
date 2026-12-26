import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { StatusBar } from '../../components/StatusBar'
import { WindowContext } from '../../components/windowContext'
import az from '../../locales/az.json'
import { resetUnsavedChanges } from '../../unsaved'
import type { PriceDocument, PriceDocumentStatus } from './api'
import { PriceSetting } from './PriceSetting'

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

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PriceSetting />
    </IntlProvider>,
  )
}

/** The screen in a window that can be left and returned to: each call of the result is one return. */
function showInWindow() {
  const screenAt = (visit: number) => (
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <WindowContext.Provider value={{ key: 'priceSetting', shown: true, visit }}>
        <PriceSetting />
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
          <PriceSetting />
        </main>
        <StatusBar />
      </IntlProvider>,
    )

    const bar = await screen.findByRole('list', { name: az['status.shortcuts'] })

    await waitFor(() => expect(bar.textContent).toContain(`Del${az['status.deleteDraft']}`))
    expect(bar.textContent).not.toContain(az['status.markRow'])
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
    expect(screen.getByText(az['record.refusal.catalog.price_setting.in_use'])).toBeTruthy()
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

  it('posts again after past dates are switched on for a date the server refused', async () => {
    let allowPastDates = false
    stubServer(
      (request) => {
        if (request.path === '/api/catalog/price-settings') return json({ allowPastDates })
        if (request.path.endsWith('/post')) return json({ code: 'catalog.price_date_past' }, 422)
        return undefined
      },
      // Yesterday: the server counts in UTC, so only it can refuse this day.
      document('draft', { documentDate: '2026-12-23' }),
    )
    const comeBack = showInWindow()
    await openStored()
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

  it('reads the current prices again when the window is returned to', async () => {
    const sent = stubServer(undefined, document('draft'))
    const comeBack = showInWindow()
    await openStored()
    const reads = () => sent.filter((request) => request.path === '/api/catalog/price-setting/current-prices').length
    await waitFor(() => expect(reads()).toBe(1))

    comeBack()

    await waitFor(() => expect(reads()).toBe(2))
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
