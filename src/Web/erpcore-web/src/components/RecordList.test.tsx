import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DisplayFormatProvider } from '../i18n/displayFormat'
import { PRESETS } from '../i18n/presets'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import type { EntityDefinition } from '../metadata/types'
import { RecordList } from './RecordList'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

const definition: EntityDefinition = {
  name: 'customer',
  label: { en: 'Customer', uk: 'Клієнт' },
  fields: [
    { name: 'name', type: 'string', label: { en: 'Name', uk: 'Назва' } },
    { name: 'creditLimit', type: 'money', precision: 2, label: { en: 'Credit limit', uk: 'Кредитний ліміт' } },
  ],
}

function stub(creditLimit: unknown) {
  const data = creditLimit === undefined ? { name: 'Alfa' } : { name: 'Alfa', creditLimit }
  vi.stubGlobal(
    'fetch',
    vi.fn(async () =>
      new Response(JSON.stringify({ items: [{ id: 'c-1', version: 1, data }], nextCursor: null }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    ),
  )
}

function renderList(locale: 'en' | 'uk', companyFormat = null as typeof PRESETS.en | null, onCreate?: () => void) {
  render(
    <IntlProvider locale={locale} messages={locale === 'en' ? en : uk} defaultLocale="en">
      <DisplayFormatProvider companyFormat={companyFormat}>
        <RecordList definition={definition} onOpen={() => {}} toolbar={() => null} selectedId={null} onSelect={() => {}} locale={locale} onCreate={onCreate} />
      </DisplayFormatProvider>
    </IntlProvider>,
  )
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('RecordList money cells', () => {
  it('shows a money field in the format of the language, not as the wire text', async () => {
    stub({ amount: '5000.00', currency: 'PLN' })
    renderList('uk')

    const cell = await screen.findByText('5 000,00 zł')
    expect(cell).toBeTruthy()
    expect(screen.queryByText('5000.00 PLN')).toBeNull()
  })

  it('follows the format the company saved', async () => {
    stub({ amount: '5000.00', currency: 'PLN' })
    renderList('en', { ...PRESETS.uk })

    expect(await screen.findByText('5 000,00 zł')).toBeTruthy()
  })

  it('prints the code before the amount in English', async () => {
    stub({ amount: '5000.00', currency: 'PLN' })
    renderList('en')

    expect(await screen.findByText('PLN 5,000.00')).toBeTruthy()
  })

  it('leaves the cell empty when there is no amount', async () => {
    stub(undefined)
    renderList('en')

    await screen.findByText('Alfa')
    expect(screen.queryByText(/PLN|zł/)).toBeNull()
  })
})

describe('RecordList with no records (growth stage 1)', () => {
  function stubEmpty() {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(JSON.stringify({ items: [], nextCursor: null }), { status: 200, headers: { 'Content-Type': 'application/json' } })),
    )
  }

  it('says what is missing and offers to create the first record', async () => {
    stubEmpty()
    const create = vi.fn()
    renderList('en', null, create)

    expect(await screen.findByText(en['records.empty'])).toBeTruthy()
    expect(screen.getByText(en['records.empty.hint'])).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: en['state.empty.create'] }))
    expect(create).toHaveBeenCalledTimes(1)
  })

  it('offers no button when the list cannot create', async () => {
    stubEmpty()
    renderList('en')

    expect(await screen.findByText(en['records.empty'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: en['state.empty.create'] })).toBeNull()
  })
})
