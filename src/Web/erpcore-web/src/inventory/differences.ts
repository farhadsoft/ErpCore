import { getJson } from '../journal/api'

/** The report "Transfer differences and losses" (decision 57, transfer plan 3.11). */

export interface DifferenceAction {
  action: 'received' | 'return_confirmed' | 'returned' | 'written_off'
  date: string
  at: string
  by: string
}

interface Money {
  amount: string
  currency: string
}

/** One sent line with a difference, or goods noted as extra, which have no quantities. Costs come only to a member who may see them. */
export interface DifferenceRow {
  id: string
  documentId: string
  number: string
  sentDate: string
  fromWarehouseId: string
  toWarehouseId: string
  lineNo: number | null
  productId: string
  reasons: string[]
  note: string | null
  short?: string
  damaged?: string
  takenIn?: string
  sentBack?: string
  neverArrived?: string
  writtenOff?: string
  writtenOffOn?: string
  stillOpen?: string
  goingBack?: string
  writtenOffCost?: Money
  stillOpenCost?: Money
  recorded: DifferenceAction
  last: DifferenceAction | null
}

/** A page of the report; the count and the two totals cover every row of the filters. */
export interface DifferencePage {
  items: DifferenceRow[]
  nextCursor: string | null
  count: number
  currency?: string
  writtenOffCost?: Money
  stillOpenCost?: Money
}

const PATH = '/api/inventory/transfer-differences'

export function listDifferences(query: URLSearchParams, signal?: AbortSignal): Promise<DifferencePage> {
  return getJson<DifferencePage>(`${PATH}?${query}`, signal)
}

export function differencesExportLink(format: 'csv' | 'xlsx', query: string): string {
  const parameters = new URLSearchParams(query)
  parameters.set('format', format)
  return `${PATH}/export?${parameters}`
}
