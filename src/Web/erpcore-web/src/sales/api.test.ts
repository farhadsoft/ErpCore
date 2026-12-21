import { afterEach, describe, expect, it, vi } from 'vitest'
import { ForbiddenError } from '../auth/apiFetch'
import { ProblemError } from '../metadata/api'
import { INVOICE_PAGE_SIZE, downloadInvoicePdf, listInvoices } from './api'

const invoice = { id: '0193a5b2-0000-7000-8000-000000000001', number: 'INV/2026/000001' }

function pdfResponse(headers: Record<string, string> = {}) {
  return new Response('%PDF-1.7 test', { status: 200, headers: { 'Content-Type': 'application/pdf', ...headers } })
}

function problemResponse(status: number, title: string, code?: string) {
  return new Response(JSON.stringify({ status, title, code }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

function stubFetch(response: Response) {
  const fetch = vi.fn<(input: RequestInfo | URL, init?: RequestInit) => Promise<Response>>(async () => response)
  vi.stubGlobal('fetch', fetch)
  return fetch
}

describe('downloadInvoicePdf', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('requests the pdf with credentials, not by navigating the tab', async () => {
    const fetch = stubFetch(pdfResponse())

    const pdf = await downloadInvoicePdf(invoice)

    expect(fetch).toHaveBeenCalledTimes(1)
    const [url, init] = fetch.mock.calls[0]
    expect(String(url)).toBe(`/api/sales/invoices/${invoice.id}/pdf`)
    expect(init).toMatchObject({ method: 'GET', credentials: 'same-origin' })
    expect(await pdf.blob.text()).toBe('%PDF-1.7 test')
  })

  it.each([
    ["attachment; filename=INV-2026-000001.pdf; filename*=UTF-8''INV-2026-000001.pdf", 'INV-2026-000001.pdf'],
    ["attachment; filename=fallback.pdf; filename*=UTF-8''Qaim%C9%99-7.pdf", 'Qaimə-7.pdf'],
    ['attachment; filename="INV 7.pdf"', 'INV 7.pdf'],
    ['attachment; filename=CN-2026-000003.pdf', 'CN-2026-000003.pdf'],
    ['attachment; filename="../../etc/passwd.pdf"', 'passwd.pdf'],
    ["attachment; filename*=UTF-8''..%2F..%2Fevil.pdf", 'evil.pdf'],
    ['attachment; filename="C:\\temp\\x.pdf"', 'x.pdf'],
    ['attachment; filename=".."', 'INV-2026-000001.pdf'],
    ['attachment', 'INV-2026-000001.pdf'],
  ])('names the file from %j as %s', async (header, expected) => {
    stubFetch(pdfResponse({ 'Content-Disposition': header }))

    const pdf = await downloadInvoicePdf(invoice)

    expect(pdf.fileName).toBe(expected)
    expect(pdf.fileName).not.toMatch(/[\\/]/)
  })

  it('names the file after the number when the header is missing', async () => {
    stubFetch(pdfResponse())

    expect((await downloadInvoicePdf(invoice)).fileName).toBe('INV-2026-000001.pdf')
  })

  it.each([
    [409, 'A draft has no document yet.', 'sales.invoice_not_posted'],
    [404, 'Invoice not found.', 'sales.invoice_not_found'],
    [500, 'The stored document failed its integrity check.', 'sales.document_integrity'],
  ])('rejects a %i with the problem title and code, never as a pdf', async (status, title, code) => {
    stubFetch(problemResponse(status, title, code))

    const failure = await downloadInvoicePdf(invoice).catch((cause: unknown) => cause)

    expect(failure).toBeInstanceOf(ProblemError)
    expect(failure).toMatchObject({ status, code, message: title })
  })

  it('rejects a 403 as access denied', async () => {
    stubFetch(problemResponse(403, 'You do not have the sales.read permission.'))

    await expect(downloadInvoicePdf(invoice)).rejects.toBeInstanceOf(ForbiddenError)
  })
})

describe('listInvoices', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('asks for one page of 50 from the start', async () => {
    const fetch = stubFetch(new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } }))

    await listInvoices()

    const url = new URL(String(fetch.mock.calls[0][0]), 'http://localhost')
    expect(url.pathname).toBe('/api/sales/invoices')
    expect(url.searchParams.get('limit')).toBe(String(INVOICE_PAGE_SIZE))
    expect(INVOICE_PAGE_SIZE).toBe(50)
    expect(url.searchParams.has('cursor')).toBe(false)
  })

  it('continues after the last row it already has', async () => {
    const fetch = stubFetch(new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } }))

    await listInvoices('0193a5b2-0000-7000-8000-000000000050')

    const url = new URL(String(fetch.mock.calls[0][0]), 'http://localhost')
    expect(url.searchParams.get('cursor')).toBe('0193a5b2-0000-7000-8000-000000000050')
  })

  it('rejects a failed list with the problem title', async () => {
    stubFetch(problemResponse(500, 'Something broke.', 'sales.broke'))

    await expect(listInvoices()).rejects.toMatchObject({ status: 500, message: 'Something broke.' })
  })
})
