import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentJournal } from '../journal/DocumentJournal'
import az from '../locales/az.json'
import type { InvoiceDetail } from '../sales/api'
import { mediaBlock } from '../testingCss'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored, stubApi, wrap } from './testing'

/*
 * The two print forms of a non-VAT company in Azerbaijan (decisions 101, 128, 154): at Print and Preview the reader
 * chooses the paper with or without tax numbers. Nothing is asked where the two would be equal or only one is allowed.
 */

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./pdfEngine', () => ({ drawPdf: async () => undefined }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null } }),
}))

const paper = () => new Response('%PDF', { headers: { 'Content-Type': 'application/pdf' } })

/** A posted document of a company that is no VAT payer, with the seller's tax number on it. */
const doc = (patch: Partial<InvoiceDetail> = {}) => posted({ isVatPayer: false, sellerTaxId: '1700000001', buyerTaxId: null, ...patch })
const draftDoc = (patch: Partial<InvoiceDetail> = {}) => stored({ isVatPayer: false, ...patch })

function api(document: InvoiceDetail, options: { country?: string; taxId?: string | null; customerTaxId?: string; company?: number; customer?: number } = {}) {
  return stubApi({
    'GET /api/sales/invoices': () => json(200, [document]),
    'GET /api/sales/invoices/i-1': () => json(200, document),
    'GET /api/sales/invoices/i-1/pdf': paper,
    'GET /api/sales/invoices/i-1/pdf-preview': paper,
    'GET /api/identity/company': () =>
      json(options.company ?? 200, { countryCode: options.country ?? 'AZ', taxId: options.taxId === undefined ? '1700000001' : options.taxId }),
    'GET /api/metadata/records/customer/c-1': () =>
      json(options.customer ?? 200, { id: 'c-1', version: 1, data: { name: 'Demo', taxId: options.customerTaxId ?? '' } }),
  })
}

type Api = ReturnType<typeof api>
const papers = (calls: Api) => calls.calls.filter((call) => /\/pdf(-preview)?$/.test(call.path)).map((call) => `${call.path.split('/').at(-1)}?${call.query}`)

const question = () => screen.findByRole('alertdialog', { name: az['print.form.title'] })
const answer = async (key: 'print.form.full' | 'print.form.simple' | 'journal.confirm.cancel') =>
  fireEvent.click(within(await question()).getByRole('button', { name: new RegExp(`^${az[key]}(Esc)?$`) }))

/** The two places Print stands: the journal row and the invoice form. */
const places = {
  journal: async () => {
    wrap(<DocumentJournal kind="invoice" />)
    fireEvent.click(await screen.findByRole('button', { name: 'INV/2026/000001' }))
    return () => fireEvent.click(screen.getByRole('button', { name: az['journal.action.print'] }))
  },
  form: async () => {
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    const print = await screen.findByRole('button', { name: 'Çap: Qaimə' })
    return () => fireEvent.click(print)
  },
}

beforeEach(() => {
  resetUnsavedChanges()
  Object.defineProperty(URL, 'createObjectURL', { value: () => 'blob:x', configurable: true, writable: true })
  Object.defineProperty(URL, 'revokeObjectURL', { value: () => undefined, configurable: true, writable: true })
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
})
afterEach(async () => {
  cleanup()
  await new Promise((resolve) => setTimeout(resolve, 0))
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  localStorage.clear()
  sessionStorage.clear()
})

describe.each(Object.keys(places) as (keyof typeof places)[])('the print form asked at Print in the %s (decision 101)', (place) => {
  it('offers both papers, takes none before a press and sends form=simple only for the one without', async () => {
    const calls = api(doc())
    const print = await places[place]()

    print()
    const asked = await question()
    const buttons = within(asked).getAllByRole('button')
    expect(buttons.map((button) => button.firstChild!.textContent)).toEqual([az['print.form.full'], az['print.form.simple'], az['journal.confirm.cancel']])
    // Neither paper is marked as the usual one.
    expect(asked.querySelector('.primary')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(buttons[2]))
    expect(papers(calls)).toEqual([])

    await answer('print.form.simple')
    await waitFor(() => expect(papers(calls)).toEqual(['pdf?form=simple']))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('remembers nothing: the next Print asks again, and the full paper is the plain request', async () => {
    const calls = api(doc())
    const print = await places[place]()

    print()
    await answer('print.form.simple')
    await waitFor(() => expect(papers(calls)).toHaveLength(1))
    // A second press is ignored until the first paper has been handed to the browser.
    await waitFor(() => expect(HTMLAnchorElement.prototype.click).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(screen.getByRole<HTMLButtonElement>('button', { name: /^Çap(: Qaimə)?$/ }).disabled).toBe(false))
    print()
    await answer('print.form.full')
    await waitFor(() => expect(papers(calls)).toEqual(['pdf?form=simple', 'pdf?']))
    expect(localStorage.length + sessionStorage.length).toBe(0)
  })

  it('asks for no paper when the question is cancelled', async () => {
    const calls = api(doc())
    const print = await places[place]()

    print()
    await answer('journal.confirm.cancel')
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(papers(calls)).toEqual([])
  })

  it.each([
    ['a VAT payer’s document', doc({ isVatPayer: true }), {}],
    ['a company outside Azerbaijan', doc(), { country: 'PL' }],
    ['a company that cannot be read', doc(), { company: 500 }],
    ['a document with no tax number on either side', doc({ sellerTaxId: null, buyerTaxId: '' }), {}],
  ])('prints the one form without a question for %s', async (_case, document_, options) => {
    const calls = api(document_, options)
    const print = await places[place]()

    print()

    await waitFor(() => expect(papers(calls)).toEqual(['pdf?']))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('asks when only the buyer has a tax number', async () => {
    api(doc({ sellerTaxId: null, buyerTaxId: '1234567890' }))
    const print = await places[place]()

    print()

    expect(await question()).toBeTruthy()
  })
})

describe('the print form asked at a draft’s preview', () => {
  const preview = async () => {
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Önizləmə (PDF)' }))
  }

  it('asks when the company has a tax number now, and previews the chosen paper', async () => {
    const calls = api(draftDoc())
    await preview()

    await answer('print.form.simple')

    await waitFor(() => expect(papers(calls)).toEqual(['pdf-preview?form=simple']))
  })

  it.each([
    ['the customer has one', { customerTaxId: '1234567890' }],
    ['the customer cannot be read', { customer: 403 }],
  ])('asks, for a company with no tax number, when %s', async (_case, options) => {
    api(draftDoc(), { taxId: null, ...options })
    await preview()

    expect(await question()).toBeTruthy()
  })

  it('previews without a question when neither the company nor the customer has a tax number', async () => {
    const calls = api(draftDoc(), { taxId: null })
    await preview()

    await waitFor(() => expect(papers(calls)).toEqual(['pdf-preview?']))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})

describe('the print form on a phone', () => {
  beforeEach(() => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
  })

  it.each([
    ['journal', az['journal.action.print']],
    ['form', 'Göstər: Qaimə'],
  ])('is chosen in the %s before the PDF screen opens, which then holds that paper', async (place, button) => {
    const calls = api(doc())
    if (place === 'journal') {
      wrap(<DocumentJournal kind="invoice" />)
      fireEvent.click(await screen.findByRole('button', { name: 'INV/2026/000001' }))
    } else wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    fireEvent.click(await screen.findByRole('button', { name: button }))
    await question()
    expect(screen.queryByRole('dialog', { name: 'Qaimə INV/2026/000001' })).toBeNull()
    await answer('print.form.simple')

    expect(await screen.findByRole('dialog', { name: 'Qaimə INV/2026/000001' })).toBeTruthy()
    await waitFor(() => expect(papers(calls).length).toBeGreaterThan(0))
    expect(new Set(papers(calls))).toEqual(new Set(['pdf?form=simple']))
  })
})

describe('the print question’s answers on a phone', () => {
  it('stand one under another, each a finger high, so a long language is not cut off', async () => {
    api(doc())
    const print = await places.journal()
    print()
    expect((await question()).closest('.modal')!.classList.contains('print-form')).toBe(true)

    // jsdom applies no media queries, so the rules are read from the stylesheet.
    const phone = mediaBlock(readFileSync(fileURLToPath(new URL(['..', 'styles', 'phone.css'].join('/'), import.meta.url)), 'utf8'))
    expect(phone).toMatch(/\.confirm\.print-form \.modal-actions\s*\{[^}]*flex-direction: column/)
    expect(phone).toMatch(/\.confirm\.print-form \.modal-actions button\s*\{[^}]*min-height: 44px/)
  })
})
