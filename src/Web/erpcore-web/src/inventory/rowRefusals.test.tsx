import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import type { PostingKind } from './api'
import { StockPostingForm } from './StockPostingForm'

// The reference fields have their own tests; here a choice is one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    label,
    value,
    onChange,
  }: {
    ariaLabel: string
    label: string
    value: string
    onChange: (id: string, label: string) => void
  }) => (
    <button type="button" aria-label={ariaLabel} onClick={() => onChange('p-1', 'Süd 1 L')}>
      {value ? label : '…'}
    </button>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, label: string) => void }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** Answers every posting with `answer`. */
function stubPost(answer: () => Response) {
  const fetch = vi.fn(async (input: RequestInfo | URL) => {
    if (String(input).endsWith('/api/identity/company/calendar')) return json(200, { today: '2026-12-22' })
    if (String(input).includes('/api/identity/company')) return json(200, { baseCurrency: 'AZN' })
    return answer()
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

function show(kind: PostingKind) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind={kind} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
  fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-1' } })
}

const quantity = (line: number) => screen.getByLabelText(`${az['posting.quantity']} (sətir ${line})`)
const addLine = () => fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
function fillLine(line: number, typed: string) {
  fireEvent.click(screen.getByLabelText(`Məhsul (sətir ${line})`))
  fireEvent.change(quantity(line), { target: { value: typed } })
}
const post = () => fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
const confirm = () => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => resetUnsavedChanges())

describe('a warehouse message names the row (decision 174)', () => {
  it('lists every wrong quantity with its line, product and what was typed, and a click goes to the field', () => {
    const fetch = stubPost(() => json(201, {}))
    show('issue')
    fillLine(1, '0')
    addLine()
    fillLine(2, '1,23456')

    post()

    const alert = screen.getByRole('alert')
    expect(alert.textContent).toContain('Sətir 1, Süd 1 L: miqdar «0». Sıfırdan böyük rəqəm yazın, ən çox 4 onluq işarə ilə.')
    fireEvent.click(within(alert).getByRole('button', { name: /^Sətir 2, Süd 1 L: miqdar «1,23456»/ }))
    expect(document.activeElement).toBe(quantity(2))
    expect(quantity(1).getAttribute('aria-invalid')).toBe('true')
    expect(quantity(2).getAttribute('aria-invalid')).toBe('true')
    expect(fetch.mock.calls.filter(([input]) => String(input).includes('/api/inventory/issues'))).toHaveLength(0)
  })

  it('lists the line of the short product under a shortage, and marks the row', async () => {
    stubPost(() =>
      json(409, {
        title: 'Only 1 in stock.',
        code: 'inventory.insufficient_stock',
        productId: 'p-1',
        productCode: 'A-1',
        productName: 'Süd',
        available: '1',
        requested: '2',
      }),
    )
    show('issue')
    fillLine(1, '2')
    post()
    confirm()

    fireEvent.click(await screen.findByRole('button', { name: 'Sətir 1: Süd 1 L' }))

    expect(document.activeElement).toBe(quantity(1))
    expect(quantity(1).closest('tr')!.hasAttribute('data-refused')).toBe(true)
  })

  it('says in the app language which line holds a service', async () => {
    stubPost(() =>
      json(422, {
        title: "The product 'Süd' is a service and has no stock.",
        code: 'inventory.product_not_stocked',
        errors: { '/lines/0/productId': ['A service product has no stock.'] },
      }),
    )
    show('issue')
    fillLine(1, '2')
    post()
    confirm()

    await screen.findByRole('button', { name: 'Sətir 1: Süd 1 L' })

    const said = screen.getByRole('alert').textContent
    expect(said).toContain(az['refusal.inventory.product_not_stocked'])
    expect(said).not.toContain('service')
  })
})
