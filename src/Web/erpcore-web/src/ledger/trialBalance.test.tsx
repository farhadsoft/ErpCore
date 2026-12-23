import axe from 'axe-core'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { TrialBalance } from './TrialBalance'

const PATH = '/api/ledger/trial-balance'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const report = (extra: object = {}) => ({
  rows: [
    { code: '221', name: 'Kassa', debit: '1500.00', credit: '200.00', balance: '1300.00' },
    { code: '611', name: 'Satış gəliri', debit: '0.00', credit: '1300.00', balance: '-1300.00' },
  ],
  totalDebit: '1500.00',
  totalCredit: '1500.00',
  unresolvedPostingFailures: 0,
  currency: 'AZN',
  ...extra,
})

function stubApi(answer: (url: URL) => Response) {
  const urls: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      urls.push(url)
      return answer(url)
    }),
  )
  return { asked: () => urls.filter((url) => url.pathname === PATH) }
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <TrialBalance />
      </main>
    </IntlProvider>,
  )
}

const rows = (part: 'tbody' | 'tfoot') =>
  Array.from(document.querySelectorAll<HTMLTableRowElement>(`${part} tr`)).map((row) =>
    Array.from(row.cells).map((cell) => cell.textContent?.replace(/\s/g, ' ')),
  )

function choosePeriod(from: string, to: string) {
  fireEvent.click(screen.getByRole('button', { name: /^Dövr:/ }))
  const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: from } })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: to } })
}

describe('trial balance (ERPCO-253)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('shows one row per account and the totals as the server gives them', async () => {
    const api = stubApi(() => json(report()))
    show()

    await screen.findByRole('table')
    expect(rows('tbody')).toEqual([
      ['221 Kassa', '1 500,00', '200,00', '1 300,00'],
      ['611 Satış gəliri', '0,00', '1 300,00', '−1 300,00'],
    ])
    expect(rows('tfoot')).toEqual([[az['trialBalance.total'], '1 500,00', '1 500,00', '']])
    expect(screen.getByText('Valyuta: AZN')).toBeTruthy()
    // All time: the difference is the balance, so there is nothing to explain.
    expect(screen.queryByText(az['trialBalance.noOpening'])).toBeNull()
    expect(api.asked()[0].search).toBe('')
  })

  it('sends the period, and says that a period has no opening balance', async () => {
    const api = stubApi(() => json(report()))
    show()
    await screen.findByRole('table')

    choosePeriod('2026-11-01', '2026-11-30')

    await screen.findByText(az['trialBalance.noOpening'])
    await waitFor(() => expect(api.asked().at(-1)?.search).toBe('?from=2026-11-01&to=2026-11-30'))
  })

  it('refuses a period that ends before it starts, without asking the server', async () => {
    const api = stubApi(() => json(report()))
    show()
    await screen.findByRole('table')

    choosePeriod('2026-12-01', '2026-11-01')

    expect((await screen.findByRole('alert')).textContent).toBe(az['trialBalance.periodOrder'])
    expect(screen.queryByRole('table')).toBeNull()
    expect(api.asked().map((url) => url.search)).not.toContain('?from=2026-12-01&to=2026-11-01')
  })

  it('warns that documents failed to post', async () => {
    stubApi(() => json(report({ unresolvedPostingFailures: 2 })))
    show()

    expect((await screen.findByRole('alert')).textContent).toContain('2')
  })

  it('says there are no entries, and clears a period that has none', async () => {
    const api = stubApi(() => json(report({ rows: [], totalDebit: '0.00', totalCredit: '0.00' })))
    show()
    await screen.findByText(az['trialBalance.empty'])
    expect(screen.queryByRole('table')).toBeNull()

    choosePeriod('2026-11-01', '2026-11-30')
    await screen.findByText(az['trialBalance.emptyFiltered'])
    fireEvent.click(screen.getByRole('button', { name: az['journal.empty.clear'] }))

    await screen.findByText(az['trialBalance.empty'])
    expect(api.asked().at(-1)?.search).toBe('')
  })

  it('says so when the user may not read the ledger', async () => {
    stubApi(() => json({ title: 'Forbidden' }, 403))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(az['trialBalance.forbidden'])
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByRole('button', { name: az['journal.retry'] })).toBeNull()
  })

  it('shows why the load failed and tries again', async () => {
    let calls = 0
    stubApi(() => (++calls === 1 ? json({ title: 'Database is down.', code: 'server.db_down' }, 500) : json(report())))
    show()

    expect((await screen.findByRole('alert')).textContent).toContain('Database is down.')
    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))

    await screen.findByRole('table')
  })

  it('keeps the period button at the end of its row, where the panel opens inward', async () => {
    stubApi(() => json(report()))
    show()
    await screen.findByRole('table')

    // The panel is anchored to the button's right edge: from the row's start it would open off the screen.
    expect(screen.getByRole('button', { name: /^Dövr:/ }).closest('.journal-toolbar-end')).toBeTruthy()
  })

  it('has no accessibility violations', async () => {
    stubApi(() => json(report({ unresolvedPostingFailures: 1 })))
    show()
    await screen.findByRole('table')

    const result = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })
    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })
})
