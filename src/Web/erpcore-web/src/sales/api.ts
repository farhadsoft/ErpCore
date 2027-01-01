import { apiFetch } from '../auth/apiFetch'
import { serverFileName } from '../download'
import { ProblemError, readProblem } from '../metadata/api'
import type { PostPayment } from './retail'
import type { WarehouseKind } from '../journal/api'

/**
 * The Sales documents the web app reads: the invoice list and the stored PDF of a posted document. The API decides who
 * may read them (`sales.read`) and which company they belong to (RLS); this module only asks and reports the answer.
 */

/** One page of the list; the API answers at most this many rows and continues with `cursor` = the last row's id. */
export const INVOICE_PAGE_SIZE = 50

/** The fields of `GET /api/sales/invoices` the list shows. Amounts are decimal strings, as everywhere on the wire. */
export interface InvoiceSummary {
  id: string
  kind: 'invoice' | 'credit_note'
  status: 'draft' | 'posted'
  number: string | null
  issueDate: string
  currency: string
  gross: string
  /** Written when the document is posted; a draft has none. */
  buyerName: string | null
  /** The customer's current name, so a draft's row can name its buyer. */
  customerName?: string | null
  customerId?: string
  warehouseId?: string | null
  /** A draft somebody marked for deletion; the server refuses to post it until the mark is taken off. */
  markedForDeletion?: boolean
  /** The order an invoice was made from, when it was made from one. */
  orderId?: string | null
  /** That order's number; a member is not told the number of another shop's order. */
  orderNumber?: string | null
  comment?: string | null
  /** The user who created it; old documents name none. */
  createdBy?: string | null
  /** Who did the work, written at posting; a draft and documents from before have none. */
  employeeId?: string | null
  employeeName?: string | null
  /** Stored with the document: false when it was made for a company that is not a VAT payer (GH #89). */
  isVatPayer?: boolean
  /** The tax numbers written at posting; a draft has none. */
  sellerTaxId?: string | null
  buyerTaxId?: string | null
  /** The list sends each document's lines; the invoice pick list names the first goods. */
  lines?: InvoiceLine[]
}

/** The paper without tax numbers; absent is the one with them, which is what the server prints by default (decision 101). */
export type PrintForm = 'simple'

/** A downloaded document: the stored bytes and the name to save them under. */
export interface InvoicePdf {
  blob: Blob
  fileName: string
}

export const failure = readProblem

/** One line of a document as the server returns it; every amount is the server's own (the SPA never computes one; the price with VAT under a price is shown only, decision 197). */
export interface InvoiceLine {
  id: string
  lineNo: number
  productId: string
  productName: string | null
  unitCode: string | null
  quantity: string
  unitPrice: string
  discountPercent: string
  vatRateCode: string | null
  vatPercent: string
  net: string
  vat: string
  gross: string
  /** `goods` or `service`; only goods can be returned. */
  productKind?: string
  /** On a price-reduction credit note, the unit price the line goes down to. */
  newUnitPrice?: string | null
  /** On a posted invoice, the quantity a credit note can still take, after posted credit notes only. */
  creditableQuantity?: string | null
  /** On a posted invoice, the unit price in force: the latest posted price change's, else the invoice's own. */
  currentUnitPrice?: string | null
  /** The series of a product kept by series, and its name. */
  characteristicId?: string | null
  characteristic?: string | null
}

/** `GET /api/sales/invoices/{id}`: the summary fields plus the header, the lines and the version a write echoes back. */
export interface InvoiceDetail extends InvoiceSummary {
  customerId: string
  saleDate: string
  dueDate: string | null
  warehouseId: string
  net: string
  vat: string
  gross: string
  exemptionBasis: string | null
  lines: InvoiceLine[]
  version: number
  /** What a credit note corrects; null on an invoice. */
  creditKind?: CreditKind | null
  /** The invoice a credit note corrects; null on an invoice. */
  correctsInvoiceId?: string | null
  priceListId?: string | null
  /** Sent with the id, so someone who may not list the price lists still reads its name. */
  priceListName?: string | null
  /**
   * On a draft made from an order: what posting will use of the money held on the order, and the rest. Left out without
   * `payments.read` and where posting would refuse the money.
   */
  advanceToApply?: string
  toPay?: string
}

export type CreditKind = 'return' | 'price'

/** The body of a new credit note: a return names quantities, a price reduction names new unit prices, never both. */
export interface CreditNoteInput {
  issueDate: string
  kind: CreditKind
  lines: { invoiceLineId: string; quantity?: string; newUnitPrice?: string }[]
}

/** The body of a create or an update. Quantity, price and discount are decimal strings with a dot, never JSON numbers. */
export interface InvoiceInput {
  customerId: string
  issueDate: string
  saleDate: string
  warehouseId: string
  dueDate: string | null
  exemptionBasis: string | null
  /** A save replaces the draft: leaving it out clears the comment. */
  comment?: string
  lines: { productId: string; quantity: string; unitPrice: string; discountPercent: string; characteristicId?: string }[]
  version?: number
  /** A save replaces the draft: leaving it out takes the price list off. */
  priceListId?: string
}

/** A price list a sales document may use (`sales.write`); the server never offers the cost prices. */
export interface PriceList {
  id: string
  name: string
  isDefault: boolean
  currency: string
}

export async function listPriceLists(signal?: AbortSignal): Promise<PriceList[]> {
  const response = await apiFetch('/api/sales/price-lists', { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as PriceList[]
}

/** At which prices the signed-in member may sell: any, down to their own limit, or the price list's only. */
export type PriceRule = 'free' | 'limit' | 'list'

/** The rule, and the price list a new document of this member starts with: '' when none is theirs. */
export type SellingRule = { rule: PriceRule; ownList: string }

export async function readPriceRule(signal?: AbortSignal): Promise<SellingRule> {
  const response = await apiFetch('/api/sales/price-rule', { signal })
  if (!response.ok) throw await failure(response)
  const { rule, priceListId } = (await response.json()) as { rule?: unknown; priceListId?: unknown }
  if (rule !== 'free' && rule !== 'limit' && rule !== 'list') throw new Error('The price rule answer names no rule.')
  return { rule, ownList: typeof priceListId === 'string' ? priceListId : '' }
}

/** The most products the server prices in one request. */
const PRICE_BATCH = 100

/** Each product's price in a list on a date, as a decimal string; a product with no price then is not in the answer. */
export async function lookUpPrices(listId: string, on: string, productIds: string[]): Promise<Map<string, string>> {
  const found = new Map<string, string>()
  for (let from = 0; from < productIds.length; from += PRICE_BATCH) {
    const query = new URLSearchParams({ on })
    for (const id of productIds.slice(from, from + PRICE_BATCH)) query.append('productId', id)
    const response = await apiFetch(`/api/sales/price-lists/${encodeURIComponent(listId)}/prices?${query}`)
    if (!response.ok) throw await failure(response)
    const answer = (await response.json()) as { prices: { productId: string; unitPrice: string }[] }
    for (const price of answer.prices) found.set(price.productId, price.unitPrice)
  }
  return found
}

export interface PagePrices {
  currency: string
  /** True where `amounts` are with VAT. */
  vatPayer: boolean
  /**
   * What the customer pays for one, by product id; a product with no price then is left out. Null where the company is a
   * payer and the price has no price with VAT: the net price is never shown as one with VAT.
   */
  amounts: Map<string, string | null>
}

/** The prices of one page of products (at most 100), for a product choice. */
export async function readPagePrices(
  listId: string,
  on: string,
  productIds: string[],
  signal?: AbortSignal,
): Promise<PagePrices> {
  const query = new URLSearchParams({ on })
  for (const id of productIds) query.append('productId', id)
  const response = await apiFetch(`/api/sales/price-lists/${encodeURIComponent(listId)}/prices?${query}`, { signal })
  if (!response.ok) throw await failure(response)
  const answer = (await response.json()) as {
    currency: string
    vatPayer: boolean
    prices: { productId: string; unitPrice: string; priceWithVat?: string | null }[]
  }
  return {
    currency: answer.currency,
    vatPayer: answer.vatPayer,
    amounts: new Map(
      answer.prices.map((price) => [price.productId, answer.vatPayer ? (price.priceWithVat ?? null) : price.unitPrice]),
    ),
  }
}

async function readDetail(response: Response): Promise<InvoiceDetail> {
  if (!response.ok) throw await failure(response)
  return (await response.json()) as InvoiceDetail
}

export async function getInvoice(id: string, signal?: AbortSignal): Promise<InvoiceDetail> {
  return readDetail(await apiFetch(`/api/sales/invoices/${encodeURIComponent(id)}`, { signal }))
}

/** Creates a draft. The `Idempotency-Key` makes a double click or a retry replay the first answer instead of a second draft. */
export async function createInvoice(
  input: InvoiceInput,
  idempotencyKey: string,
  signal?: AbortSignal,
): Promise<InvoiceDetail> {
  return readDetail(
    await apiFetch('/api/sales/invoices', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(input),
      signal,
    }),
  )
}

/** Saves a credit-note draft for a posted invoice. The draft cannot be changed afterwards, only posted. */
export async function createCreditNote(
  invoiceId: string,
  input: CreditNoteInput,
  idempotencyKey: string,
): Promise<InvoiceDetail> {
  return readDetail(
    await apiFetch(`/api/sales/invoices/${encodeURIComponent(invoiceId)}/credit-notes`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(input),
    }),
  )
}

/** What a credit note of this body would credit: the server computes it as the create does and saves nothing. */
export async function previewCreditNote(invoiceId: string, input: CreditNoteInput, signal?: AbortSignal): Promise<InvoicePreview> {
  const response = await apiFetch(`/api/sales/invoices/${encodeURIComponent(invoiceId)}/credit-notes/preview`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
    signal,
  })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as InvoicePreview
}

/** Changes a draft; `input.version` is the version the form was loaded at. */
export async function updateInvoice(id: string, input: InvoiceInput, signal?: AbortSignal): Promise<InvoiceDetail> {
  return readDetail(
    await apiFetch(`/api/sales/invoices/${encodeURIComponent(id)}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(input),
      signal,
    }),
  )
}

/** One goods product of a draft invoice against its warehouse: what is asked for and what is free there. */
export interface AvailabilityLine {
  productId: string
  productName: string
  requested: string
  onHand: string
  reservedByOthers: string
  free: string
  /** More is requested than is free. */
  short: boolean
  /** Set on a line of one series: the figures are that series'. */
  characteristicId?: string | null
  characteristic?: string | null
}

/** The goods of a draft invoice that ask for more than is free. It needs `inventory.read` too; without an answer there is none. */
export async function listShortages(id: string, signal?: AbortSignal): Promise<AvailabilityLine[]> {
  const response = await apiFetch(`/api/sales/invoices/${encodeURIComponent(id)}/availability`, { signal })
  if (!response.ok) return []
  return ((await response.json()) as { lines: AvailabilityLine[] }).lines.filter((line) => line.short)
}

/** `POST /api/sales/invoices/preview`: what a body would cost, computed by the server and saved nowhere. */
export interface InvoicePreview {
  currency: string
  net: string
  vat: string
  gross: string
  /** In the order of the lines sent. */
  lines: { lineNo: number; vatPercent: string; net: string; vat: string; gross: string }[]
  /** Whether the company is a VAT payer on the issue date that was sent. */
  isVatPayer?: boolean
}

export async function previewInvoice(input: InvoiceInput, signal?: AbortSignal): Promise<InvoicePreview> {
  const response = await apiFetch('/api/sales/invoices/preview', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
    signal,
  })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as InvoicePreview
}

/**
 * Posting's refusals the question gives: of the goods (too little now, or on the sale's earlier date, GH #889), and, when the
 * goods are short, of the date, which posting gives first (GH #1636).
 */
const CHECK_REFUSALS = [
  'inventory.insufficient_stock',
  'inventory.short_on_date',
  'inventory.sold_before_count',
  'inventory.sold_before_opening',
  'identity.period_closed',
  'sales.date_not_today',
  'sales.price_date_not_allowed',
  'sales.issue_date_out_of_order',
]

/**
 * Posting's refusal of the sale, asked before the money is taken (ERPCO-801). Null when the goods can be sold, and also when the
 * question got no answer: posting checks again, so it never holds a sale back.
 */
async function shortage(path: string, input?: InvoiceInput): Promise<ProblemError | null> {
  try {
    const response = await apiFetch(path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: input && JSON.stringify(input),
    })
    // A closed period answers 400, the others 409: the code decides.
    if (response.ok) return null
    const refusal = await failure(response)
    return refusal instanceof ProblemError && CHECK_REFUSALS.includes(refusal.code ?? '') ? refusal : null
  } catch {
    return null
  }
}

/**
 * The same question while the sale is being typed (ERPCO-993): the refusal for short stock, null when every line can leave, and
 * undefined when nothing was learnt about stock, so what the screen already says stays.
 */
export async function liveShortage(input: InvoiceInput, signal: AbortSignal): Promise<ProblemError | null | undefined> {
  try {
    const response = await apiFetch('/api/sales/invoices/stock-check', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(input),
      signal,
    })
    if (response.ok) return null
    const refusal = await failure(response)
    return refusal instanceof ProblemError && refusal.code === 'inventory.insufficient_stock' ? refusal : undefined
  } catch {
    return undefined
  }
}

/** The sale on screen, saved or not. */
export const saleShortage = (input: InvoiceInput) => shortage('/api/sales/invoices/stock-check', input)

/** A draft as it is stored, which its list posts. */
export const draftShortage = (id: string) => shortage(`/api/sales/invoices/${encodeURIComponent(id)}/stock-check`)

/** Marks a draft for deletion, or takes the mark off; asking twice changes nothing. */
export async function markInvoice(id: string, marked: boolean): Promise<void> {
  const response = await apiFetch(
    `/api/sales/invoices/${encodeURIComponent(id)}/${marked ? 'mark' : 'unmark'}-for-deletion`,
    { method: 'POST' },
  )
  if (!response.ok) throw await failure(response)
}

/** What the list can be narrowed to on the server: kind, status, issue date, search text and issuing warehouse. */
export interface InvoiceListFilter {
  kind?: InvoiceSummary['kind']
  /** `marked` is the drafts marked for deletion; `draft` leaves them out. */
  status?: InvoiceSummary['status'] | 'marked'
  /** `yyyy-MM-dd`, inclusive. */
  from?: string
  to?: string
  customerId?: string
  /** Matches the number, the printed buyer name or the customer's name. */
  q?: string
  warehouseId?: string
  /** Only the credit notes of this invoice (the document structure). */
  correctsInvoiceId?: string
}

/** The invoices and credit notes in the API's order: newest first. */
export async function listInvoices(
  cursor: string | null = null,
  signal?: AbortSignal,
  filter: InvoiceListFilter = {},
): Promise<InvoiceSummary[]> {
  const query = new URLSearchParams({ limit: String(INVOICE_PAGE_SIZE) })
  for (const [name, value] of Object.entries(filter)) {
    if (value) query.set(name, value)
  }
  if (cursor) query.set('cursor', cursor)
  const response = await apiFetch(`/api/sales/invoices?${query}`, { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as InvoiceSummary[]
}

/** A warehouse as the journal needs it: its id and the name to show. */
export interface WarehouseName {
  id: string
  code?: string
  name: string
  isActive?: boolean
  kind?: WarehouseKind
}

/** The company's warehouses, read once so a journal row can show a name instead of an id. */
export async function listWarehouses(signal?: AbortSignal): Promise<WarehouseName[]> {
  const response = await apiFetch('/api/inventory/warehouses', { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as WarehouseName[]
}

export async function createWarehouse(input: { code: string; name: string; isActive: boolean }): Promise<WarehouseName> {
  const response = await apiFetch('/api/inventory/warehouses', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as WarehouseName
}

/**
 * Posts a draft: the document gets its number and can no longer change. The `Idempotency-Key` makes a repeated click (or a retry
 * after a lost answer) replay the first answer instead of posting twice. `version` is the one the user was shown: a draft changed
 * elsewhere since is refused with `sales.stale_version` (decision 122).
 */
export async function postInvoice(
  id: string,
  version: number,
  idempotencyKey: string,
  employeeId?: string,
  payment?: PostPayment,
): Promise<void> {
  const response = await apiFetch(`/api/sales/invoices/${encodeURIComponent(id)}/post`, {
    method: 'POST',
    // Without a name the server takes the signed-in user's own record.
    headers: { 'Idempotency-Key': idempotencyKey, 'Content-Type': 'application/json' },
    body: JSON.stringify({ version, ...(employeeId ? { employeeId } : {}), ...(payment ? { payment } : {}) }),
  })
  if (!response.ok) throw await failure(response)
  window.dispatchEvent(new Event(POSTED))
}

const POSTED = 'erpcore:sale-posted'

/** Says when a sale or a credit note is posted, from a list or from its own window. */
export function onSalePosted(listener: () => void): () => void {
  window.addEventListener(POSTED, listener)
  return () => window.removeEventListener(POSTED, listener)
}

/**
 * The stored PDF of a posted document, fetched rather than linked: the tab never leaves the app, an error comes back as a problem the
 * page can show, and the service worker is not involved (it only answers navigations). A non-OK answer is never handed back as a
 * "PDF": a 409 for a draft, a 404 or a 500 integrity failure reject with the problem; a 403 rejects with `ForbiddenError`.
 */
export async function downloadInvoicePdf(
  invoice: Pick<InvoiceSummary, 'id' | 'number'>,
  signal?: AbortSignal,
  form?: PrintForm,
): Promise<InvoicePdf> {
  return downloadPdf(invoice, 'pdf', signal, form)
}

/** A draft as it would print, watermarked and stored nowhere; a posted document answers 409 (it has its stored PDF). */
export async function downloadDraftPreview(
  invoice: Pick<InvoiceSummary, 'id' | 'number'>,
  signal?: AbortSignal,
  form?: PrintForm,
): Promise<InvoicePdf> {
  return downloadPdf(invoice, 'pdf-preview', signal, form)
}

async function downloadPdf(
  invoice: Pick<InvoiceSummary, 'id' | 'number'>,
  resource: 'pdf' | 'pdf-preview',
  signal?: AbortSignal,
  form?: PrintForm,
): Promise<InvoicePdf> {
  const query = form ? `?form=${form}` : ''
  const response = await apiFetch(`/api/sales/invoices/${encodeURIComponent(invoice.id)}/${resource}${query}`, { signal })
  if (!response.ok) throw await failure(response)
  const blob = await response.blob()
  return { blob, fileName: pdfFileName(response.headers.get('Content-Disposition'), invoice) }
}

/** The name to save the document under: the server's, then the number with `/` turned into `-` (the server's own rule). */
export function pdfFileName(header: string | null, invoice: Pick<InvoiceSummary, 'id' | 'number'>): string {
  return serverFileName(header) ?? `${(invoice.number ?? invoice.id).replace(/[\\/]/g, '-')}.pdf`
}
