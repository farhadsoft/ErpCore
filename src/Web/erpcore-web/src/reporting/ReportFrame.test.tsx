import { cleanup, render, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ReportFrame } from './ReportFrame'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/* ERPCO-1048: the printed turnover sheet named its period and no company. Every report is drawn by this one frame. */
it("puts the company and the print time on a report's paper", async () => {
  const fetch = vi.fn(
    async () =>
      new Response(JSON.stringify({ name: 'Nümunə MMC', taxId: '1234567891' }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
  )
  vi.stubGlobal('fetch', fetch)
  const frame = (answer: object | null) => (
    <IntlProvider locale="az" messages={az}>
      <ReportFrame title="Dövriyyə cədvəli" onGenerate={() => {}} answer={answer}>
        x
      </ReportFrame>
    </IntlProvider>
  )
  const { rerender } = render(frame({}))

  const head = () => document.querySelector('.report-page .page-print-head')?.textContent ?? ''
  await waitFor(() => expect(head()).toContain('Nümunə MMC · VÖEN: 1234567891'))
  expect(head()).toContain(az['transit.print.printedAt'].replace('{at}', '').trim())

  // Read again: no answer for a moment, then a new one. The company is not asked for a second time.
  rerender(frame(null))
  rerender(frame({}))
  expect(fetch).toHaveBeenCalledTimes(1)
})
