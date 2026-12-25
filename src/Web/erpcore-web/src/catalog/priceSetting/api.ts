import { apiFetch } from '../../auth/apiFetch'
import { getJson, withQuery } from '../../journal/api'
import { jsonRequest, readJson, readProblem } from '../../metadata/api'

/** The price setting document's endpoints (GH #775). Prices stay the decimal strings of the wire. */

const BASE = '/api/catalog/price-setting'
const DOCUMENTS = `${BASE}/documents`

export type PriceDocumentStatus = 'draft' | 'posted' | 'unposted'

export type PriceDocumentRow = {
  id: string
  number: string | null
  documentDate: string
  status: PriceDocumentStatus
  comment: string | null
  createdBy: string | null
  listCount: number
  productCount: number
}

export type PriceCell = { priceListId: string; newUnitPrice: string | null }

export type PriceDocumentLine = { productId: string; code: string; name: string; unitCode: string; cells: PriceCell[] }

export type PriceDocument = {
  id: string
  number: string | null
  documentDate: string
  status: PriceDocumentStatus
  comment: string | null
  zeroPricesOff: boolean
  createdBy: string | null
  version: number
  lists: { priceListId: string; name: string; position: number }[]
  lines: PriceDocumentLine[]
}

export type DraftInput = {
  documentDate: string
  comment: string
  zeroPricesOff: boolean
  priceListIds: string[]
  lines: { productId: string; cells: { priceListId: string; newUnitPrice: string }[] }[]
  version?: number
}

/** A product as the fill and the current-price reads answer it. */
export type FillProduct = {
  productId: string
  code: string
  name: string
  unitCode: string
  /** The source price, on a copy from another price type. */
  fromPrice?: string | null
  prices: { priceListId: string; unitPrice: string }[]
}

export type FillRequest = {
  mode: 'group' | 'all' | 'without-price' | 'copy'
  groupId?: string
  fromListId?: string
  priceListIds: string[]
  on: string
}

/** The most products one current-price read names. */
export const CURRENT_CHUNK = 100

export const listPriceDocuments = (from: string | undefined, to: string | undefined, signal: AbortSignal) =>
  getJson<PriceDocumentRow[]>(withQuery(DOCUMENTS, { from, to }), signal)

export const getPriceDocument = (id: string, signal?: AbortSignal) =>
  getJson<PriceDocument>(`${DOCUMENTS}/${encodeURIComponent(id)}`, signal)

async function send(url: string, request: RequestInit): Promise<Response> {
  const response = await apiFetch(url, request)
  if (!response.ok) throw await readProblem(response)
  return response
}

/** A new draft without an `id`, else the change of the draft that was read at `input.version`. */
export async function savePriceDocument(id: string | null, input: DraftInput): Promise<PriceDocument> {
  const url = id === null ? DOCUMENTS : `${DOCUMENTS}/${encodeURIComponent(id)}`
  return readJson<PriceDocument>(await send(url, jsonRequest(input, id === null ? 'POST' : 'PUT')))
}

export const deletePriceDocument = async (id: string): Promise<void> => {
  await send(`${DOCUMENTS}/${encodeURIComponent(id)}`, { method: 'DELETE' })
}

/** Posts the draft that was read at `version`; one changed elsewhere since is refused with `catalog.write_contended`. */
export async function postPriceDocument(id: string, version: number): Promise<PriceDocument> {
  return readJson<PriceDocument>(
    await send(`${DOCUMENTS}/${encodeURIComponent(id)}/post`, jsonRequest({ version }, 'POST')),
  )
}

export async function unpostPriceDocument(id: string): Promise<PriceDocument> {
  return readJson<PriceDocument>(await send(`${DOCUMENTS}/${encodeURIComponent(id)}/unpost`, { method: 'POST' }))
}

function query(path: string, lists: string[], params: [string, string][]): string {
  const search = new URLSearchParams(params)
  for (const id of lists) search.append('priceListId', id)
  return `${path}?${search.toString()}`
}

export async function fillProducts(request: FillRequest, signal?: AbortSignal): Promise<FillProduct[]> {
  const params: [string, string][] = [
    ['mode', request.mode],
    ['on', request.on],
  ]
  if (request.groupId) params.push(['groupId', request.groupId])
  if (request.fromListId) params.push(['fromListId', request.fromListId])
  const answer = await getJson<{ products: FillProduct[] }>(query(`${BASE}/fill`, request.priceListIds, params), signal)
  return answer.products
}

export async function currentPrices(
  productIds: string[],
  priceListIds: string[],
  on: string,
  signal?: AbortSignal,
): Promise<FillProduct[]> {
  const params: [string, string][] = [['on', on], ...productIds.map((id): [string, string] => ['productId', id])]
  const answer = await getJson<{ products: FillProduct[] }>(
    query(`${BASE}/current-prices`, priceListIds, params),
    signal,
  )
  return answer.products
}

export type PriceSettings = { allowPastDates: boolean }

export const getPriceSettings = (signal?: AbortSignal) =>
  getJson<PriceSettings>('/api/catalog/price-settings', signal)

export async function savePriceSettings(settings: PriceSettings): Promise<PriceSettings> {
  return readJson<PriceSettings>(await send('/api/catalog/price-settings', jsonRequest(settings, 'PUT')))
}
