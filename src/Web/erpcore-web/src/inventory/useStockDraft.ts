import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { newLineKey } from '../documents/draft'
import { trimZeros } from '../i18n/format'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { useSeriesRead } from '../series/useSeriesNames'
import { getStockDraft, type StockDraft } from './api'
import { blankLine, NONE, type StockFields } from './stockDraft'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouseList } from './useWarehouses'

export type StoredDraft = { draft: StockDraft; fields: StockFields }

/** `posted`: somebody posted it, and its id is now that of the document. */
type Read = { stored?: StoredDraft; posted?: boolean; failure?: { text: string; cause: unknown }; retry: () => void }

/** A saved draft with the names of what it holds: the form is not shown before they are read. */
export function useStockDraft(id: string): Read {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const missing = intl.formatMessage(message('sales.missing'))
  const [draft, setDraft] = useState<StockDraft | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [refused, setRefused] = useState<{ attempt: number; cause: unknown } | null>(null)
  // A name that could not be read, by the attempt that failed.
  const [unnamed, setUnnamed] = useState<number | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    getStockDraft(id, abort.signal).then(
      (read) => !abort.signal.aborted && setDraft(read),
      (cause: unknown) => !abort.signal.aborted && setRefused({ attempt, cause }),
    )
    return () => abort.abort()
  }, [id, attempt])

  const lines = draft?.lines ?? []
  const products = useRecordSummaries('product', lines.map((line) => line.productId), attempt, setUnnamed)
  const warehouses = useWarehouseList(attempt, setUnnamed)
  const series = useSeriesRead(
    lines.filter((line) => line.characteristicId).map((line) => line.productId),
    attempt,
    setUnnamed,
  )

  const retry = () => setAttempt((previous) => previous + 1)
  const failed = refused?.attempt === attempt ? refused.cause : undefined
  if (failed instanceof ProblemError && failed.code === 'inventory.draft_posted') return { posted: true, retry }
  if (failed !== undefined) return { failure: { text: reason(failed).text, cause: failed }, retry }

  if (!draft || !warehouses || !series.complete || lines.some((line) => !products[line.productId])) {
    if (unnamed !== attempt) return { retry }
    return { failure: { text: intl.formatMessage(message('stockDraft.namesFailed')), cause: null }, retry }
  }

  const place = (warehouseId: string | null) =>
    warehouseId ? { id: warehouseId, label: warehouses.find((one) => one.id === warehouseId)?.name ?? missing } : NONE
  return {
    retry,
    stored: {
      draft,
      fields: {
        warehouse: place(draft.warehouseId),
        target: place(draft.targetWarehouseId),
        supplier: draft.supplierId ? { id: draft.supplierId, label: draft.supplierName || missing } : NONE,
        supplierNumber: draft.supplierDocumentNumber ?? '',
        comment: draft.comment ?? '',
        lines:
          lines.length === 0
            ? [blankLine()]
            : lines.map((line) => {
                const product = products[line.productId]
                const costHidden = (line.costTyped && line.unitCost == null) || undefined
                return {
                  key: newLineKey(),
                  id: line.id,
                  productId: line.productId,
                  productLabel: product.name || missing,
                  unit: product.unit ?? undefined,
                  code: product.code ?? undefined,
                  quantity: trimZeros(line.quantity ?? ''),
                  unitCost: trimZeros(line.unitCost ?? ''),
                  stateId: line.stateId ?? undefined,
                  costKept: costHidden,
                  costHidden,
                  series: {
                    id: line.characteristicId ?? '',
                    name: line.characteristic ?? (line.characteristicId ? (series.names.get(line.characteristicId) ?? '') : ''),
                  },
                }
              }),
      },
    },
  }
}
