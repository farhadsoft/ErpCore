import axe from 'axe-core'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { TrialBalance } from './TrialBalance'

const PATH = '/api/ledger/trial-balance'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const row = (code: string, name: string, opening: string, debit: string, credit: string, closing: string) => ({
  code,
  name,
  debit,
  credit,
  balance: closing,
  openingBalance: opening,
  closingBalance: closing,
})

const report = (extra: object = {}) => ({
  rows: [
    row('221', 'Kassa', '100.00', '1500.00', '200.00', '1400.00'),
    row('611', 'Satış gəliri', '-100.00', '0.00', '1300.00', '-1400.00'),
  ],
  totalDebit: '1500.00',
  totalCredit: '1500.00',
  totalOpeningDebit: '100.00',
  totalOpeningCredit: '100.00',
  totalClosingDebit: '1400.00',
  totalClosingCredit: '1400.00',
  unresolvedPostingFailures: 0,
  currency: 'AZN',
  ...extra,
})

function stubApi(answer: (url: URL) => Response) {
  const urls: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: '2026-12-23' }))
      const url = new URL(String(input), 'http://localhost')
      urls.push(url)
      return answer(url)
    }),
  )
  return { asked: () => urls.filter((url) => url.pathname === PATH) }
}

function show(onOpenAccount?: (code: string, period: unknown) => void) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <TrialBalance onOpenAccount={onOpenAccount} />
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

  it('opens on this month, with opening balance, turnover and closing balance per account', async () => {
    const api = stubApi(() => json(report()))
    show()

    await screen.findByRole('table')
    expect(rows('tbody')).toEqual([
      ['221 Kassa', '100,00', '–', '1 500,00', '200,00', '1 400,00', '–'],
      ['611 Satış gəliri', '–', '100,00', '–', '1 300,00', '–', '1 400,00'],
    ])
    expect(rows('tfoot')).toEqual([
      [az['trialBalance.total'], '100,00', '100,00', '1 500,00', '1 500,00', '1 400,00', '1 400,00'],
    ])
    expect(screen.getByText('Valyuta: AZN')).toBeTruthy()
    expect(screen.getByText(`✓ ${az['trialBalance.agree']}`)).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(api.asked()[0].search).toBe('?from=2026-12-01&to=2026-12-31')
  })

  it('says in its own words that another large report is running, and offers to try again', async () => {
    stubApi(() => json({ title: 'Server words', code: 'app.report_busy' }, 503))
    show()

    const said = await screen.findByText(az['refusal.app.report_busy'])
    expect(said.textContent).toBe(az['refusal.app.report_busy'])
    expect(said.closest('[role]')!.getAttribute('role')).toBe('status')
    expect(said.closest('.state-banner')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.getByRole('button', { name: az['journal.retry'] })).toBeTruthy()
  })

  it('says in words that the report is on its way', async () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})))
    show()

    expect((await screen.findByRole('status')).textContent).toBe(az['dashboard.loading'])
  })

  it('sends the chosen period', async () => {
    const api = stubApi(() => json(report()))
    show()
    await screen.findByRole('table')

    choosePeriod('2026-11-01', '2026-11-30')

    await waitFor(() => expect(api.asked().at(-1)?.search).toBe('?from=2026-11-01&to=2026-11-30'))
  })

  it('warns in red when debit and credit differ by one qəpik', async () => {
    stubApi(() => json(report({ totalCredit: '1500.01' })))
    show()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(az['trialBalance.disagree'])
    expect(alert.textContent?.replace(/\s/g, ' ')).toContain('debet 1 500,00, kredit 1 500,01')
    expect(alert.textContent).toContain(az['trialBalance.tellSupport'])
    expect(screen.queryByText(`✓ ${az['trialBalance.agree']}`)).toBeNull()
  })

  it('names the account whose closing balance is not opening plus turnover', async () => {
    stubApi(() => json(report({ rows: [row('221', 'Kassa', '0.00', '10.00', '0.00', '9.99')] })))
    show()

    expect((await screen.findByRole('alert')).textContent).toContain(az['trialBalance.unrolled'].replace('{accounts}', '221'))
  })

  it('opens the account card of an account, on the same period', async () => {
    stubApi(() => json(report()))
    const open = vi.fn()
    show(open)

    fireEvent.click(await screen.findByRole('button', { name: '221' }))

    expect(open).toHaveBeenCalledWith('221', { kind: 'preset', preset: 'thisMonth' })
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

  it('says on the printed paper that the period is all, when none is chosen (ERPCO-879)', async () => {
    stubApi(() => json(report()))
    show()
    await screen.findByRole('table')

    fireEvent.click(screen.getByRole('button', { name: /^Dövr:/ }))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.click(within(dialog).getByRole('button', { name: az['journal.period.all'] }))

    await waitFor(() => expect(document.querySelector('.report-paper .report-summary li')?.textContent).toBe('Dövr: Hamısı'))
  })

  it('says there are no entries, and clears a period that has none', async () => {
    const api = stubApi(() => json(report({ rows: [] })))
    show()
    await screen.findByText(az['trialBalance.emptyFiltered'])
    expect(screen.queryByRole('table')).toBeNull()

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
