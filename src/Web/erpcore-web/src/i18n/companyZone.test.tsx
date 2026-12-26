import { fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { TimeZoneSetting } from '../settings/TimeZoneSetting'
import { CompanyFormatProvider } from './companyFormat'
import { useDisplayFormat } from './displayFormat'
import { formatDateTime, formatTime } from './format'
import { presetOf } from './presets'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-1', permissions: ['identity.company.manage'] } }),
}))

// The browser stands in New York, the company in Baku: nine hours apart, and often another day.
const before = process.env.TZ
beforeAll(() => {
  process.env.TZ = 'America/New_York'
})
afterAll(() => {
  if (before === undefined) delete process.env.TZ
  else process.env.TZ = before
})
afterEach(() => vi.unstubAllGlobals())

const preset = presetOf('az')
const baku = { ...preset, timeZone: 'Asia/Baku' }

describe('an instant on the company clock', () => {
  it('prints the day and the time of the company, across midnight', () => {
    expect(formatDateTime('2026-12-31T21:30:00Z', baku)).toBe(formatDateTime('2027-01-01T01:30:00', preset))
    expect(formatTime('2026-12-31T21:30:00+00:00', baku)).toBe('01:30')
  })

  it('leaves a time with no offset as written, so the sample of the format settings does not move', () => {
    expect(formatTime('2026-03-05T14:05:00', baku)).toBe('14:05')
  })

  it('prints the browser clock while the company zone is not known', () => {
    expect(formatTime('2026-12-31T21:30:00Z', preset)).toBe('16:30')
  })
})

function Stamp() {
  return <p>{formatDateTime('2026-12-31T21:30:00Z', useDisplayFormat())}</p>
}

describe('CompanyFormatProvider', () => {
  it('gives every screen the company zone', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) =>
        new Response(
          JSON.stringify(String(input).endsWith('/company/calendar') ? { timeZone: 'Asia/Baku', today: '2027-01-01' } : { format: null }),
          { headers: { 'Content-Type': 'application/json' } },
        ),
      ),
    )
    render(
      <IntlProvider locale="az" messages={az}>
        <CompanyFormatProvider tenantId="t-1">
          <Stamp />
        </CompanyFormatProvider>
      </IntlProvider>,
    )
    expect(await screen.findByText(formatDateTime('2027-01-01T01:30:00', preset))).toBeTruthy()
  })

  it('follows the zone just saved, with no reload', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        if (init?.method === 'PUT') return new Response(null, { status: 204 })
        const body = String(input).endsWith('/company/calendar') ? { timeZone: 'Asia/Baku', today: '2027-01-01' } : { format: null }
        return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })
      }),
    )
    render(
      <IntlProvider locale="az" messages={az}>
        <CompanyFormatProvider tenantId="t-1">
          <TimeZoneSetting />
          <Stamp />
        </CompanyFormatProvider>
      </IntlProvider>,
    )
    expect(await screen.findByText(formatDateTime('2027-01-01T01:30:00', preset))).toBeTruthy()

    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'Europe/Warsaw' } })

    expect(await screen.findByText(formatDateTime('2026-12-31T22:30:00', preset))).toBeTruthy()
  })
})
