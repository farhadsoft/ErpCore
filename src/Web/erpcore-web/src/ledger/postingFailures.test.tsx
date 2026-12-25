import axe from 'axe-core'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { PostingFailures } from './PostingFailures'

const session = vi.hoisted(() => ({ permissions: ['ledger.read', 'ledger.manage'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const failure = (extra: object = {}) => ({
  id: 'f-1',
  sourceType: 'payments.payment',
  sourceEventId: '0197-source',
  errorCode: 'ledger.account_inactive',
  errorMessage: 'Account 223 is not active.',
  occurredAt: '2026-12-01T09:05:00Z',
  resolvedAt: null,
  ...extra,
})

function stubApi(answer: (url: URL, method: string) => Response | Promise<Response>) {
  const asked: { url: URL; method: string }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      asked.push({ url, method })
      return answer(url, method)
    }),
  )
  return asked
}

function show(locale = 'az', messages: Record<string, string> = az) {
  render(
    <IntlProvider locale={locale} messages={messages} defaultLocale="en">
      <main>
        <PostingFailures />
      </main>
    </IntlProvider>,
  )
}

describe('posting failures (ERPCO-253)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    session.permissions = ['ledger.read', 'ledger.manage']
  })

  it('shows what was refused and why, with no retry for who may only read', async () => {
    session.permissions = ['ledger.read']
    const asked = stubApi(() => json([failure()]))
    show()

    const table = await screen.findByRole('table')

    expect(table.textContent).toContain(az['ledger.source.payment'])
    expect(table.textContent).toContain('Account 223 is not active.')
    expect(table.textContent).toContain('ledger.account_inactive')
    expect(table.textContent).toContain('0197-source')
    expect(table.textContent).toContain(az['postingFailures.open'])
    expect(screen.queryByRole('button')).toBeNull()
    expect(asked.map((request) => `${request.method} ${request.url.pathname}${request.url.search}`)).toEqual([
      'GET /api/ledger/posting-failures?unresolved=true',
    ])
  })

  it('calls a failure that is still open "Otwarty" in Polish, not the command "Otwórz" (ERPCO-674)', async () => {
    session.permissions = ['ledger.read']
    stubApi(() => json([failure()]))
    show('pl', pl)

    const table = await screen.findByRole('table')

    expect(screen.getByRole('cell', { name: 'Otwarty' })).toBeTruthy()
    expect(table.textContent).not.toContain('Otwórz')
  })

  it('asks for the resolved ones too when told to', async () => {
    const asked = stubApi((url) =>
      json(url.searchParams.get('unresolved') === 'true' ? [] : [failure({ resolvedAt: '2026-12-02T10:00:00Z' })]),
    )
    show()
    expect(await screen.findByText(az['postingFailures.noneOpen'])).toBeTruthy()

    fireEvent.click(screen.getByRole('checkbox', { name: az['postingFailures.showResolved'] }))

    expect((await screen.findByRole('table')).textContent).toContain('Həll olunub: 02.12.2026')
    expect(asked.at(-1)!.url.search).toBe('?unresolved=false')
  })

  it('posts them all again with one click, says how many were posted and reads the list again', async () => {
    let answerRetry: (response: Response) => void = () => {}
    let retried = false
    const asked = stubApi((_, method) => {
      if (method === 'GET') return json(retried ? [failure({ id: 'f-2', sourceEventId: '0197-second' })] : [failure(), failure({ id: 'f-2' })])
      return new Promise<Response>((resolve) => {
        answerRetry = (response) => {
          retried = true
          resolve(response)
        }
      })
    })
    show()

    fireEvent.click(await screen.findByRole('button', { name: az['postingFailures.retryAll'] }))

    const busy = await screen.findByRole<HTMLButtonElement>('button', { name: az['postingFailures.retrying'] })
    expect(busy.disabled).toBe(true)
    answerRetry(json({ total: 3, posted: 2, failed: 1 }))
    expect((await screen.findByRole('status')).textContent).toBe('Jurnala yazıldı: 2. Açıq qaldı: 1.')
    await waitFor(() => expect(screen.getByRole('table').textContent).toContain('0197-second'))
    expect(asked.map((request) => `${request.method} ${request.url.pathname}`)).toEqual([
      'GET /api/ledger/posting-failures',
      'POST /api/ledger/posting-failures/retry',
      'GET /api/ledger/posting-failures',
    ])
  })

  it('offers no retry when nothing is open', async () => {
    stubApi(() => json([failure({ resolvedAt: '2026-12-02T10:00:00Z' })]))
    show()
    await screen.findByRole('table')

    expect(screen.queryByRole('button')).toBeNull()
  })

  it.each([
    ['a refusal', () => json({ title: 'Database is busy.', status: 503, code: 'ledger.busy' }, 503), 'Database is busy.'],
    ['a missing permission', () => json({}, 403), az['postingFailures.retryForbidden']],
  ])('says so when the retry ends in %s, and reads the list again', async (_, answer, text) => {
    const asked = stubApi((_url, method) => (method === 'GET' ? json([failure()]) : answer()))
    show()

    fireEvent.click(await screen.findByRole('button', { name: az['postingFailures.retryAll'] }))

    expect((await screen.findByRole('alert')).textContent).toContain(text)
    await waitFor(() => expect(asked.filter((request) => request.method === 'GET')).toHaveLength(2))
    expect((await screen.findByRole<HTMLButtonElement>('button', { name: az['postingFailures.retryAll'] })).disabled).toBe(false)
    expect(screen.queryByRole('status')).toBeNull()
  })

  it.each(Object.entries({ az, en, pl, uk }))('names the button in its hint (%s)', (_, texts) => {
    expect(texts['postingFailures.hint']).toContain(texts['postingFailures.retryAll'])
  })

  it('says the permission is missing', async () => {
    stubApi(() => json({}, 403))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(az['trialBalance.forbidden'])
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('has no accessibility violations', async () => {
    stubApi(() => json([failure()]))
    show()
    await screen.findByRole('table')

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })

    expect(results.violations).toEqual([])
  })
})
