import { apiFetch } from '../auth/apiFetch'
import { getJson } from '../journal/api'
import { readProblem } from '../metadata/api'

/* The company's VAT registration (GH #89) and the products left at "not subject". The company comes from the session. */

/** A record dated here means "from the company's first day": the server takes no earlier date. */
export const FROM_THE_BEGINNING = '2000-01-01'

export type VatStatus = {
  today: string
  isVatPayer: boolean
  /** Null while nothing is recorded: the company counts as a payer. */
  since: string | null
  nextChange: { effectiveFrom: string; isVatPayer: boolean } | null
}

export type VatStatusRecord = {
  id: string
  effectiveFrom: string
  isVatPayer: boolean
  recordedAt: string
  recordedBy: string | null
  replaced: boolean
}

export type VatStatusInput = { effectiveFrom: string; isVatPayer: boolean }

export type ProductAtNotSubject = { id: string; code: string; name: string; version: number }

export type NotSubjectPage = { total: number; items: ProductAtNotSubject[]; next: string | null }

/** Either the products as they were read, or every product at "not subject" but the ones named. */
export type RateChange = { vatRate: string } & (
  | { products: { id: string; version: number }[] }
  | { all: true; except: string[] }
)

export type RateChanged = {
  changed: number
  notChanged: { id: string; code: string | null; name: string | null; reason: string }[]
}

async function post(url: string, body: unknown, headers?: Record<string, string>): Promise<Response> {
  const response = await apiFetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...headers },
    body: JSON.stringify(body),
  })
  if (!response.ok) {
    throw await readProblem(response)
  }

  return response
}

export const getVatStatus = (signal?: AbortSignal) => getJson<VatStatus>('/api/sales/vat-status', signal)

/** `identity.company.manage` only; the latest effective date first. */
export const listVatStatuses = (signal?: AbortSignal) => getJson<VatStatusRecord[]>('/api/sales/vat-statuses', signal)

export async function recordVatStatus(input: VatStatusInput, idempotencyKey: string): Promise<void> {
  await post('/api/sales/vat-statuses', input, { 'Idempotency-Key': idempotencyKey })
}

export function listNotSubject(search: string, after: string | null, signal?: AbortSignal): Promise<NotSubjectPage> {
  const query = new URLSearchParams()
  if (search !== '') query.set('search', search)
  if (after !== null) query.set('after', after)
  const text = query.toString()
  return getJson<NotSubjectPage>(`/api/catalog/products/not-subject${text === '' ? '' : `?${text}`}`, signal)
}

/** Safe to send again: a product already at the rate is left alone. */
export async function changeVatRate(change: RateChange): Promise<RateChanged> {
  const response = await post('/api/catalog/products/vat-rate', change)
  return (await response.json()) as RateChanged
}
