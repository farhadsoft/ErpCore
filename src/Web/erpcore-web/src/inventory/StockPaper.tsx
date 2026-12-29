import { useIntl } from 'react-intl'
import { PrintNotices } from '../documents/PrintNotices'
import type { PrintJob } from '../documents/usePrintSheet'
import { message } from '../i18n/locale'
import type { StockDocument } from './api'
import { ReceiptPrint } from './ReceiptPrint'
import { TransferPrint } from './TransferPrint'
import type { StockDocumentNames } from './useStockDocumentNames'

/** The names of the series by the number of the line they stand on. */
function seriesByLine(document: StockDocument, series: ReadonlyMap<string, string>): Record<number, string> {
  return Object.fromEntries(
    document.lines.flatMap((line) => {
      const name = series.get(line.characteristicId ?? '')
      return name ? [[line.lineNo, name]] : []
    }),
  )
}

type Props = { kind: 'receipt' | 'transfer'; document: StockDocument; names: StockDocumentNames; job: PrintJob }

/** The sheet of a posted goods receipt or transfer while it is printed, and what is said while there is none. */
export function StockPaper({ kind, document, names, job }: Props) {
  const intl = useIntl()
  const warehouseName = (id: string | null) =>
    names.warehouses.find((warehouse) => warehouse.id === id)?.name ?? intl.formatMessage(message('sales.missing'))
  const printedAt = job.state === 'ready' ? job.printedAt : null
  const sheet = { document, products: names.products, series: seriesByLine(document, names.series), company: names.company }

  return (
    <>
      <PrintNotices job={job} />
      {printedAt && kind === 'receipt' && (
        <ReceiptPrint {...sheet} warehouse={warehouseName(document.warehouseId)} printedAt={printedAt} />
      )}
      {printedAt && kind === 'transfer' && (
        <TransferPrint
          {...sheet}
          from={warehouseName(document.warehouseId)}
          to={warehouseName(document.targetWarehouseId)}
          printedAt={printedAt}
        />
      )}
    </>
  )
}
