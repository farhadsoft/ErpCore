import { apiFetch } from '../auth/apiFetch'
import type { DisplayFormat } from '../i18n/format'
import { getJson, type VatRate } from '../journal/api'
import { readProblem } from '../metadata/api'

/* The settings endpoints. Every one of them takes the company from the session, never from the request. */

async function send(url: string, init: RequestInit): Promise<Response> {
  const response = await apiFetch(url, init)
  if (!response.ok) {
    throw await readProblem(response)
  }

  return response
}

const put = (url: string, body: unknown) =>
  send(url, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })

/** The company profile as the form holds it: an empty box is an empty string. */
export type Company = {
  name: string
  taxId: string
  addressLine1: string
  addressLine2: string
  city: string
  postalCode: string
  email: string
  phone: string
}

export const COMPANY_FIELDS = [
  'name',
  'taxId',
  'addressLine1',
  'addressLine2',
  'city',
  'postalCode',
  'email',
  'phone',
] as const satisfies ReadonlyArray<keyof Company>

/** `baseCurrency` is set when the company is created and no request changes it, so it is not part of the form. */
export async function getCompany(
  signal?: AbortSignal,
): Promise<{ company: Company; hasLogo: boolean; baseCurrency: string; paymentTermDays: number | null }> {
  const body = await getJson<
    Partial<Record<keyof Company, string | null>> & {
      hasLogo?: boolean
      baseCurrency?: string | null
      paymentTermDays?: number | null
    }
  >('/api/identity/company', signal)
  const company = Object.fromEntries(COMPANY_FIELDS.map((field) => [field, body[field] ?? ''])) as Company
  return {
    company,
    hasLogo: body.hasLogo === true,
    baseCurrency: body.baseCurrency ?? '',
    paymentTermDays: body.paymentTermDays ?? null,
  }
}

/** The whole profile; an empty box is sent as no value. */
export async function saveCompany(company: Company): Promise<void> {
  const body = Object.fromEntries(
    COMPANY_FIELDS.map((field) => [field, company[field].trim() === '' ? null : company[field].trim()]),
  )
  await put('/api/identity/company', body)
}

/** The company's session lifetime in whole hours, with the bounds the server holds (`identity.company.manage`). */
export type SessionLifetime = { hours: number; minHours: number; maxHours: number }

export const getSessionLifetime = (signal?: AbortSignal) =>
  getJson<SessionLifetime>('/api/identity/company/session-lifetime', signal)

/** A 400 (`identity.session_lifetime_invalid`) means the number is outside the bounds or not whole. */
export async function saveSessionLifetime(hours: number): Promise<void> {
  await put('/api/identity/company/session-lifetime', { hours })
}

/** The legal details as the form holds them: an empty box is an empty string. */
export type LegalDetails = {
  iban: string
  secondTaxId: string
  legalForm: string
  issueEQaime: boolean
}

export async function getLegalDetails(signal?: AbortSignal): Promise<LegalDetails> {
  const body = await getJson<{ iban?: string | null; secondTaxId?: string | null; legalForm?: string | null; issueEQaime?: boolean }>(
    '/api/identity/company',
    signal,
  )
  return {
    iban: body.iban ?? '',
    secondTaxId: body.secondTaxId ?? '',
    legalForm: body.legalForm ?? '',
    issueEQaime: body.issueEQaime !== false,
  }
}

/** Their own request, so saving the profile never blanks them. All four are sent; an empty box is sent as no value. */
export async function saveLegalDetails({ iban, secondTaxId, legalForm, issueEQaime }: LegalDetails): Promise<void> {
  const text = (value: string) => value.trim() || null
  await put('/api/identity/company/legal', {
    iban: text(iban),
    secondTaxId: text(secondTaxId),
    legalForm: text(legalForm),
    issueEQaime,
  })
}

export async function uploadLogo(file: File): Promise<void> {
  const form = new FormData()
  form.append('file', file)
  await send('/api/identity/company/logo', { method: 'PUT', body: form })
}

/** The company's saved display format, or null when it saved none. */
export async function getCompanyFormat(signal?: AbortSignal): Promise<DisplayFormat | null> {
  const body = await getJson<{ format?: DisplayFormat | null }>('/api/identity/company/display-format', signal)
  return body.format ?? null
}

export async function saveCompanyFormat(format: DisplayFormat | null): Promise<void> {
  await put('/api/identity/company/display-format', { format })
}

export async function setVatRate(code: string, isEnabled: boolean, isDefault: boolean): Promise<void> {
  await put(`/api/catalog/vat-rates/${encodeURIComponent(code)}`, { isEnabled, isDefault })
}

export const listVatRates = (signal?: AbortSignal) => getJson<VatRate[]>('/api/catalog/vat-rates', signal)

/** `useCharacteristics`, the company's switch for stock by series, is absent from a server that does not have it. */
export type InventorySettings = { allowNegativeStock: boolean; requireTransferReceipt: boolean; useCharacteristics?: boolean }

export const getInventorySettings = (signal?: AbortSignal) =>
  getJson<InventorySettings>('/api/inventory/settings', signal)

/** Only what the screen changes: the loaded answer holds other switches, and sending one back would set it again. */
export async function saveInventorySettings(
  { allowNegativeStock, requireTransferReceipt, useCharacteristics }: InventorySettings,
  saved?: InventorySettings,
): Promise<InventorySettings> {
  const switched = useCharacteristics !== saved?.useCharacteristics
  const response = await put('/api/inventory/settings', {
    allowNegativeStock,
    requireTransferReceipt,
    ...(switched && { useCharacteristics }),
  })
  return (await response.json()) as InventorySettings
}

export function getCalendar(
  signal?: AbortSignal,
): Promise<{ timeZone: string; today: string; closedUntil?: string | null }> {
  return getJson<{ timeZone: string; today: string; closedUntil?: string | null }>('/api/identity/company/calendar', signal)
}

export async function saveTimeZone(timeZone: string): Promise<void> {
  await put('/api/identity/company/time-zone', { timeZone })
}

/** The days from the issue date to the due date of an invoice without one; null puts the 14 days back (GH #74). */
export async function savePaymentTerm(days: number | null): Promise<void> {
  await put('/api/identity/company/payment-term', { days })
}

/** The last closed day; null reopens every period. */
export async function saveClosedUntil(closedUntil: string | null): Promise<void> {
  await put('/api/identity/company/closed-until', { closedUntil })
}
