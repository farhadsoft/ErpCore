import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, stored, stubApi } from './testing'

const member = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', ...member } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => {
  resetUnsavedChanges()
  member.permissions = ['*']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function open(locale: 'az' | 'en', patch: Parameters<typeof stored>[0]) {
  stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [{ ...line, unitCode: 'LTR' }], ...patch })) })
  return render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
      <InvoiceForm id="i-1" onClose={() => undefined} />
    </IntlProvider>,
  )
}

const posted = { status: 'posted', number: 'FV/2026/0001' } as const
const sales = ['sales.read', 'sales.write', 'sales.post']
const said = (node: Element) => node.textContent!.replaceAll('\u00a0', ' ')

/* The second walk of 23 Dec, rows 14 and 15 (GH #1005). */
describe('the question before posting an invoice', () => {
  it.each([
    ['az', 'Təsdiqlə', 'Yekun məbləğ23,60 ₼'],
    ['en', 'Post', 'TotalAZN 23.60'],
  ] as const)('labels the total with VAT as the document does, in %s', async (locale, post, total) => {
    open(locale, {})
    await screen.findAllByDisplayValue('2026-12-05')
    fireEvent.click(await screen.findByRole('button', { name: post }))

    const dialog = await screen.findByRole('alertdialog')
    await waitFor(() => expect(said(dialog)).toContain(total))
    expect(said(dialog)).not.toMatch(/Amount|(?<!Yekun )Məbləğ/)
  })
})

describe('the notice on a posted document', () => {
  it.each([
    ['az', 'Təsdiqlənmiş sənəd dəyişdirilə bilməz; düzəliş kredit qaiməsi ilə edilir. Onu mühasib və ya administrator yarada bilər.'],
    ['en', 'A posted document cannot be changed; correct it with a credit note. An accountant or an administrator can create one.'],
  ] as const)('says who can make a credit note to a member who cannot, in %s', async (locale, notice) => {
    member.permissions = sales
    open(locale, posted)

    expect(await screen.findByText(notice)).toBeTruthy()
  })

  it.each([
    ['az', 'Təsdiqlənmiş sənəd dəyişdirilə bilməz; düzəliş kredit qaiməsi ilə edilir.'],
    ['en', 'A posted document cannot be changed; correct it with a credit note.'],
  ] as const)('stays short for a member who can make one, in %s', async (locale, notice) => {
    open(locale, posted)

    expect(await screen.findByText(notice)).toBeTruthy()
  })

  it('says nothing about a correction on a posted credit note', async () => {
    member.permissions = sales
    open('az', { ...posted, kind: 'credit_note', creditKind: 'return', correctsInvoiceId: 'i-0', number: 'KOR/2026/0001' })

    await screen.findByRole('heading', { name: /KOR\/2026\/0001/ })
    expect(document.body.textContent).not.toContain('dəyişdirilə bilməz')
  })
})
