import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { readFileSync } from 'node:fs'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { watchScrolling } from '../testingScroll'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { POST_TIMEOUT_MS, type PostingKind } from './api'
import { CountForm } from './CountForm'
import { StockPostingForm } from './StockPostingForm'

/**
 * GH #772: after a stock document is posted the page must read as finished (no yellow Post button, no wait cursor, nothing busy),
 * while a request is out it must say so, and a failed or silent one must give the form back with a reference to quote.
 */
vi.setConfig({ testTimeout: 15_000 })

vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null } }),
}))

vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    label,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    label: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <button type="button" aria-label={ariaLabel} disabled={disabled} onClick={() => onChange('p-1', 'Süd 1 L')}>
      {value ? label : '…'}
    </button>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({
    ariaLabel,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <select aria-label={ariaLabel} value={value} disabled={disabled} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const TRACE = '0af7651916cd43dd8448eb211c80319c'
const TRACEPARENT = `00-${TRACE}-b7ad6b7169203331-01`

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const posted = () => json(201, { documentId: 'd-1', movements: [] })

const draftCount = { id: 'c-1', warehouseId: 'w-1', status: 'draft', documentId: null, lines: [{ id: 'l-1', productId: 'p-1', countedQuantity: '7', expectedQuantity: null, difference: null }] }
const postedCount = { ...draftCount, status: 'posted', documentId: 'd-1', lines: [{ ...draftCount.lines[0], expectedQuantity: '10', difference: '-3' }] }

type Answer = () => Response | Promise<Response>

/** Answers `"METHOD /path"` from `answers` and everything else with 404; keeps every call. */
function stubApi(answers: Record<string, Answer>) {
  const calls: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      const route = `${init?.method ?? 'GET'} ${new URL(String(input), window.location.origin).pathname}`
      // The receipt form asks for the company's date; that read is not one of the calls a test counts.
      if (route === 'GET /api/identity/company/calendar') return Promise.resolve(json(200, { today: '2026-12-22' }))
      // The labels of a cost ask whether the company pays VAT (decision 195): not a call of the posting.
      if (route === 'GET /api/sales/vat-status') return Promise.resolve(json(200, { isVatPayer: true }))
      // The receipt form reads the company's currency for the question before posting: not a call of the posting.
      if (route === 'GET /api/identity/company') return Promise.resolve(json(200, { baseCurrency: 'AZN' }))
      // Before a count is posted, unposted documents are asked for: none, and not a call of the posting.
      if (route === 'POST /api/inventory/counts/unposted-documents') return Promise.resolve(json(200, { total: 0, documents: [] }))
      // And the open transfers of the warehouse (decision 57): none.
      if (route.endsWith('/open-transfers')) return Promise.resolve(json(200, []))
      calls.push(route)
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (route === 'GET /api/metadata/records/product') return Promise.resolve(json(200, { items: [], nextCursor: null }))
      if (route === 'GET /api/inventory/stock') return Promise.resolve(json(200, []))
      if (route === 'GET /api/inventory/stock/goods') return Promise.resolve(json(200, []))
      const answer = answers[route]
      if (!answer) return Promise.resolve(json(404, { title: 'Not stubbed' }))
      return Promise.resolve(answer())
    }),
  )
  return calls
}

function silentUntilAborted(calls: string[]) {
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).includes('/api/inventory/counts/unposted-documents')) return Promise.resolve(json(200, { total: 0, documents: [] }))
      if (String(input).includes('/open-transfers')) return Promise.resolve(json(200, []))
      // The warehouse read of the question (ERPCO-805): nothing there.
      if (String(input).includes('/api/metadata/records/product?')) return Promise.resolve(json(200, { items: [], nextCursor: null }))
      if (String(input).includes('/api/inventory/stock?')) return Promise.resolve(json(200, []))
      if (String(input).includes('/api/inventory/stock/goods?')) return Promise.resolve(json(200, []))
      calls.push(`${init?.method ?? 'GET'}`)
      return new Promise<Response>((_resolve, reject) =>
        init?.signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError'))),
      )
    }),
  )
}

function held() {
  let answer!: (response: Response) => void
  const response = new Promise<Response>((resolve) => (answer = resolve))
  return { response: () => response, answer }
}

const wrap = (node: React.ReactNode) => (
  <IntlProvider locale="az" messages={az} defaultLocale="en">
    <main>{node}</main>
  </IntlProvider>
)

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const toolbar = () => within(screen.getByRole('toolbar'))
const section = () => screen.getByRole('toolbar').closest('section')!
const dialog = () => screen.queryByRole('alertdialog')
const yes = () => fireEvent.click(within(dialog()!).getByRole('button', { name: az['journal.confirm.yes'] }))
// The trace id alone where the sentence already prints the server's code; `code · id` beside the app's own sentence.
const reference = `Dəstək üçün: ${TRACE}`

/** Neither off (`aria-disabled`) nor `disabled`, which is what shows the wait cursor. */
const isUsable = (button: HTMLElement) => !button.matches(':disabled') && button.getAttribute('aria-disabled') !== 'true'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.useRealTimers()
})
beforeEach(() => resetUnsavedChanges())

const PATH: Record<PostingKind, string> = {
  receipt: '/api/inventory/receipts',
  issue: '/api/inventory/issues',
  transfer: '/api/inventory/transfers',
}

function fillStock(kind: PostingKind) {
  type(kind === 'transfer' ? az['posting.from'] : az['form.field.warehouse'], 'w-1')
  if (kind === 'transfer') type(az['posting.to'], 'w-2')
  fireEvent.click(screen.getByLabelText('Məhsul (sətir 1)'))
  type(`${az['posting.quantity']} (sətir 1)`, '2,5')
  if (kind === 'receipt') type(`${az['posting.unitCost']} (sətir 1)`, '1,2')
}

function showStock(kind: PostingKind, onClose: () => void = () => {}) {
  render(wrap(<StockPostingForm kind={kind} onClose={onClose} />))
}

function postStockForm(kind: PostingKind, action: 'journal.action.post' | 'form.action.postClose' = 'journal.action.post', onClose?: () => void) {
  showStock(kind, onClose)
  fillStock(kind)
  fireEvent.click(toolbar().getByRole('button', { name: az[action] }))
  yes()
}

const maybe = (name: string) => toolbar().queryByRole('button', { name })
/** The buttons of a draft's posting: none of them belongs to a posted document. */
const expectNoPostingButtons = () => {
  for (const key of ['form.action.postClose', 'form.action.save', 'journal.action.post'] as const) expect(maybe(az[key])).toBeNull()
}

describe.each(['receipt', 'issue', 'transfer'] as const)('the %s form (GH #772)', (kind) => {
  it('has the document toolbar while a draft: post and close first, post, close, and save where drafts are kept (GH #883, ERPCO-832)', () => {
    showStock(kind)

    const postClose = toolbar().getByRole('button', { name: az['form.action.postClose'] })
    expect(postClose.className).toContain('primary')
    expect(postClose.getAttribute('aria-keyshortcuts')).toBe('Control+Enter')
    // The server keeps no draft of an issue.
    if (kind === 'issue') expect(maybe(az['form.action.save'])).toBeNull()
    else expect(toolbar().getByRole('button', { name: az['form.action.save'] }).getAttribute('aria-keyshortcuts')).toBe('Control+S')
    expect(isUsable(toolbar().getByRole('button', { name: az['journal.action.post'] }))).toBe(true)
    expect(toolbar().getByRole('button', { name: az['form.close'] }).getAttribute('aria-keyshortcuts')).toBe('Escape')
  })

  it('reads as finished after the post: no posting button is left, nothing is busy, New is the main action', async () => {
    stubApi({ [`POST ${PATH[kind]}`]: posted })
    postStockForm(kind)
    await screen.findByRole('status')

    expectNoPostingButtons()
    expect(toolbar().getByRole('button', { name: az['form.close'] })).toBeTruthy()
    expect(toolbar().getByRole('button', { name: `+ ${az['journal.action.create']}` }).className).toContain('primary')
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('says it is posting while the request is out, and a second press sends nothing', async () => {
    const request = held()
    const calls = stubApi({ [`POST ${PATH[kind]}`]: request.response as Answer })
    postStockForm(kind)

    expect(screen.getByText(az['posting.progress'])).toBeTruthy()
    expect(toolbar().getByRole('button', { name: az['journal.action.post'] }).matches(':disabled')).toBe(true)
    expect(toolbar().getByRole('button', { name: az['form.action.postClose'] }).matches(':disabled')).toBe(true)
    fireEvent.keyDown(window, { key: 'Enter', ctrlKey: true })
    expect(section().getAttribute('aria-busy')).toBe('true')
    fireEvent.click(toolbar().getByRole('button', { name: az['journal.action.post'] }))
    expect(dialog()).toBeNull()
    expect(calls.filter((call) => call.startsWith('POST'))).toHaveLength(1)

    request.answer(posted())
    await screen.findByRole('status')
    expect(screen.queryByText(az['posting.progress'])).toBeNull()
  })

  it.each([
    [500, { title: 'Server error', code: 'inventory.failed', traceId: TRACEPARENT }],
    [409, { title: 'Refused', code: 'inventory.insufficient_stock', traceId: TRACEPARENT }],
  ])('gives the form back after a %s, with the reference to quote', async (status, body) => {
    const quoted = status === 409 ? `Dəstək üçün: inventory.insufficient_stock · ${TRACE}` : reference
    stubApi({ [`POST ${PATH[kind]}`]: () => json(status, body) })
    postStockForm(kind)

    await screen.findByRole('alert')
    expect(document.querySelector('.problem-reference')!.textContent).toBe(quoted)
    expect(isUsable(toolbar().getByRole('button', { name: az['journal.action.post'] }))).toBe(true)
    expect(section().getAttribute('aria-busy')).toBe('false')
    expect(screen.queryByText(az['posting.progress'])).toBeNull()
  })

  it('gives the form back when the server stays silent, and says the outcome is unknown', async () => {
    vi.useFakeTimers()
    silentUntilAborted([])
    postStockForm(kind)
    expect(screen.getByText(az['posting.progress'])).toBeTruthy()

    await act(() => vi.advanceTimersByTimeAsync(POST_TIMEOUT_MS + 1))

    expect(screen.getByRole('alert').textContent).toContain('Serverdən aydın cavab gəlmədi')
    expect(isUsable(toolbar().getByRole('button', { name: az['journal.action.post'] }))).toBe(true)
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('closes after "post and close", once, with nothing left unsaved to ask about', async () => {
    const calls = stubApi({ [`POST ${PATH[kind]}`]: posted })
    const unsavedAtClose: boolean[] = []
    postStockForm(kind, 'form.action.postClose', () => unsavedAtClose.push(hasUnsavedChanges()))

    await vi.waitFor(() => expect(unsavedAtClose).toEqual([false]))
    expect(calls).toEqual([`POST ${PATH[kind]}`])
  })

  it.each([
    [500, { title: 'Server error', code: 'inventory.failed' }],
    [409, { title: 'Refused', code: 'inventory.insufficient_stock' }],
    [409, { title: 'Recorded', code: 'inventory.already_posted' }],
  ])('stays open after "post and close" when the answer is %s %o, so it can be read', async (status, body) => {
    stubApi({ [`POST ${PATH[kind]}`]: () => json(status, body) })
    const onClose = vi.fn()
    postStockForm(kind, 'form.action.postClose', onClose)

    await screen.findByRole('alert')
    expect(onClose).not.toHaveBeenCalled()
  })

  it('takes Ctrl+Enter as "post and close", asking first, and Esc as close', async () => {
    stubApi({ [`POST ${PATH[kind]}`]: posted })
    const onClose = vi.fn()
    showStock(kind, onClose)
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(onClose).toHaveBeenCalledTimes(1)

    fillStock(kind)
    fireEvent.keyDown(window, { key: 'Enter', ctrlKey: true })
    expect(dialog()).not.toBeNull()
    yes()

    await vi.waitFor(() => expect(onClose).toHaveBeenCalledTimes(2))
  })
})

describe('the count form (GH #772)', () => {
  const COUNTS = '/api/inventory/counts'
  /** A count's Yes waits for the unposted documents. */
  async function countYes() {
    await vi.waitFor(() => expect(within(dialog()!).getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] }).disabled).toBe(false))
    yes()
  }
  const post = () => toolbar().getByRole('button', { name: new RegExp(`^${az['journal.action.post']}$`) })
  const postClose = () => toolbar().getByRole('button', { name: new RegExp(`^${az['form.action.postClose']}`) })

  function fillCount() {
    type(az['form.field.warehouse'], 'w-1')
    fireEvent.click(screen.getByLabelText('Məhsul (sətir 1)'))
    type(`${az['count.counted']} (sətir 1)`, '7')
  }

  const routes = (post: Answer): Record<string, Answer> => ({
    [`POST ${COUNTS}`]: () => json(201, draftCount),
    [`POST ${COUNTS}/c-1/post`]: post,
  })

  // GH #42: a count books its difference, so the question says what a surplus and a shortage become.
  it('says before posting that the difference is booked as income or as an expense', () => {
    stubApi(routes(() => json(200, postedCount)))
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())

    expect(dialog()!.textContent).toContain('artıq qalan hissə orta maya dəyəri ilə gəlirə yazılır')
    expect(dialog()!.textContent).toContain('çatışmazlıq orta maya dəyəri ilə xərcə yazılır')
  })

  it('reads as finished after the post: no posting button is left, nothing is busy', async () => {
    stubApi(routes(() => json(200, postedCount)))
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()
    await screen.findByRole('columnheader', { name: az['count.difference'] })

    expectNoPostingButtons()
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('is not left busy by "post and close" when the parent keeps the form on screen', async () => {
    const onClose = vi.fn()
    stubApi(routes(() => json(200, postedCount)))
    render(wrap(<CountForm id={null} onClose={onClose} />))
    fillCount()
    fireEvent.click(postClose())
    await countYes()
    await vi.waitFor(() => expect(onClose).toHaveBeenCalled())

    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('says it is posting while the request is out, and a second press sends nothing', async () => {
    const request = held()
    const calls = stubApi(routes(request.response as Answer))
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()
    await screen.findByText(az['posting.progress'])

    expect(post().matches(':disabled')).toBe(true)
    // The progress shows before the request leaves: what is on screen is saved first.
    await waitFor(() => expect(calls.filter((call) => call === `POST ${COUNTS}/c-1/post`)).toHaveLength(1))
    fireEvent.click(post())
    expect(dialog()).toBeNull()
    expect(calls.filter((call) => call === `POST ${COUNTS}/c-1/post`)).toHaveLength(1)

    request.answer(json(200, postedCount))
    await screen.findByRole('columnheader', { name: az['count.difference'] })
  })

  it('gives the form back after a failed post, with the reference to quote', async () => {
    stubApi(routes(() => json(500, { title: 'Server error', code: 'inventory.failed', traceId: TRACEPARENT })))
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()

    await screen.findByRole('alert')
    expect(document.body.textContent).toContain(reference)
    expect(isUsable(post())).toBe(true)
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('brings a refused post into view (GH #946)', async () => {
    const view = watchScrolling()
    stubApi(routes(() => json(500, { title: 'Server error', code: 'inventory.failed', traceId: TRACEPARENT })))
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()

    const alert = await screen.findByRole('alert')
    expect(view.scrolled).toHaveBeenLastCalledWith(alert)
    view.restore()
  })

  it('gives the form back when the server stays silent, also when looking the count up stays silent', async () => {
    vi.useFakeTimers()
    silentUntilAborted([])
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()
    expect(screen.getByText(az['posting.progress'])).toBeTruthy()

    // The post is silent, then the look-up of the count is: each is cut off after its own 30 s.
    await act(() => vi.advanceTimersByTimeAsync(POST_TIMEOUT_MS + 1))
    await act(() => vi.advanceTimersByTimeAsync(POST_TIMEOUT_MS + 1))

    expect(screen.getByRole('alert')).toBeTruthy()
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  /** Creating the count answers; its post gets `postAnswer`; looking the count up answers `now`. */
  function countServer(postAnswer: (signal?: AbortSignal | null) => Promise<Response>, now: unknown) {
    const calls: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
        const route = `${init?.method ?? 'GET'} ${new URL(String(input), window.location.origin).pathname}`
        if (route === `POST ${COUNTS}/unposted-documents`) return Promise.resolve(json(200, { total: 0, documents: [] }))
        // The warehouse read of the question (ERPCO-805): nothing there.
        if (route === 'GET /api/metadata/records/product') return Promise.resolve(json(200, { items: [], nextCursor: null }))
        if (route === 'GET /api/inventory/stock') return Promise.resolve(json(200, []))
        if (route === 'GET /api/inventory/stock/goods') return Promise.resolve(json(200, []))
        calls.push(route)
        if (route === `POST ${COUNTS}`) return Promise.resolve(json(201, draftCount))
        if (route === `POST ${COUNTS}/c-1/post`) return postAnswer(init?.signal)
        if (route === `GET ${COUNTS}/c-1`) return Promise.resolve(json(200, now))
        return Promise.resolve(json(404, { title: 'Not stubbed' }))
      }),
    )
    return calls
  }

  it('shows a count whose answer was lost as posted when the server says it is, and never says "not posted"', async () => {
    vi.useFakeTimers()
    const calls = countServer(
      (signal) => new Promise((_resolve, reject) => signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')))),
      postedCount,
    )
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()

    await act(() => vi.advanceTimersByTimeAsync(POST_TIMEOUT_MS + 1))

    expect(calls).toContain(`GET ${COUNTS}/c-1`)
    expect(screen.getByRole('columnheader', { name: az['count.difference'] })).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expectNoPostingButtons()
    expect(section().getAttribute('aria-busy')).toBe('false')
  })

  it('shows a count as posted when a server fault hid that it was, and "post and close" still closes', async () => {
    const onClose = vi.fn()
    countServer(() => Promise.resolve(json(500, { title: 'Server error', code: 'inventory.failed', traceId: TRACEPARENT })), postedCount)
    render(wrap(<CountForm id={null} onClose={onClose} />))
    fillCount()
    fireEvent.click(postClose())
    await countYes()

    await vi.waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('treats the refusal "count already posted" as posted, not as a failure', async () => {
    countServer(() => Promise.resolve(json(409, { title: 'Posted', code: 'inventory.count_posted', traceId: TRACEPARENT })), postedCount)
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()

    await screen.findByRole('columnheader', { name: az['count.difference'] })
    expect(screen.queryByRole('alert')).toBeNull()
    expectNoPostingButtons()
  })

  it('still asks for another try while the server holds a draft', async () => {
    countServer(() => Promise.resolve(json(500, { title: 'Server error', code: 'inventory.failed', traceId: TRACEPARENT })), draftCount)
    render(wrap(<CountForm id={null} onClose={() => {}} />))
    fillCount()
    fireEvent.click(post())
    await countYes()

    await screen.findByRole('alert')
    expect(document.body.textContent).toContain(reference)
    expect(isUsable(post())).toBe(true)
  })
})


describe('the stylesheet (GH #772)', () => {
  const css = readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8')
  const rule = (selector: string) => {
    const start = css.indexOf(`\n${selector} {`)
    expect(start, `${selector} is in components.css`).toBeGreaterThan(-1)
    return css.slice(start, css.indexOf('}', start))
  }

  it('shows the wait cursor only while a request is out, never on a button that is off', () => {
    expect(rule('.journal-button:disabled')).not.toContain('cursor: progress')
    expect(rule("[aria-busy='true'] .journal-button:disabled")).toContain('cursor: progress')
  })

  it('does not keep the yellow fill on a main action that is off', () => {
    expect(rule('.journal-button.primary:disabled')).toContain('background: var(--sunken)')
  })
})
