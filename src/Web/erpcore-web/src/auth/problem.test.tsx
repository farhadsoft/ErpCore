import { cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react'
import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { exportAuditEntries } from '../audit/api'
import { LoadError } from '../components/states'
import { useProblemDetail, useProblemTitle } from '../i18n/useProblemTitle'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { getJson } from '../journal/api'
import en from '../locales/en.json'
import { inviteMember } from '../members/api'
import { readJson, ProblemError } from '../metadata/api'
import { getDashboard } from '../reporting/api'
import { saveInventorySettings } from '../settings/api'
import { failure } from '../sales/api'
import { ForbiddenError } from './apiFetch'
import { codeOf, readProblemBody, traceIdOf, traceIdOfCause } from './problem'

const ID = '4bf92f3577b34da6a3ce929d0e0e4736'
const FULL = `00-${ID}-00f067aa0ba902b7-01`

/** What a Development host puts into a problem body and a proxy puts into an error page: none of it may reach the screen. */
const MARKERS = [
  'at ErpCore.Modules.Sales.SalesService.Post(Line 42)',
  'Npgsql.PostgresException: 23505 duplicate key',
  'SELECT * FROM sales.documents WHERE secret',
  '01a2863e-e6c7-783d-9e79-5a1bf052fb41',
  'Bearer eyJhbGciOiJSUzI1NiJ9',
  'Set-Cookie: .AspNetCore.Session=abc',
  'System.InvalidOperationException',
  '/api/sales/documents/secret-path',
]

const problem = (status: number, body: unknown, type = 'application/problem+json') =>
  new Response(typeof body === 'string' ? body : JSON.stringify(body), { status, headers: { 'content-type': type } })

let requested: string[] = []
const answer = (response: Response) =>
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string) => {
      requested.push(String(input))
      return response.clone()
    }),
  )

beforeEach(() => {
  requested = []
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const caught = async (run: () => Promise<unknown>): Promise<unknown> => {
  try {
    await run()
  } catch (cause) {
    return cause
  }
  throw new Error('the call did not fail')
}

describe('the trace id of a problem response (ERPCO-189 PR 2, rule S8)', () => {
  it('takes the 32 hex digits of a valid traceparent', () => {
    expect(traceIdOf(FULL)).toBe(ID)
  })

  it.each([
    ['a script', '<script>alert(1)</script>'],
    ['31 hex digits', `00-${ID.slice(1)}-00f067aa0ba902b7-01`],
    ['33 hex digits', `00-${ID}0-00f067aa0ba902b7-01`],
    ['an all-zero trace', `00-${'0'.repeat(32)}-00f067aa0ba902b7-01`],
    ['an all-zero span', `00-${ID}-${'0'.repeat(16)}-01`],
    ['200 characters', 'a'.repeat(200)],
    ['upper case', FULL.toUpperCase()],
    ['the bare id (the server sends the full form)', ID],
    ['a trailing line', `${FULL}\n<b>`],
    ['a number', 12345],
    ['nothing', undefined],
  ])('shows nothing for %s', (_name, value) => {
    expect(traceIdOf(value)).toBeUndefined()
  })

  it('is checked again where it is shown', () => {
    expect(traceIdOfCause({ traceId: ID })).toBe(ID)
    expect(traceIdOfCause({ traceId: '<img src=x>' })).toBeUndefined()
    expect(traceIdOfCause({ traceId: ID.toUpperCase() })).toBeUndefined()
    expect(traceIdOfCause(null)).toBeUndefined()
  })

  it('shows a code only when it is letters, digits, dots and underscores', () => {
    expect(codeOf('sales.invoice_posted')).toBe('sales.invoice_posted')
    expect(codeOf('<b>x</b>')).toBeUndefined()
    expect(codeOf('a'.repeat(129))).toBeUndefined()
  })
})

describe('every API file reads the same problem', () => {
  const body = { title: 'Nope.', code: 'x.refused', traceId: FULL }
  const calls: [string, () => Promise<unknown>][] = [
    ['journal', () => getJson('/api/ledger/x')],
    ['audit export', () => exportAuditEntries({} as never, 'csv')],
    ['settings', () => saveInventorySettings({} as never)],
    ['members', () => inviteMember('a@example.com', [])],
    ['reporting', () => getDashboard()],
    ['metadata', async () => readJson(await fetch('/api/metadata/x'))],
    ['sales', async () => {
      throw await failure(await fetch('/api/sales/x'))
    }],
  ]

  it.each(calls)('%s: a 4xx carries code and trace id', async (_name, run) => {
    answer(problem(409, body))

    const cause = await caught(run)

    expect(cause).toBeInstanceOf(ProblemError)
    expect((cause as ProblemError).code).toBe('x.refused')
    expect((cause as ProblemError).traceId).toBe(ID)
  })

  it.each(calls)('%s: a text/html 502 carries no code, no id and none of the page', async (_name, run) => {
    answer(problem(502, `<html><body>${MARKERS.join(' ')}</body></html>`, 'text/html'))

    const cause = (await caught(run)) as ProblemError

    expect(cause.code).toBeUndefined()
    expect(cause.traceId).toBeUndefined()
    for (const marker of MARKERS) expect(cause.message).not.toContain(marker)
  })

  it('a 403 carries code and trace id too', async () => {
    answer(problem(403, body))

    const cause = await caught(() => getJson('/api/ledger/x'))

    expect(cause).toBeInstanceOf(ForbiddenError)
    expect((cause as ForbiddenError).traceId).toBe(ID)
    expect((cause as ForbiddenError).code).toBe('x.refused')
  })

  it('ignores the title of a 5xx, which can be an exception name', async () => {
    const read = await readProblemBody(problem(500, { title: 'System.InvalidOperationException', traceId: FULL }))

    expect(read.title).toBe('HTTP 500')
    expect(read.traceId).toBe(ID)
  })

  it('keeps the title of a 5xx that carries a code: the server\'s own refusal', async () => {
    const read = await readProblemBody(problem(500, { title: 'The stored document failed its integrity check.', code: 'sales.document_integrity', traceId: FULL }))

    expect(read.title).toBe('The stored document failed its integrity check.')
    expect(read.code).toBe('sales.document_integrity')
  })
})

function Refusal({ cause }: { cause: ProblemError }) {
  const say = useProblemDetail()
  return <LoadError text={say(cause).text} cause={cause} />
}

const show = (node: ReactNode) =>
  render(
    <IntlProvider locale="en" messages={en}>
      {node}
    </IntlProvider>,
  )

describe('what the screen shows of a problem', () => {
  it.each([500, 409])('shows the id and none of the markers a %s body, its title, detail and exception hold (T1)', async (status) => {
    answer(
      problem(status, {
        title: status === 500 ? 'System.InvalidOperationException' : 'Nope.',
        code: status === 500 ? undefined : 'x.refused',
        detail: MARKERS.join(' | '),
        instance: '/api/sales/documents/secret-path',
        type: 'urn:problem:Npgsql.PostgresException',
        exception: { details: MARKERS.join(' '), headers: { Authorization: [MARKERS[4]] }, path: MARKERS[7] },
        tracestate: MARKERS[5],
        traceId: FULL,
      }),
    )
    const cause = (await caught(() => getJson('/api/ledger/x'))) as ProblemError

    show(<Refusal cause={cause} />)

    expect(document.body.textContent).toContain(ID)
    for (const marker of MARKERS) expect(document.body.textContent).not.toContain(marker)
    if (status === 500) expect(document.body.textContent).toContain(en['problem.generic'])
  })

  it('shows no id, as text only, when the id is not a valid one (T2)', async () => {
    answer(problem(409, { title: 'Nope.', code: 'x.refused', traceId: '<img src=x onerror=alert(1)>' }))
    const cause = (await caught(() => getJson('/api/ledger/x'))) as ProblemError

    show(<Refusal cause={cause} />)

    expect(document.querySelector('img')).toBeNull()
    expect(document.body.textContent).not.toContain('onerror')
    expect(screen.queryByRole('button', { name: en['state.details.copy'] })).toBeNull()
  })

  it('says one generic sentence for a 502 page and shows none of it (T3)', async () => {
    answer(problem(502, `<html>${MARKERS.join(' ')}</html>`, 'text/html'))
    const cause = (await caught(() => getJson('/api/ledger/x'))) as ProblemError

    show(<Refusal cause={cause} />)

    expect(document.body.textContent).toContain(en['problem.generic'])
    for (const marker of MARKERS) expect(document.body.textContent).not.toContain(marker)
  })

  it('puts the id nowhere else: not in a request, in storage or in the console (T4)', async () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem')
    const consoles = (['log', 'info', 'warn', 'error', 'debug'] as const).map((level) => vi.spyOn(console, level).mockImplementation(() => undefined))
    answer(problem(500, { traceId: FULL }))
    const cause = (await caught(() => getJson('/api/ledger/x'))) as ProblemError

    show(<Refusal cause={cause} />)

    expect(requested.join(' ')).not.toContain(ID)
    expect(setItem).not.toHaveBeenCalled()
    expect(JSON.stringify({ ...localStorage })).not.toContain(ID)
    expect(JSON.stringify({ ...sessionStorage })).not.toContain(ID)
    for (const spy of consoles) expect(spy).not.toHaveBeenCalled()
    expect(document.querySelector(`a[href*="${ID}"]`)).toBeNull()
  })

  it('has no console call in any source file of the app (T4, the grep)', () => {
    const files: string[] = []
    const walk = (dir: string) => {
      for (const name of readdirSync(dir)) {
        const path = join(dir, name)
        if (statSync(path).isDirectory()) walk(path)
        else if (/\.(ts|tsx)$/.test(name) && !/\.test\.tsx?$/.test(name)) files.push(path)
      }
    }
    walk(join(process.cwd(), 'src'))

    const offenders = files.filter((file) => /\bconsole\s*\./.test(readFileSync(file, 'utf8')))

    expect(files.length).toBeGreaterThan(100)
    expect(offenders).toEqual([])
  })

  it('copies the id and nothing else, and tells the user to give it to support, never to post it (T5)', async () => {
    const writeText = vi.fn(async () => undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    answer(problem(409, { title: 'Nope.', code: 'x.refused', detail: MARKERS[0], traceId: FULL }))
    const cause = (await caught(() => getJson('/api/ledger/x'))) as ProblemError

    show(<Refusal cause={cause} />)
    fireEvent.click(screen.getByRole('button', { name: en['state.details.copy'] }))

    await waitFor(() => expect(writeText).toHaveBeenCalledOnce())
    expect(writeText).toHaveBeenCalledWith(ID)
    expect(await screen.findByRole('button', { name: en['state.details.copied'] })).toBeTruthy()
    expect(document.body.textContent).toContain(en['state.details.support'])
    expect(en['state.details.support']).not.toMatch(/\b(post|share) it\b(?! publicly)/i)
  })
})

describe('the reference after a sentence (plan 189 v2, web)', () => {
  const wrapper = ({ children }: { children: ReactNode }) => (
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      {children}
    </IntlProvider>
  )
  const withId = (status: number, code: string | undefined, errors: Record<string, string[]> = {}) =>
    new ProblemError(status, 'Server title.', code, errors, undefined, {}, undefined, ID)

  it('keeps code · id apart from the app\'s own sentence, and says the code once beside the server\'s title (GH #814)', () => {
    const { result } = renderHook(() => ({ title: useProblemTitle(), detail: useProblemDetail() }), { wrapper })

    expect(result.current.title(withId(409, 'sales.invoice_posted'))).toBe(`${en['refusal.sales.invoice_posted' as keyof typeof en]} [sales.invoice_posted · ${ID}]`)
    expect(result.current.title(withId(409, 'x.unknown'))).toBe(`Server title. (x.unknown) [${ID}]`)
    expect(result.current.detail(withId(409, 'sales.invoice_posted'))).toEqual({ text: en['refusal.sales.invoice_posted' as keyof typeof en], reference: `sales.invoice_posted · ${ID}` })
    expect(result.current.detail(withId(409, 'x.unknown'))).toEqual({ text: 'Server title. (x.unknown)', reference: ID })
  })

  it('adds no reference beside field messages, and none when the answer had no valid id', () => {
    const { result } = renderHook(() => useProblemDetail(), { wrapper })

    expect(result.current(withId(400, 'x.invalid', { '/name': ['Too long.'] }))).toEqual({ text: 'Server title. Too long. (x.invalid)' })
    expect(result.current(new ProblemError(409, 'Server title.', 'x.unknown', {}))).toEqual({ text: 'Server title. (x.unknown)' })
  })

  it('words a stock shortage and a 5xx in the app language, and adds the reference to both', () => {
    const { result } = renderHook(() => useProblemDetail(), { wrapper })
    const shortage = new ProblemError(409, 't', 'inventory.insufficient_stock', {}, { productCode: 'P1', productName: 'Pen', available: '1', requested: '2' }, {}, undefined, ID)

    expect(result.current(shortage).reference).toBe(`inventory.insufficient_stock · ${ID}`)
    expect(result.current(shortage).text).not.toContain('[')
    expect(result.current(withId(500, undefined))).toEqual({ text: en['problem.generic'], reference: ID })
  })

  it('leaves the brackets out of a shortage whose product has no code (GH #967)', () => {
    const { result } = renderHook(() => useProblemDetail(), { wrapper })
    const shortage = new ProblemError(409, 't', 'inventory.insufficient_stock', {}, { productCode: '', productName: 'Pen', available: '1', requested: '2' })

    expect(result.current(shortage).text).toContain('Not enough stock of Pen: 1 available, 2 requested.')
  })

  it('adds it on the record page too, a 403 included', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper })

    expect(result.current.text(withId(409, 'x.unknown'))).toBe(`Server title. [x.unknown · ${ID}]`)
    expect(result.current.text(new ForbiddenError('Access denied', undefined, ID))).toBe(`Access denied [${ID}]`)
    expect(result.current.text(withId(502, undefined))).toBe(`${en['problem.generic']} [${ID}]`)
  })
})
