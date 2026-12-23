import { cleanup, fireEvent, screen, within } from '@testing-library/react'
import { createIntl } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json, line, posted, stubApi, wrap } from '../documents/testing'
import { InvoiceForm } from '../documents/InvoiceForm'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { resetUnsavedChanges } from '../unsaved'
import { unitName, unitNameKey } from './unitName'

// An admin is signed in: what each right offers is documents/rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('../documents/ReferenceSelect', async () => await import('../documents/testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const CODES = ['C62', 'KGM', 'GRM', 'LTR', 'MTR', 'MTK', 'HUR', 'DAY', 'SET', 'KMT']
const catalogs = { az, en, uk, pl }

describe('unitName', () => {
  for (const [locale, messages] of Object.entries(catalogs)) {
    it(`names all ten units in ${locale}`, () => {
      const intl = createIntl({ locale, messages })
      expect(CODES.map((code) => unitName(intl, code))).toEqual(CODES.map((code) => (messages as Record<string, string>)[`unit.${code}`]))
      for (const code of CODES) expect(unitName(intl, code)).not.toBe(code)
    })
  }

  it('says Ədəd, Piece, Sztuka and Штука for C62', () => {
    const names = Object.entries(catalogs).map(([locale, messages]) => unitName(createIntl({ locale, messages }), 'C62'))
    expect(names).toEqual(['Ədəd', 'Piece', 'Штука', 'Sztuka'])
  })

  it('leaves a code with no name as it is, whatever the object holds', () => {
    const intl = createIntl({ locale: 'az', messages: az })
    expect(unitName(intl, 'L')).toBe('L')
    expect(unitName(intl, 'toString')).toBe('toString')
    expect(unitNameKey('XYZ')).toBeNull()
  })
})

describe('where a unit is shown', () => {
  const goods = { ...line, productKind: 'goods', unitCode: 'C62' }
  const answers = (lines: unknown[]) => ({ 'GET /api/sales/invoices/i-1': () => json(200, posted({ lines: lines as never })) })

  it('shows the name, not the code, on an invoice line, and an unnamed unit as it is', async () => {
    stubApi(answers([goods, { ...goods, id: 'l-2', lineNo: 2, unitCode: 'L' }]))
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })

    const rows = within(document.querySelector('tbody')!).getAllByRole('row')
    expect(rows[0].textContent).toContain('Ədəd')
    expect(rows[0].textContent).not.toContain('C62')
    expect(rows[1].textContent).toContain('L')
    expect(rows[1].textContent).not.toContain('Ədəd')
  })

  it('shows the name, not the code, on the credit note form', async () => {
    stubApi(answers([goods, { ...goods, id: 'l-2', lineNo: 2, unitCode: 'L' }]))
    wrap(<InvoiceForm id="i-1" startPanel="creditNote" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })

    const rows = within(document.querySelector('tbody')!).getAllByRole('row')
    expect(within(rows[0]).getAllByRole('cell')[2].textContent).toBe('Ədəd')
    expect(within(rows[1]).getAllByRole('cell')[2].textContent).toBe('L')
  })

  it('opens the credit note form from the Əsasında yarat menu with the new words', async () => {
    stubApi(answers([goods]))
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })
    fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
    expect(screen.getByRole('menuitem', { name: 'Qaytarma (kredit qaiməsi)' })).toBeTruthy()
  })
})
