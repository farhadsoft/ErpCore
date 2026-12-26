import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { VatTab } from './VatTab'

/* Settings > Tax: the VAT registration card (GH #89) against a fake that keeps the history and the products. */

const session = vi.hoisted(() => ({ permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

const TODAY = '2026-12-25'

type Entry = { id: string; effectiveFrom: string; isVatPayer: boolean; recordedAt: string; recordedBy: string | null; replaced: boolean }
type Product = { id: string; code: string; name: string; version: number }

type Server = {
  history: Entry[]
  products: Product[]
  currency: string
  /** Products another user changed meanwhile. */
  taken: string[]
  /** The next record request is saved and its answer is lost. */
  loseAnswer: boolean
  records: { key: string | null; body: unknown }[]
  changes: unknown[]
  /** A country with no "not subject" rate (UA, DE). */
  noNotSubject: boolean
  /** The next rate change is applied and its answer is lost, or is refused. */
  changeFails: 'lost' | 'refused' | null
  /** How many of the next product list requests fail. */
  listFails: number
}

let server: Server

const entry = (effectiveFrom: string, isVatPayer: boolean, over: Partial<Entry> = {}): Entry => ({
  id: `e-${effectiveFrom}-${String(isVatPayer)}`,
  effectiveFrom,
  isVatPayer,
  recordedAt: '2026-12-22T10:14:00Z',
  recordedBy: 'u-1',
  replaced: false,
  ...over,
})

const product = (code: string, name: string): Product => ({ id: `p-${code}`, code, name, version: 1 })

/** The row in force on a day: the latest effective date, and of one date the last recorded. */
function inForce(day: string) {
  return [...server.history]
    .filter((row) => row.effectiveFrom <= day && !row.replaced)
    .sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom))[0]
}

function today() {
  const now = inForce(TODAY)
  const payer = now?.isVatPayer ?? true
  const next = [...server.history]
    .filter((row) => row.effectiveFrom > TODAY && row.isVatPayer !== payer && !row.replaced)
    .sort((a, b) => a.effectiveFrom.localeCompare(b.effectiveFrom))[0]
  return {
    today: TODAY,
    isVatPayer: payer,
    since: now?.effectiveFrom ?? null,
    nextChange: next ? { effectiveFrom: next.effectiveFrom, isVatPayer: next.isVatPayer } : null,
  }
}

const rates = () => {
  const locked = !today().isVatPayer && !server.noNotSubject
  const list = [
    { code: '18', percent: 18, category: 'Taxable', label: 'ƏDV 18%', validFrom: '2001-01-01', validTo: null, isEnabled: true, isDefault: false },
    { code: 'zw', percent: 0, category: 'Exempt', label: 'Azad', validFrom: '2001-01-01', validTo: null, isEnabled: true, isDefault: false },
    { code: 'np', percent: 0, category: 'NotSubject', label: 'Cəlb olunmayan', validFrom: '2001-01-01', validTo: null, isEnabled: true, isDefault: locked },
  ]
  return server.noNotSubject ? list.filter((rate) => rate.category !== 'NotSubject') : list
}

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': status < 400 ? 'application/json' : 'application/problem+json' },
  })

function fetchFake(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  const url = new URL(String(input instanceof Request ? input.url : input), 'http://localhost')
  const method = init?.method ?? 'GET'
  const path = url.pathname

  if (path === '/api/sales/vat-status') return Promise.resolve(json(200, today()))
  if (path === '/api/sales/vat-statuses' && method === 'GET') {
    return Promise.resolve(json(200, [...server.history].sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom))))
  }

  if (path === '/api/sales/vat-statuses') {
    const body = JSON.parse(String(init?.body)) as { effectiveFrom: string; isVatPayer: boolean }
    const key = new Headers(init?.headers).get('Idempotency-Key')
    const repeat = server.records.some((record) => record.key === key)
    server.records.push({ key, body })
    if (!repeat) {
      for (const row of server.history) if (row.effectiveFrom === body.effectiveFrom) row.replaced = true
      server.history.push(entry(body.effectiveFrom, body.isVatPayer, { id: `e-${server.records.length}` }))
    }

    if (server.loseAnswer) {
      server.loseAnswer = false
      return Promise.reject(new TypeError('Failed to fetch'))
    }

    return Promise.resolve(json(201, server.history.at(-1)))
  }

  if (path === '/api/catalog/products/not-subject') {
    if (server.listFails > 0) {
      server.listFails -= 1
      return Promise.resolve(json(500, { title: 'The list broke.', code: 'test.broke' }))
    }
    const search = (url.searchParams.get('search') ?? '').toLowerCase()
    const after = url.searchParams.get('after') ?? ''
    const matching = server.products.filter((one) => `${one.code} ${one.name}`.toLowerCase().includes(search))
    const rest = matching.filter((one) => one.code > after)
    const items = rest.slice(0, 3)
    return Promise.resolve(
      json(200, { total: matching.length, items, next: rest.length > items.length ? items.at(-1)!.code : null }),
    )
  }

  if (path === '/api/catalog/products/vat-rate') {
    const body = JSON.parse(String(init?.body)) as {
      products?: { id: string; version: number }[]
      all?: boolean
      except?: string[]
    }
    server.changes.push(body)
    if (server.changeFails === 'refused') {
      return Promise.resolve(json(409, { title: 'The change was refused.', code: 'test.refused' }))
    }
    const chosen = body.all
      ? server.products.filter((one) => !body.except?.includes(one.id))
      : server.products.filter((one) => body.products?.some((seen) => seen.id === one.id))
    const done = chosen.filter((one) => !server.taken.includes(one.id))
    server.products = server.products.filter((one) => !done.includes(one))
    if (server.changeFails === 'lost') return Promise.reject(new TypeError('Failed to fetch'))
    const notChanged = chosen
      .filter((one) => server.taken.includes(one.id))
      .map((one) => ({ id: one.id, code: one.code, name: one.name, reason: 'catalog.product_changed' }))
    return Promise.resolve(json(200, { changed: done.length, notChanged }))
  }

  if (path === '/api/catalog/vat-rates') return Promise.resolve(json(200, rates()))
  if (path === '/api/identity/members') return Promise.resolve(json(200, [{ userId: 'u-1', email: 'admin@demo.example.com' }]))
  if (path === '/api/identity/company') return Promise.resolve(json(200, { name: 'Demo', baseCurrency: server.currency }))
  return Promise.resolve(json(404, { title: 'unexpected', code: 'test.unexpected' }))
}

beforeEach(() => {
  session.permissions = ['*']
  server = { history: [], products: [], currency: 'AZN', taken: [], loseAnswer: false, records: [], changes: [], noNotSubject: false, changeFails: null, listFails: 0 }
  vi.stubGlobal('fetch', vi.fn(fetchFake))
})

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  vi.unstubAllGlobals()
})

async function open() {
  render(
    <LocaleProvider initialLocale="en" initialMessages={en}>
      <VatTab />
    </LocaleProvider>,
  )
  const card = await screen.findByRole('region', { name: 'VAT registration' })
  await within(card).findByText('VAT payer:')
  return card
}

const dialog = () => screen.getByRole('dialog', { name: 'Change VAT status' })

describe('the VAT registration card', () => {
  it('labels every cell of a tax rate, so a phone can stack each rate as a card', async () => {
    await open()

    const table = await screen.findByRole('table')
    expect(table.hasAttribute('data-cards')).toBe(true)
    const cells = [...table.querySelectorAll('tbody tr')[0].querySelectorAll('td')]
    expect(cells.map((cell) => [cell.dataset.card, cell.dataset.label])).toEqual([
      ['cell', 'Offered'],
      ['cell', 'Rate'],
      ['cell', 'Name'],
      ['cell', 'Category'],
      ['cell', 'Default'],
    ])
  })

  it('says that a company with nothing recorded counts as a payer, and offers no product list', async () => {
    server.products = [product('A-1', 'Paint')]
    const card = await open()

    expect(within(card).getByText('Yes')).toBeTruthy()
    expect(within(card).getByText('Nothing is recorded: the company counts as a VAT payer.')).toBeTruthy()
    expect(within(card).getByText('The company’s tax ID is required to post an invoice.')).toBeTruthy()
    expect(within(card).queryByText(/Products still at/)).toBeNull()
    expect(await screen.findByText('No default VAT rate is chosen. Choose one for new products and save.')).toBeTruthy()
    expect((await axe.run(card)).violations).toEqual([])
  })

  it('shows a non-payer: since when, what documents look like, the history with names, and locked default rates', async () => {
    server.history = [entry('2000-01-01', false)]
    const card = await open()

    expect(within(card).getByText('No', { selector: 'strong' })).toBeTruthy()
    expect(within(card).getAllByText('from the beginning').length).toBeGreaterThan(0)
    expect(within(card).getByText('An invoice can be posted without the company’s tax ID.')).toBeTruthy()
    expect(within(card).queryByText('The company’s tax ID is required to post an invoice.')).toBeNull()
    expect(await within(card).findByText('admin@demo.example.com')).toBeTruthy()
    expect(
      await screen.findByText('The company is not a VAT payer: the default rate is “not subject” and cannot be changed.'),
    ).toBeTruthy()
    for (const radio of screen.getAllByRole('radio', { name: /: default$/ })) expect(radio).toHaveProperty('disabled', true)
  })

  it('says nothing about posting without a tax ID to a company of another country', async () => {
    server.currency = 'PLN'
    server.history = [entry('2000-01-01', false)]
    const card = await open()

    await within(card).findByText('The company’s tax ID is required to post an invoice.')
    expect(within(card).queryByText('An invoice can be posted without the company’s tax ID.')).toBeNull()
    expect(within(card).queryByText(/Hesab-faktura/)).toBeNull()
  })

  it('gives a member who may not change the status no button and no history', async () => {
    session.permissions = ['catalog.read']
    server.history = [entry('2000-01-01', false)]
    const card = await open()

    expect(within(card).getByText('Only the company’s administrator can change the status.')).toBeTruthy()
    expect(within(card).queryByRole('button', { name: 'Change status' })).toBeNull()
    expect(within(card).queryByRole('table')).toBeNull()
  })

  it('records a change with the date and a key, warns about a past date, and shows the new status', async () => {
    const card = await open()
    fireEvent.click(within(card).getByRole('button', { name: 'Change status' }))

    expect(within(dialog()).getByRole('radio', { name: 'Not a VAT payer' })).toHaveProperty('checked', true)
    const date = within(dialog()).getByLabelText(/From which date/) as HTMLInputElement
    expect(date.value).toBe(TODAY)
    fireEvent.change(date, { target: { value: '2026-12-01' } })
    expect(
      within(dialog()).getByText(
        'The date is in the past: documents posted since then do not change. VAT shown on them stays payable.',
      ),
    ).toBeTruthy()
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Save' }))

    await within(card).findByText('since 2026-12-01')
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(server.records).toHaveLength(1)
    expect(server.records[0].body).toEqual({ effectiveFrom: '2026-12-01', isVatPayer: false })
    expect(server.records[0].key).toBeTruthy()
    // The rates are read again: the default is now locked.
    expect(await screen.findByText(/the default rate is “not subject”/)).toBeTruthy()
  })

  it('records "from the beginning" as 2000-01-01 and says only what then holds', async () => {
    const card = await open()
    fireEvent.click(within(card).getByRole('button', { name: 'Change status' }))
    fireEvent.click(within(dialog()).getByRole('checkbox', { name: /From the beginning/ }))

    expect(within(dialog()).getByLabelText(/From which date/)).toHaveProperty('disabled', true)
    expect(within(dialog()).getByText('Posted documents do not change.')).toBeTruthy()
    expect(within(dialog()).queryByText(/must be saved again/)).toBeNull()
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Save' }))

    await within(card).findByText('No', { selector: 'strong' })
    expect(server.records[0].body).toEqual({ effectiveFrom: '2000-01-01', isVatPayer: false })
  })

  it('keeps the dialog after a lost answer, shows the history again, and repeats with the same key', async () => {
    server.loseAnswer = true
    const card = await open()
    fireEvent.click(within(card).getByRole('button', { name: 'Change status' }))
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Save' }))

    expect(await within(dialog()).findByText(/It is not known whether it was recorded/)).toBeTruthy()
    // The page behind is read again (a modal hides it from the accessibility tree).
    await waitFor(() => expect(card.querySelector('.vat-pill')!.textContent).toBe('No'))
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(server.records).toHaveLength(2)
    expect(server.records[1].key).toBe(server.records[0].key)
    expect(server.history).toHaveLength(1)
  })

  it('offers a payer the products left at "not subject", all ticked, and changes all but the one left out', async () => {
    server.history = [entry(TODAY, true)]
    server.products = ['A-1', 'A-2', 'A-3', 'A-4', 'A-5'].map((code) => product(code, `Goods ${code}`))
    const card = await open()

    expect(await within(card).findByText('Products still at “not subject to VAT”: 5')).toBeTruthy()
    expect(within(card).getByRole('checkbox', { name: 'Select all (5)' })).toHaveProperty('checked', true)
    fireEvent.click(within(card).getByRole('checkbox', { name: 'Goods A-2' }))
    fireEvent.click(within(card).getByRole('button', { name: 'Load more (2)' }))
    expect(await within(card).findByRole('checkbox', { name: 'Goods A-5' })).toHaveProperty('checked', true)

    fireEvent.click(within(card).getByRole('button', { name: 'Change selected (4)' }))
    const question = screen.getByRole('alertdialog', { name: 'Change the products’ VAT rate?' })
    expect(server.changes).toEqual([])
    fireEvent.click(within(question).getByRole('button', { name: 'Yes' }))

    expect(await within(card).findByText('VAT rate of 4 products is now 18%.')).toBeTruthy()
    expect(server.changes).toEqual([{ vatRate: '18', all: true, except: ['p-A-2'] }])
    expect(await within(card).findByText('Products still at “not subject to VAT”: 1')).toBeTruthy()
    // What was left out stays, unticked.
    expect(within(card).getByRole('checkbox', { name: 'Goods A-2' })).toHaveProperty('checked', false)
  })

  it('sends the ticked products with the versions read, and names how many another user changed', async () => {
    server.history = [entry(TODAY, true)]
    server.products = [product('A-1', 'Paint'), product('A-2', 'Glue')]
    server.taken = ['p-A-2']
    const card = await open()
    await within(card).findByRole('checkbox', { name: 'Paint' })

    fireEvent.click(within(card).getByRole('checkbox', { name: 'Select all (2)' }))
    expect(within(card).getByRole('button', { name: 'Change selected (0)' })).toHaveProperty('disabled', true)
    fireEvent.click(within(card).getByRole('checkbox', { name: 'Paint' }))
    fireEvent.click(within(card).getByRole('checkbox', { name: 'Glue' }))
    fireEvent.click(within(card).getByRole('button', { name: 'Change selected (2)' }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Yes' }))

    expect(
      await within(card).findByText('1 product was not changed. The list is refreshed.'),
    ).toBeTruthy()
    expect(within(card).getByText('A-2 Glue: another user changed it meanwhile.')).toBeTruthy()
    expect(server.changes).toEqual([
      { vatRate: '18', products: [{ id: 'p-A-1', version: 1 }, { id: 'p-A-2', version: 1 }] },
    ])
  })

  it('locks no default rate for a non-payer of a country without a "not subject" rate', async () => {
    server.noNotSubject = true
    server.currency = 'UAH'
    server.history = [entry('2000-01-01', false)]
    await open()

    const radios = await screen.findAllByRole('radio', { name: /: default$/ })
    for (const radio of radios) expect(radio).toHaveProperty('disabled', false)
    expect(screen.queryByText(/the default rate is “not subject”/)).toBeNull()
  })

  it('shows "not subject" as the default once the status locks it, whatever was ticked but not saved', async () => {
    const card = await open()
    fireEvent.click(await screen.findByRole('radio', { name: 'ƏDV 18%: default' }))
    fireEvent.click(within(card).getByRole('button', { name: 'Change status' }))
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Save' }))

    expect(await screen.findByText(/the default rate is “not subject”/)).toBeTruthy()
    expect(screen.getByRole('radio', { name: 'Cəlb olunmayan: default' })).toHaveProperty('checked', true)
    expect(screen.getByRole('radio', { name: 'ƏDV 18%: default' })).toHaveProperty('checked', false)
  })

  async function changeAll(card: HTMLElement) {
    fireEvent.click(await within(card).findByRole('button', { name: /^Change selected/ }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Yes' }))
  }

  it('after a lost answer to a rate change says so, ticks nothing and reads the list again', async () => {
    server.history = [entry(TODAY, true)]
    server.products = [product('A-1', 'Paint'), product('A-2', 'Glue')]
    server.taken = ['p-A-2']
    server.changeFails = 'lost'
    const card = await open()
    await changeAll(card)

    expect(await within(card).findByText(/It is not known whether/)).toBeTruthy()
    await waitFor(() => expect(within(card).queryByRole('checkbox', { name: 'Paint' })).toBeNull())
    expect(within(card).getByRole('checkbox', { name: 'Glue' })).toHaveProperty('checked', false)
  })

  it('after a refused rate change shows why and keeps what was ticked', async () => {
    server.history = [entry(TODAY, true)]
    server.products = [product('A-1', 'Paint')]
    server.changeFails = 'refused'
    const card = await open()
    await changeAll(card)

    expect(await within(card).findByText(/The change was refused\./)).toBeTruthy()
    expect(within(card).getByRole('checkbox', { name: 'Paint' })).toHaveProperty('checked', true)
  })

  it('shows no count after a failed first load of the products, and loads them on Retry', async () => {
    server.history = [entry(TODAY, true)]
    server.products = [product('A-1', 'Paint')]
    server.listFails = 1
    const card = await open()

    expect(await within(card).findByText(/The list broke\./)).toBeTruthy()
    expect(within(card).queryByText(/Products still at/)).toBeNull()
    fireEvent.click(within(card).getByRole('button', { name: 'Try again' }))

    expect(await within(card).findByRole('checkbox', { name: 'Paint' })).toBeTruthy()
    expect(within(card).queryByText(/The list broke\./)).toBeNull()
  })

  it('drops a failed search once a later one succeeds', async () => {
    server.history = [entry(TODAY, true)]
    server.products = Array.from({ length: 11 }, (_, at) => product(`A-${at + 10}`, `Goods ${at + 10}`))
    const card = await open()
    const search = await within(card).findByRole('searchbox')

    server.listFails = 2
    fireEvent.change(search, { target: { value: 'Goods 1' } })
    expect(await within(card).findByText(/The list broke\./)).toBeTruthy()
    fireEvent.change(search, { target: { value: 'Goods 12' } })

    await waitFor(() => expect(within(card).queryByText(/The list broke\./)).toBeNull())
    expect(await within(card).findByRole('checkbox', { name: 'Goods 12' })).toBeTruthy()
  })

  it('offers the list before a recorded future payer date and says those invoices still carry no VAT', async () => {
    server.history = [entry('2000-01-01', false), entry('2027-01-01', true)]
    server.products = [product('A-1', 'Paint')]
    const card = await open()

    expect(within(card).getByText('From 2027-01-01: VAT payer.')).toBeTruthy()
    expect(
      await within(card).findByText('You can change the rates now: invoices dated before 2027-01-01 still carry no VAT.'),
    ).toBeTruthy()
  })
})
