import { useState } from 'react'
import type { PaperState } from '../documents/usePrintSheet'
import type { Warehouse } from '../journal/api'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { useSeriesRead } from '../series/useSeriesNames'
import { NO_COMPANY_HEAD, useCompanyHead } from '../settings/useCompanyHead'
import type { StockDocument } from './api'
import { useWarehouseList } from './useWarehouses'

const NONE: Warehouse[] = []

export type StockDocumentNames = ReturnType<typeof useStockDocumentNames>

/**
 * The names a stock document shows: its products, their series and the warehouses. `state` says whether all of them are read,
 * for a sheet `onPaper`, which must not go out with dashes; that one also waits for the company's head. A record that no longer
 * exists is read too: its dash is the truth.
 */
export function useStockDocumentNames(document: StockDocument, onPaper: boolean) {
  const [attempt, setAttempt] = useState(0)
  const [failed, setFailed] = useState(-1)
  // Goods that arrived and were never sent are only in the receipts.
  const productIds = [...document.lines, ...(document.receipts ?? []).flatMap((receipt) => receipt.lines)].map((line) => line.productId)
  const products = useRecordSummaries('product', productIds, attempt, setFailed)
  const series = useSeriesRead(
    document.lines.flatMap((line) => (line.characteristicId ? [line.productId] : [])),
    attempt,
    setFailed,
  )
  const warehouses = useWarehouseList(attempt, setFailed)
  const company = useCompanyHead(onPaper)

  const read = (company !== null || !onPaper) && warehouses !== null && series.complete && productIds.every((id) => id in products)
  const state: PaperState = read ? 'ready' : failed === attempt ? 'failed' : 'loading'
  return {
    products,
    series: series.names,
    warehouses: warehouses ?? NONE,
    company: company ?? NO_COMPANY_HEAD,
    state,
    readAgain: () => setAttempt((current) => current + 1),
  }
}
