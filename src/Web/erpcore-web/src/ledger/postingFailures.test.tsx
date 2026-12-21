import axe from 'axe-core'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PostingFailures } from './PostingFailures'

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

function stubApi(answer: (url: URL) => Response) {
  const asked: { url: URL; method: string }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push({ url, method: init?.method ?? 'GET' })
      return answer(url)
    }),
  )
  return asked
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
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
  })

  it('shows what was refused and why, with no way to retry', async () => {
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
