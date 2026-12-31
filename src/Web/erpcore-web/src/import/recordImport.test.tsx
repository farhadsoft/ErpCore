import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { rememberSession, resetSessionHold } from '../auth/sessionHold'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from '../pages/EntityPage'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'

/* Plan F PR 1: products and customers from a file. */

vi.setConfig({ testTimeout: 15_000 })

let permissions: string[] = ['*']
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions } }),
}))

const words = az as Record<string, string>
const PRODUCTS = '/api/metadata/records/product/import'
const CUSTOMERS = '/api/metadata/records/customer/import'
const CSV = 'Kod,Ad\nDT-1,Detal\n'

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const problem = (status: number, code: string, more: object = {}) => json(status, { title: 'Refused', status, code, ...more })

const definition = (name: string) => ({
  name,
  label: { en: name },
  fields: [
    { name: name === 'product' ? 'code' : 'taxId', type: 'string', label: { en: 'Key', az: name === 'product' ? 'Kod' : 'VÖEN' } },
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    {
      name: 'unit',
      type: 'enum',
      label: { en: 'Unit', az: 'Vahid' },
      options: [{ value: 'C62', label: { en: 'Piece', az: 'Ədəd' } }],
    },
  ],
})

type Row = Record<string, unknown>
const row = (number: number, outcome: string, more: Row = {}): Row => ({
  number,
  outcome,
  name: `Ad ${number}`,
  key: `K-${number}`,
  existing: null,
  errors: [],
  ...more,
})
/** As the server sends them: by the file's rows. */
const mixed = [
  row(2, 'new'),
  row(3, 'existing', { existing: { id: 'p-9', isActive: false, markedForDeletion: true } }),
  row(4, 'invalid', { errors: [{ field: 'unit', column: 3, code: 'catalog.unit_invalid', message: 'Unknown unit.', typed: 'vedrə', allowed: ['C62', 'KGM'] }] }),
  row(5, 'new'),
  row(6, 'invalid', {
    key: null,
    errors: [
      { field: 'code', column: 1, code: 'metadata.import_duplicate_row', message: 'Repeated.', rows: [2, 6] },
      { field: 'name', column: 2, code: 'metadata.record_invalid', message: 'Bad.', rules: [{ rule: 'required' }] },
      { field: null, column: 7, code: 'metadata.something_later', message: 'A later rule.' },
    ],
  }),
]
const answer = (applied: boolean, rows: Row[]) => {
  const count = (outcome: string) => rows.filter((each) => each.outcome === outcome).length
  return {
    applied,
    counts: applied
      ? { created: count('created'), skipped: count('skipped'), failed: count('failed'), total: rows.length }
      : { new: count('new'), existing: count('existing'), invalid: count('invalid'), total: rows.length },
    rows,
  }
}
const clean = [row(2, 'new'), row(3, 'existing', { existing: { id: 'p-9', isActive: true, markedForDeletion: false } })]
const written = [row(2, 'created'), row(3, 'skipped', { existing: { id: 'p-9', isActive: true, markedForDeletion: false } })]

type Sent = { path: string; query: string; body: string; type: string | null }
let sent: Sent[] = []
let got: string[] = []
let check: () => Response | Promise<Response>
let apply: () => Response | Promise<Response>
/** What the server reads the columns as, and the queries it was asked with. */
let look: (query: URLSearchParams) => Response
let looked: URLSearchParams[] = []

beforeEach(() => {
  permissions = ['*']
  resetUnsavedChanges()
  localStorage.clear()
  sent = []
  got = []
  check = () => json(200, answer(false, clean))
  apply = () => json(200, answer(true, written))
  look = () => json(404, { title: 'Not stubbed' })
  looked = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      if (init?.method === 'POST' && url.pathname.endsWith('/import/columns')) {
        looked.push(url.searchParams)
        return look(url.searchParams)
      }
      if (init?.method === 'POST' && url.pathname.endsWith('/import')) {
        sent.push({
          path: url.pathname,
          query: url.search,
          body: new TextDecoder().decode(init.body as ArrayBuffer),
          type: new Headers(init.headers).get('Content-Type'),
        })
        return url.searchParams.get('apply') === 'true' ? apply() : check()
      }
      got.push(url.pathname + url.search)
      if (url.pathname.endsWith('/import/template')) return new Response('xlsx')
      const entity = /\/api\/metadata\/entities\/(\w+)$/.exec(url.pathname)
      if (entity) return json(200, definition(entity[1]))
      if (url.pathname.startsWith('/api/metadata/records/')) return json(200, { items: [], nextCursor: null })
      if (url.pathname.endsWith('/company/calendar')) return json(200, { today: '2025-03-17' })
      if (url.pathname === '/api/catalog/price-lists') return json(200, [])
      if (url.pathname === '/api/catalog/product-groups/assign') return json(400, { code: 'catalog.group_assignment_invalid' })
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  resetSessionHold()
  vi.unstubAllGlobals()
})

const plain = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim()
const starts = (key: string) => new RegExp(`^${words[key].replace(/[()]/g, '\\$&')}`)

async function open(entity: 'product' | 'customer' = 'product') {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows>
        <EntityPage entity={entity} />
      </InWindows>
    </IntlProvider>,
  )
  fireEvent.click(await screen.findByRole('button', { name: words['import.button'] }))
  return screen.getByRole('dialog')
}

const choose = (name = 'mallar.csv', content = CSV) =>
  fireEvent.change(screen.getByLabelText(words['import.choose']), { target: { files: [new File([content], name)] } })

const table = () => screen.findByRole('table', { name: words['import.rows'] })
const bodyRows = async () => within(await table()).getAllByRole('row').slice(1).map(plain)
const load = () => screen.getByRole('button', { name: starts('import.load') })
const off = () => load().getAttribute('aria-disabled') === 'true' || (load() as HTMLButtonElement).disabled
const confirm = () => {
  fireEvent.click(load())
  fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: words['journal.confirm.yes'] }))
}
const counts = () => plain(screen.getByRole('list', { name: words['import.counts'] }))
const applies = () => sent.filter((each) => each.query === '?apply=true')

describe('products and customers from a file', () => {
  it('offers the button only on the product and customer lists, and only to who may write', async () => {
    for (const [entity, held, offered] of [
      ['product', ['catalog.read', 'catalog.write'], true],
      ['product', ['catalog.read'], false],
      ['customer', ['parties.read', 'parties.write'], true],
      ['supplier', ['*'], false],
    ] as const) {
      permissions = [...held]
      render(
        <IntlProvider locale="az" messages={az} defaultLocale="en">
          <InWindows>
            <EntityPage entity={entity} />
          </InWindows>
        </IntlProvider>,
      )
      // The list is headed as its menu item is (GH #1692).
      await screen.findByRole('heading', { name: az[`nav.item.${entity}s`] })
      expect(screen.queryByRole('button', { name: words['import.button'] }) !== null, `${entity} ${held.join()}`).toBe(offered)
      cleanup()
    }
  })

  it('downloads the template in the language of the screen', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    await open()
    fireEvent.click(screen.getByRole('button', { name: words['import.template'] }))
    await waitFor(() => expect(click).toHaveBeenCalled())
    expect(got).toContain(`${PRODUCTS}/template?language=az`)
    click.mockRestore()
  })

  it('names a repeated article before the load and in the question to load (decision 188)', async () => {
    const holders = [{ id: 'p-7', code: 'DT-7', name: 'Detal 7', markedForDeletion: true }]
    const warnings = [
      { field: 'article', column: 3, code: 'catalog.article_taken', message: 'Taken.', products: holders, total: 2 },
      { field: 'article', column: 3, code: 'catalog.article_in_file', message: 'Twice.', rows: [4] },
    ]
    check = () => json(200, answer(false, [row(2, 'new'), row(3, 'new', { warnings })]))
    await open()
    choose()

    const shown = await bodyRows()
    // The warned row comes first among the rows of its outcome.
    expect(shown.map((each) => Number(/^\d+/.exec(each)![0]))).toEqual([3, 2])
    expect(shown[0]).toContain('DT-7, Detal 7 (silinməyə işarələnib); və daha 1')
    expect(shown[0]).toContain(words['import.row.articleInFile'].replace('{rows}', '4'))
    expect(screen.getByText(words['import.banner.warned'].replace('{count}', '1'))).toBeTruthy()
    expect(off()).toBe(false)
    fireEvent.click(load())
    expect(screen.getByRole('alertdialog').textContent).toContain(`${words['import.detail.warned']}1`)
  })

  it('says of a refused row which article it carries and what to do (decision 174)', async () => {
    const holders = [{ id: 'p-7', code: 'DT-7', name: 'Detal 7', markedForDeletion: false }]
    const errors = [
      { field: 'article', column: 3, code: 'catalog.article_taken', message: 'Taken.', products: holders, total: 1, article: 'ab-1' },
      { field: 'article', column: 3, code: 'catalog.article_in_file', message: 'Twice.', rows: [4], article: 'ab-1' },
    ]
    check = () => json(200, answer(false, [row(3, 'invalid', { errors })]))
    await open()
    choose()

    const [shown] = await bodyRows()
    expect(shown).toContain(words['import.row.articleRefused'].replace('{article}', 'ab-1').replace('{products}', 'DT-7, Detal 7'))
    expect(shown).toContain(words['import.row.articleInFileRefused'].replace('{article}', 'ab-1').replace('{rows}', '4'))
  })

  it('says how many more rows repeat an article than the server names', async () => {
    const warnings = [{ field: 'article', column: 3, code: 'catalog.article_in_file', message: 'Twice.', rows: [3, 4], total: 1999 }]
    check = () => json(200, answer(false, [row(2, 'new', { warnings })]))
    await open()
    choose()

    const [shown] = await bodyRows()
    const more = words['product.article.more'].replace('{count}', '1997')
    expect(shown).toContain(words['import.row.articleInFile'].replace('{rows}', `3, 4, ${more}`))
  })

  it('checks the chosen file and shows bad rows first, then new, then existing, each with its reason', async () => {
    check = () => json(200, answer(false, mixed))
    await open()
    choose()

    const shown = await bodyRows()
    expect(shown.map((each) => Number(/^\d+/.exec(each)![0]))).toEqual([4, 6, 2, 5, 3])
    expect(counts()).toBe(`${words['import.outcome.invalid']}2${words['import.outcome.new']}2${words['import.outcome.existing']}1`)
    // What the file says, and what it may say: by name, or by code where the definition has no name.
    expect(shown[0]).toContain(
      [
        words['record.refusal.catalog.unit_invalid'],
        words['import.row.typed'].replace('{value}', 'vedrə'),
        words['import.row.allowed'].replace('{values}', 'Ədəd, KGM'),
      ].join(' '),
    )
    // The other rows that repeat it, not its own number.
    expect(shown[1]).toContain(words['import.row.duplicate.product'].replace('{rows}', '2'))
    expect(shown[1]).toContain(words['record.rule.required'])
    expect(shown[1]).toContain('A later rule. (metadata.something_later)')
    expect(shown[4]).toContain(words['import.existing.product'])
    expect(shown[4]).toContain(words['import.existing.marked'])
    expect(shown[4]).toContain(words['import.existing.inactive'])
    expect(sent).toEqual([{ path: PRODUCTS, query: '', body: CSV, type: 'text/csv' }])
  })

  it('names the groups a load will create, and after it the groups it created', async () => {
    const groups = ['Divar kağızı', 'Divar kağızı / 0.53 x 10 m']
    check = () => json(200, { ...answer(false, clean), newGroups: groups })
    apply = () => json(200, { ...answer(true, written), newGroups: groups })
    await open()
    choose()
    await table()
    const listed = (key: string) => within(screen.getByRole('list', { name: words[key] })).getAllByRole('listitem').map(plain)

    expect(listed('import.groups.new')).toEqual(groups)
    confirm()

    await screen.findByText(words['import.done'])
    expect(listed('import.groups.made')).toEqual(groups)
    expect(screen.queryByRole('list', { name: words['import.groups.new'] })).toBeNull()
  })

  it('does not load while a row is bad, and says why', async () => {
    check = () => json(200, answer(false, mixed))
    await open()
    choose()
    await table()

    expect(off()).toBe(true)
    expect(screen.getByText(words['import.off.bad'])).toBeTruthy()
    expect(screen.getByText(words['import.banner.bad'])).toBeTruthy()
    fireEvent.click(load())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(applies()).toEqual([])
  })

  it.each([
    ['import.off.nothingNew', [row(2, 'existing', { existing: { id: 'p-9', isActive: true, markedForDeletion: false } })]],
    ['import.off.noRows', [] as Row[]],
  ])('does not load when there is nothing new: %s', async (reason, rows) => {
    check = () => json(200, answer(false, rows))
    await open()
    choose()
    await screen.findByText(words[reason])
    expect(off()).toBe(true)
  })

  it('asks before loading, sends the file it checked, and leads back to the list', async () => {
    await open()
    choose()
    await table()
    expect(off()).toBe(false)
    fireEvent.click(load())
    const question = screen.getByRole('alertdialog')
    expect(plain(question)).toContain('1 məhsul yüklənsin?')
    expect(plain(question)).toContain('mallar.csv')
    expect(applies()).toEqual([])
    fireEvent.click(within(question).getByRole('button', { name: words['journal.confirm.yes'] }))

    await screen.findByText(words['import.done'])
    expect(applies()).toEqual([{ path: PRODUCTS, query: '?apply=true', body: CSV, type: 'text/csv' }])
    expect(counts()).toBe(`${words['import.outcome.created']}1${words['import.outcome.skipped']}1${words['import.outcome.failed']}0`)

    const lists = () => got.filter((path) => /\/records\/product(\?|$)/.test(path)).length
    const before = lists()
    fireEvent.click(screen.getByRole('button', { name: words['import.back'] }))
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(lists()).toBeGreaterThan(before))
  })

  it('cannot be closed while it loads', async () => {
    let finish: (response: Response) => void = () => undefined
    apply = () => new Promise<Response>((resolve) => (finish = resolve))
    await open()
    choose()
    await table()
    confirm()

    await screen.findByText(words['import.loading'])
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })
    expect(screen.getByRole('dialog')).toBeTruthy()
    expect(screen.queryByRole('button', { name: words['select.close'] })).toBeNull()

    finish(json(200, answer(true, written)))
    await screen.findByText(words['import.done'])
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('shows the rows a load was refused for, with nothing written and Load off', async () => {
    apply = () => {
      const refused = answer(false, [mixed[2], mixed[0]])
      return problem(422, 'metadata.import_rows_invalid', { counts: refused.counts, rows: refused.rows })
    }
    await open()
    choose()
    await table()
    confirm()

    await screen.findByText(words['import.banner.refused'])
    expect((await bodyRows())[0]).toContain(words['record.refusal.catalog.unit_invalid'])
    expect(off()).toBe(true)
  })

  it.each([
    ['the server stopped', () => problem(500, 'metadata.import_stopped', { row: 7 })],
    ['the answer was lost', () => Promise.reject(new TypeError('Failed to fetch'))],
  ])('when a load ends half way (%s) it says so and checks the same file again', async (_, ending) => {
    apply = ending
    await open()
    choose()
    await table()
    confirm()

    await screen.findByText(words['import.banner.stopped'])
    expect(screen.queryByRole('button', { name: starts('import.load') })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: words['import.checkAgain'] }))
    await table()
    expect(sent.map((each) => [each.query, each.body])).toEqual([['', CSV], ['?apply=true', CSV], ['', CSV]])
  })

  it('reloads the list when it is closed after a load that ended half way, and gives the reference for support', async () => {
    const trace = '0af7651916cd43dd8448eb211c80319c'
    apply = () => problem(500, 'metadata.import_stopped', { row: 7, traceId: `00-${trace}-b7ad6b7169203331-01` })
    await open()
    choose()
    await table()
    confirm()

    const banner = await screen.findByText(words['import.banner.stopped'], { exact: false })
    expect(plain(banner)).toContain(`[metadata.import_stopped · ${trace}]`)
    const lists = () => got.filter((path) => /\/records\/product(\?|$)/.test(path)).length
    const before = lists()
    // The foot's button; the title's cross has the same name.
    fireEvent.click(screen.getByText(words['form.close'], { selector: 'button' }))
    await waitFor(() => expect(lists()).toBeGreaterThan(before))
  })

  it('names the column that refuses the whole file and lets another be chosen', async () => {
    check = () =>
      problem(400, 'metadata.import_header_invalid', { columns: [{ column: 3, header: 'Barkod', field: null, problem: 'unknown' }] })
    const dialog = await open()
    choose('barkod.csv')

    await waitFor(() => expect(plain(dialog)).toContain('«Barkod»'))
    expect(plain(dialog)).toContain('barkod.csv')
    check = () => json(200, answer(false, clean))
    choose('mallar.csv')
    await table()
  })

  it.each([
    [problem(415, 'metadata.import_type_unsupported'), 'import.refusal.type'],
    [problem(400, 'metadata.import_not_utf8'), 'import.refusal.notUtf8'],
    [problem(409, 'metadata.import_running'), 'import.refusal.running.product'],
    [problem(409, 'metadata.import_busy'), 'import.refusal.busy'],
    // A check that the server stopped says so in the app language (it wrote nothing).
    [problem(500, 'metadata.import_stopped', { row: 7 }), 'import.refusal.stopped'],
    [problem(403, 'metadata.forbidden'), 'record.refusal.metadata.forbidden'],
  ])('words a refused file: %#', async (response, key) => {
    check = () => response.clone()
    await open()
    choose()
    await screen.findByText(words[key])
  })

  it('does not send a file that is too large or of another kind', async () => {
    await open()
    choose('mallar.xlsm')
    await screen.findByText(words['import.refusal.type'])
    choose('mallar.csv', 'x'.repeat(2 * 1024 * 1024 + 1))
    await screen.findByText(words['import.refusal.tooLarge'])
    expect(sent).toEqual([])
  })

  it('loads customers by their tax ID', async () => {
    await open('customer')
    choose('musteriler.xlsx')
    const head = within(await table()).getAllByRole('columnheader').map(plain)
    expect(head).toEqual([words['import.column.row'], words['import.column.outcome'], 'Ad', 'VÖEN', words['import.column.reason']])
    expect(sent[0]).toMatchObject({ path: CUSTOMERS, type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' })
    fireEvent.click(load())
    expect(plain(screen.getByRole('alertdialog'))).toContain('1 müştəri yüklənsin?')
  })

  /** The page was loaded for company t-a; `answer` is what the host says when the load asks who is signed in. */
  async function loadAfter(answer: () => Response) {
    await open()
    choose()
    await table()
    rememberSession({ userId: 'u-1', tenantId: 't-a' } as never)
    const base = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => (String(input) === '/bff/user' ? answer() : base(input, init))),
    )
    confirm()
    await waitFor(() => expect(screen.queryByText(words['import.loading'])).toBeNull())
  }

  const lists = () => got.filter((path) => /\/records\/product(\?|$)/.test(path)).length

  /** Nothing was written: the preview stays, no screen says otherwise, and closing does not reload the list. */
  async function nothingWasWritten() {
    expect(await table()).toBeTruthy()
    expect(screen.queryByText(words['import.banner.stopped'], { exact: false })).toBeNull()
    expect(off()).toBe(false)
    const before = lists()
    fireEvent.click(screen.getByRole('button', { name: words['journal.confirm.cancel'] }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(lists()).toBe(before)
  }

  it.each([
    ['another company', () => json(200, { userId: 'u-1', tenantId: 't-b' })],
    ['signed out', () => json(401, {})],
  ])('a load that never left (%s) does not say rows may be written', async (_, answer) => {
    await loadAfter(answer)
    expect(applies()).toEqual([])
    expect(screen.queryByRole('alert')).toBeNull()
    await nothingWasWritten()
  })

  it('a load whose session check the server could not answer says so, and that nothing more', async () => {
    await loadAfter(() => json(500, {}))
    expect(applies()).toEqual([])
    expect(plain(screen.getByRole('alert'))).toBe(words['problem.generic'])
    await nothingWasWritten()
  })

  it.each([
    [
      'no answer',
      () => {
        throw new TypeError('Failed to fetch')
      },
    ],
    ['a page instead of an answer', () => new Response('<!doctype html>', { status: 200 })],
  ])('a load whose session check got %s was never sent, and does not say rows may be written', async (_, answer) => {
    await loadAfter(answer)
    expect(applies()).toEqual([])
    expect(plain(screen.getByRole('alert'))).toBe(words['problem.generic'])
    await nothingWasWritten()
  })

  it('a load refused for its antiforgery token, with no answer to who is signed in, wrote nothing', async () => {
    apply = () => json(400, { code: 'bff.antiforgery' })
    await open()
    choose()
    await table()
    // Who is signed in is asked before the load, which is answered, and again after the refusal, which is not.
    rememberSession({ userId: 'u-1', tenantId: 't-a' } as never)
    const base = globalThis.fetch
    let asked = 0
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        if (String(input) !== '/bff/user') return base(input, init)
        asked += 1
        if (asked === 1) return json(200, { userId: 'u-1', tenantId: 't-a' })
        throw new TypeError('Failed to fetch')
      }),
    )
    confirm()
    await waitFor(() => expect(screen.queryByText(words['import.loading'])).toBeNull())
    expect(asked).toBe(2)
    await nothingWasWritten()
  })

  it('a load answered with 401 wrote nothing', async () => {
    apply = () => json(401, {})
    await open()
    choose()
    await table()
    confirm()
    await waitFor(() => expect(screen.queryByText(words['import.loading'])).toBeNull())
    await nothingWasWritten()
  })

  it('draws the choose step: two links and one outlined button with the upload mark, the bounds kept under a refused file', async () => {
    check = () => problem(415, 'metadata.import_type_unsupported')
    await open()
    const picker = () => screen.getByRole('button', { name: words['import.choose'] })
    expect(screen.getByRole('button', { name: words['import.template'] }).className).toBe('link-button')
    expect(picker().className).toBe('journal-button import-pick')
    expect(picker().querySelector('svg')).toBeTruthy()

    choose()
    const banner = await screen.findByRole('alert')
    expect(banner.className).toBe('state-error import-problem')
    expect(banner.querySelector('svg')).toBeTruthy()
    const name = screen.getByText('mallar.csv')
    expect(name.closest('p')!.querySelector('svg')).toBeTruthy()
    expect(name.closest('p')).toBe(picker().closest('p'))
    expect(screen.getByText(words['import.limit'])).toBeTruthy()
  })

  it('draws the bad rows red, under the counts, and another file as a link', async () => {
    check = () => json(200, answer(false, mixed))
    await open()
    choose()
    await table()
    const banner = screen.getByRole('alert')
    expect(banner.className).toBe('state-error import-problem')
    const list = screen.getByRole('list', { name: words['import.counts'] })
    expect(list.compareDocumentPosition(banner) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(banner.compareDocumentPosition(await table()) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(screen.getByRole('button', { name: words['import.another'] }).className).toBe('link-button import-another')
  })

  it('draws a load that stopped red', async () => {
    apply = () => problem(500, 'metadata.import_stopped', { row: 7 })
    await open()
    choose()
    await table()
    confirm()
    expect((await screen.findByRole('alert')).className).toBe('state-error import-problem')
  })
})

/* ERPCO-960: which column of the file is which field. */
describe('matching the columns of a file', () => {
  const fields = [
    { name: 'code', label: 'Kod', needed: false },
    { name: 'name', label: 'Ad', needed: true },
    { name: 'unit', label: 'Vahid', needed: false, options: [{ value: 'C62', label: 'Ədəd' }] },
  ]
  const column = (number: number, header: string, more: object = {}) => ({
    column: number,
    header,
    samples: ['1'],
    elsewhere: [],
    ...more,
  })
  const found = (columns: object[], vocabulary: object[] = []) =>
    json(200, { rows: 2, columns, fields, words: vocabulary, wordCount: vocabulary.length })
  const unknownHeaders = () =>
    problem(400, 'metadata.import_header_invalid', { columns: [{ column: 1, header: 'Mal', problem: 'unknown' }] })

  const pick = (name: string, value: string) => fireEvent.change(screen.getByRole('combobox', { name }), { target: { value } })
  const run = () =>
    screen.getByRole<HTMLButtonElement>('button', { name: words['columnMatch.check'].replace('{count}', '2') })
  const said = () => screen.queryAllByRole('listitem').map(plain)
  const queries = () => sent.map((each) => new URLSearchParams(each.query))

  it('asks about headers it does not know, and sends the answer with the check and the load', async () => {
    check = () => (sent.at(-1)!.query.includes('columns=') ? json(200, answer(false, clean)) : unknownHeaders())
    look = () =>
      found([
        column(1, 'Mal', { field: 'name' }),
        column(2, 'Nömrə', { problem: 'ambiguous' }),
        column(3, 'Satış', { problem: 'unknown', elsewhere: ['prices'] }),
      ])
    await open()
    choose()

    await screen.findByRole('table', { name: words['columnMatch.columns'] })
    expect(looked[0].get('language')).toBe('az')
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Mal' }).value).toBe('name')
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Nömrə' }).value).toBe('')
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Satış' }).value).toBe('-')
    expect(screen.getByText(words['columnMatch.elsewhere.prices'])).toBeTruthy()
    expect(said()).toEqual([words['columnMatch.problem.unchosen'].replace('{column}', 'Nömrə')])
    expect(run().disabled).toBe(true)

    pick('Nömrə', 'code')
    expect(said()).toEqual([])
    fireEvent.click(run())
    await table()
    expect(queries().at(-1)!.get('columns')).toBe('1:name,2:code,3:-')

    confirm()
    await waitFor(() => expect(sent.some((each) => each.query.includes('apply=true'))).toBe(true))
    const loadedWith = queries().at(-1)!
    expect([loadedWith.get('apply'), loadedWith.get('columns')]).toEqual(['true', '1:name,2:code,3:-'])
  })

  it('says at once a needed field with no column and a field chosen twice', async () => {
    check = () => unknownHeaders()
    look = () => found([column(1, 'Mal', { problem: 'unknown' }), column(2, 'Kodu', { problem: 'unknown' })])
    await open()
    choose()
    await screen.findByRole('table', { name: words['columnMatch.columns'] })

    pick('Mal', 'code')
    pick('Kodu', 'code')
    expect(said()).toEqual([
      words['columnMatch.problem.twice'].replace('{field}', 'Kod').replace('{columns}', '«Mal», «Kodu»'),
      words['columnMatch.problem.needed'].replace('{field}', 'Ad'),
    ])
    expect(run().disabled).toBe(true)
    pick('Mal', 'name')
    expect(said()).toEqual([])
    expect(run().disabled).toBe(false)
  })

  it('tells two columns with one header apart by their place', async () => {
    check = () => unknownHeaders()
    look = () => found([column(1, 'Mal', { problem: 'unknown' }), column(2, 'Mal', { problem: 'unknown' })])
    await open()
    choose()
    await screen.findByRole('table', { name: words['columnMatch.columns'] })
    const named = (place: number) => `Mal (${words['import.columnNumber'].replace('{number}', String(place))})`

    pick(named(1), 'code')
    pick(named(2), 'code')
    expect(said()[0]).toBe(
      words['columnMatch.problem.twice'].replace('{field}', 'Kod').replace('{columns}', `«${named(1)}», «${named(2)}»`),
    )
  })

  it('asks what a word of the file means and sends it with the check', async () => {
    const unknownWord = [
      row(2, 'invalid', {
        errors: [{ field: 'unit', column: 2, code: 'catalog.unit_invalid', message: 'Unknown.', typed: 'vedrə', allowed: ['C62'] }],
      }),
    ]
    check = () => json(200, answer(false, sent.at(-1)!.query.includes('word=') ? clean : unknownWord))
    look = () =>
      found(
        [column(1, 'Ad', { field: 'name' }), column(2, 'Vahid', { field: 'unit' })],
        [{ field: 'unit', word: 'vedrə', value: null, rows: 1 }],
      )
    await open()
    choose()

    const name = words['columnMatch.word'].replace('{word}', 'vedrə').replace('{field}', 'Vahid').replace('{rows}', '1')
    const word = await screen.findByRole<HTMLSelectElement>('combobox', { name })
    pick(name, 'C62')
    expect(word.value).toBe('C62')
    fireEvent.click(run())
    await table()
    expect(queries().at(-1)!.getAll('word')).toEqual(['unit:C62:vedrə'])
  })

  it('reads the words again when a column is given to a field with choices, and drops them when it is taken away', async () => {
    check = () => unknownHeaders()
    look = (query) =>
      query.get('columns')?.includes('2:unit')
        ? found([], [{ field: 'unit', word: 'dənə', value: 'C62', rows: 2 }])
        : found([column(1, 'Ad', { field: 'name' }), column(2, 'Ölçü', { problem: 'unknown' })])
    await open()
    choose()
    await screen.findByRole('table', { name: words['columnMatch.columns'] })
    expect(screen.queryByRole('heading', { name: words['columnMatch.words'] })).toBeNull()

    pick('Ölçü', 'unit')
    await screen.findByRole('heading', { name: words['columnMatch.words'] })
    expect(looked.at(-1)!.get('columns')).toBe('1:name,2:unit')
    pick('Ölçü', '-')
    expect(screen.queryByRole('heading', { name: words['columnMatch.words'] })).toBeNull()
  })

  it('goes back from a checked file to its columns', async () => {
    look = () => found([column(1, 'Kod', { field: 'code' }), column(2, 'Ad', { field: 'name' })])
    await open()
    choose()
    await table()
    expect(looked).toEqual([])
    fireEvent.click(screen.getByRole('button', { name: words['columnMatch.change'] }))
    await screen.findByRole('table', { name: words['columnMatch.columns'] })
    pick('Kod', '-')
    fireEvent.click(run())
    await table()
    expect(queries().at(-1)!.get('columns')).toBe('1:-,2:name')
  })
})
