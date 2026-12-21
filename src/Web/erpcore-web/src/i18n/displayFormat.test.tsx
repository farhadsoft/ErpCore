import { cleanup, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { DisplayFormatProvider, MoneyText, useDisplayFormat } from './displayFormat'
import { formatDate, formatMoney, type DisplayFormat } from './format'
import { PRESETS } from './presets'

/*
 * The display format a screen prints in: the company's saved setting, else the preset of the UI language. A change of the
 * setting re-renders every screen below the provider, with no reload.
 */

afterEach(cleanup)

function Probe() {
  const format = useDisplayFormat()
  return <p data-testid="probe">{[formatDate('2026-12-11', format), formatMoney('12480.00', 'AZN', format)].join(' | ')}</p>
}

function view(locale: 'en' | 'az', company: DisplayFormat | null, children = <Probe />) {
  return (
    <IntlProvider locale={locale} messages={locale === 'az' ? { ...en, ...az } : en} defaultLocale="en">
      <DisplayFormatProvider companyFormat={company}>{children}</DisplayFormatProvider>
    </IntlProvider>
  )
}

describe('useDisplayFormat', () => {
  it('follows each user\u2019s language when the company saved no format', () => {
    const { rerender } = render(view('en', null))
    expect(screen.getByTestId('probe').textContent).toBe('2026-12-11 | AZN\u00a012,480.00')
    rerender(view('az', null))
    expect(screen.getByTestId('probe').textContent).toBe('11.12.2026 | 12\u00a0480,00\u00a0₼')
  })

  it('uses the company\u2019s saved format for every language, and a change shows without a reload', () => {
    const { rerender } = render(view('en', PRESETS.az))
    expect(screen.getByTestId('probe').textContent).toBe('11.12.2026 | 12\u00a0480,00\u00a0₼')
    const custom: DisplayFormat = { ...PRESETS.en, date: { pattern: 'dd/MM/yyyy', hours: 24 } }
    rerender(view('en', custom))
    expect(screen.getByTestId('probe').textContent).toBe('11/12/2026 | AZN\u00a012,480.00')
  })

  it('is the language preset without a provider', () => {
    render(
      <IntlProvider locale="az" messages={{ ...en, ...az }} defaultLocale="en">
        <Probe />
      </IntlProvider>,
    )
    expect(screen.getByTestId('probe').textContent).toBe('11.12.2026 | 12\u00a0480,00\u00a0₼')
  })
})

describe('MoneyText', () => {
  const parentheses: DisplayFormat = { ...PRESETS.en, money: { ...PRESETS.en.money, negative: 'parentheses' } }

  it('gives a negative in parentheses a hidden minus a screen reader reads', () => {
    const { container } = render(view('az', parentheses, <MoneyText amount="-12480.00" currency="AZN" />))
    expect(container.textContent).toBe(`${az['format.minus']} (AZN\u00a012,480.00)`)
    const hint = screen.getByText(az['format.minus'])
    expect(hint.style.position).toBe('absolute')
  })

  it('adds nothing when the sign is visible', () => {
    const { container } = render(view('en', null, <MoneyText amount="-12480.00" currency="AZN" />))
    expect(container.textContent).toBe('\u2212AZN\u00a012,480.00')
    expect(container.querySelectorAll('span')).toHaveLength(0)
  })
})
