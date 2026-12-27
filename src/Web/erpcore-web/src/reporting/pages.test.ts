import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { getSalesByCustomer, getStockReport } from './api'

/* Each further page takes its own turn on the server (ERPCO-738): one busy answer must not lose the pages already read. */

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const busy = () => json({ code: 'app.report_busy', title: 'Another large report is running.' }, 503)
const page = (key: string, nextCursor: string | null) => json({ rows: [{ key }], nextCursor })

function answers(...list: (() => Response)[]) {
  const fetch = vi.fn(async () => (list.length > 1 ? list.shift()! : list[0])())
  vi.stubGlobal('fetch', fetch)
  return fetch
}

describe('the further pages of a report', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it.each([
    ['sales by customer', () => getSalesByCustomer('2026-12-01', '2026-12-27')],
    ['stock', () => getStockReport(new URLSearchParams())],
  ])('asks again for a busy page of %s', async (_, get) => {
    answers(() => page('a', 'next'), busy, busy, () => page('b', null))
    const report = get()

    await vi.advanceTimersByTimeAsync(7000)

    expect((await report).rows.map((row) => (row as { key?: string }).key)).toEqual(['a', 'b'])
  })

  it.each([
    ['sales by customer', () => getSalesByCustomer('2026-12-01', '2026-12-27')],
    ['stock', () => getStockReport(new URLSearchParams())],
  ])('asks for the whole %s report at once', async (_, get) => {
    const fetch = answers(() => page('a', null))

    await get()

    expect(fetch).toHaveBeenCalledTimes(1)
    expect(String((fetch.mock.calls[0] as unknown as [unknown])[0])).toContain('all=true')
  })

  it('gives up after three more tries', async () => {
    const fetch = answers(() => page('a', 'next'), busy)
    const report = expect(getStockReport(new URLSearchParams())).rejects.toMatchObject({ code: 'app.report_busy' })

    await vi.advanceTimersByTimeAsync(17000)

    await report
    expect(fetch).toHaveBeenCalledTimes(5)
  })

  it('does not ask again for a busy first page, or for any other refusal', async () => {
    const first = answers(busy)
    await expect(getStockReport(new URLSearchParams())).rejects.toMatchObject({ code: 'app.report_busy' })
    expect(first).toHaveBeenCalledTimes(1)

    const later = answers(
      () => page('a', 'next'),
      () => json({ code: 'app.report_too_large', title: 'Too much.' }, 503),
    )
    await expect(getStockReport(new URLSearchParams())).rejects.toMatchObject({ code: 'app.report_too_large' })
    expect(later).toHaveBeenCalledTimes(2)
  })

  it('stops waiting when the reader leaves', async () => {
    const fetch = answers(() => page('a', 'next'), busy)
    const abort = new AbortController()
    const report = expect(getStockReport(new URLSearchParams(), abort.signal)).rejects.toMatchObject({ name: 'AbortError' })

    await vi.advanceTimersByTimeAsync(500)
    abort.abort()

    await report
    expect(fetch).toHaveBeenCalledTimes(2)
  })
})
