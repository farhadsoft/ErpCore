import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { FormButton } from '../documents/DocumentChrome'
import { usePrintSheet, type PaperState } from '../documents/usePrintSheet'
import { message } from '../i18n/locale'
import { getStockDocument, type StockDocument } from './api'
import { StockPaper } from './StockPaper'
import { useStockDocumentNames } from './useStockDocumentNames'

/** Until the stored document is read there is nothing to name. */
const unread = (kind: 'receipt' | 'transfer', id: string): StockDocument => ({
  id,
  kind,
  status: 'posted',
  number: null,
  documentDate: '',
  warehouseId: '',
  targetWarehouseId: null,
  comment: null,
  lines: [],
})

type Props = {
  kind: 'receipt' | 'transfer'
  id: string
  /** Where the form shows what is said about the print; the button itself stands in the toolbar. */
  notices: HTMLElement | null
}

/**
 * Print on the form right after its post (ERPCO-772). The paper is of the document as the server stored it, never of what was
 * typed: its number, its rounding, and costs only for who may see them.
 */
export function PostedPrint({ kind, id, notices }: Props) {
  const intl = useIntl()
  const [stored, setStored] = useState<StockDocument | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [failed, setFailed] = useState(-1)

  useEffect(() => {
    if (stored) return
    const abort = new AbortController()
    getStockDocument(id, abort.signal).then(
      (read) => !abort.signal.aborted && setStored(read),
      () => !abort.signal.aborted && setFailed(attempt),
    )
    return () => abort.abort()
  }, [id, stored, attempt])

  const document = stored ?? unread(kind, id)
  const names = useStockDocumentNames(document, true)
  const state: PaperState = stored ? names.state : failed === attempt ? 'failed' : 'loading'
  const job = usePrintSheet({
    state,
    readAgain: () => {
      setAttempt((current) => current + 1)
      names.readAgain()
    },
  })

  return (
    <>
      <FormButton text={intl.formatMessage(message('reports.print'))} busy={job.waiting} onClick={job.print} />
      {notices && createPortal(<StockPaper kind={kind} document={document} names={names} job={job} />, notices)}
    </>
  )
}
