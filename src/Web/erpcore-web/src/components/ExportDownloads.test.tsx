import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { saveBlob } from '../download'
import az from '../locales/az.json'
import { ReportsPage } from '../pages/ReportsPage'
import { LIST_EXPORTS } from '../reporting/api'
import { ListExportLinks } from './ListExportLinks'

/* A refused download must not replace the app with the host's JSON, so the file is fetched, not navigated to. */

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

vi.mock('../download', async (original) => ({ ...(await original<typeof import('../download')>()), saveBlob: vi.fn() }))

const problem = (status: number, code: string) =>
  new Response(JSON.stringify({ title: 'Server words', code }), { status, headers: { 'Content-Type': 'application/problem+json' } })

/** The download is answered by `download`; reports load empty. */
function stubApi(download: () => Response | Promise<Response>) {
  const files: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      if (!url.pathname.endsWith('/export')) return new Response('{}', { status: 500 })
      files.push(`${url.pathname}${url.search}`)
      return download()
    }),
  )
  return files
}

const screens = [
  { name: 'a list', node: <ListExportLinks list={LIST_EXPORTS.payments} />, path: '/api/payments/payments/export?format=csv' },
  { name: 'the Reports page', node: <ReportsPage />, path: '/api/reporting/sales/export?' },
]

async function clickCsv(node: React.ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )
  // `false`: the click's default action, leaving the app for the link, was prevented.
  return fireEvent.click(await screen.findByRole('link', { name: 'CSV' }))
}

describe.each(screens)('the file of $name', ({ node, path }) => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    vi.mocked(saveBlob).mockClear()
  })

  it('is fetched and saved under the server’s name', async () => {
    const files = stubApi(
      () => new Response('a;b', { headers: { 'Content-Disposition': "attachment; filename=x.csv; filename*=UTF-8''sat%C4%B1%C5%9F.csv" } }),
    )

    expect(await clickCsv(node)).toBe(false)

    await waitFor(() => expect(saveBlob).toHaveBeenCalledTimes(1))
    expect(vi.mocked(saveBlob).mock.calls[0][1]).toBe('satış.csv')
    expect(files).toHaveLength(1)
    expect(files[0]).toContain(path)
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it.each([
    ['too many rows', () => problem(413, 'reporting.export_too_large'), 'export.tooLarge'],
    ['a missing permission', () => problem(403, 'auth.forbidden'), 'export.forbidden'],
    ['a server failure', () => problem(500, 'server.error'), 'export.failed'],
    ['another large report running', () => problem(503, 'app.report_busy'), 'refusal.app.report_busy'],
    ['too much data for one file', () => problem(503, 'app.report_too_large'), 'refusal.app.report_too_large'],
    ['a service that is down', () => problem(503, 'server.unavailable'), 'export.failed'],
    ['a lost connection', () => Promise.reject(new TypeError('network down')), 'export.failed'],
  ] as const)('refused for %s keeps the screen and says so in the user’s language', async (_, answer, key) => {
    stubApi(answer)

    expect(await clickCsv(node)).toBe(false)

    // Waiting behind another report is not an error (ERPCO-746).
    const title = key === 'refusal.app.report_busy' ? az['dialog.wait'] : az['dialog.error']
    const box = await screen.findByRole('alertdialog', { name: title })
    expect(box.textContent).toContain((az as Record<string, string>)[key])
    expect(box.textContent).not.toContain('Server words')
    expect(saveBlob).not.toHaveBeenCalled()
    fireEvent.click(within(box).getByRole('button', { name: az['dialog.ok'] }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(screen.getByRole('link', { name: 'CSV' })).toBeTruthy()
  })

  it('says how many invoices there are and how many one download holds', async () => {
    stubApi(() =>
      new Response(
        JSON.stringify({ title: 'Server words', code: 'sales.invoice_export_too_large', count: 63772, limit: 20000 }),
        { status: 413, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    )

    await clickCsv(node)

    const box = await screen.findByRole('alertdialog', { name: az['dialog.error'] })
    const text = box.textContent!.replace(/\D/g, '')
    expect(text).toContain('63772')
    expect(text).toContain('20000')
    expect(box.textContent).toContain('Daha qısa dövr seçin')
    expect(saveBlob).not.toHaveBeenCalled()
  })

  it('is asked for once while it is on its way', async () => {
    const files = stubApi(() => new Promise<Response>(() => {}))

    await clickCsv(node)
    fireEvent.click(screen.getByRole('link', { name: 'CSV' }))

    expect(files).toHaveLength(1)
  })
})
