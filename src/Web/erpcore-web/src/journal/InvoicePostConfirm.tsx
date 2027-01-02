import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { ClosedDateNotice } from '../documents/ClosedDateNotice'
import { MoneyText } from '../i18n/displayFormat'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { getInvoice, type InvoiceDetail, type InvoiceSummary } from '../sales/api'
import { PostConfirm, type ShopDebt } from './PostConfirm'
import type { PostedLines } from './PostLines'

/**
 * The question before an invoice is posted from its list: the row has no lines, so the invoice is read when the question
 * opens, and Yes waits for it (GH #968). The list posts invoices only; a credit note is posted from its form.
 */
export function InvoicePostConfirm({
  row,
  details,
  debtOf,
  onConfirm,
  onCancel,
}: {
  row: InvoiceSummary
  /** What the question says of the document: of the one read for it, and of the row only until that read answers. */
  details: (read: InvoiceDetail | null) => ConfirmDetail[]
  /** Yes, with the document as it was read for the question: its version is posted and a refusal is worded from its lines. */
  onConfirm: (detail: InvoiceDetail) => void
  onCancel: () => void
  /** What the document read for the question will leave owed, if it is a shop's sale on credit. */
  debtOf?: (read: InvoiceDetail) => ShopDebt | undefined
}) {
  const intl = useIntl()
  const [attempt, setAttempt] = useState(0)
  const [read, setRead] = useState<{ attempt: number; detail: InvoiceDetail | null } | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    getInvoice(row.id, abort.signal).then(
      (detail) => !abort.signal.aborted && setRead({ attempt, detail }),
      () => !abort.signal.aborted && setRead({ attempt, detail: null }),
    )
    return () => abort.abort()
  }, [row.id, attempt])

  const answered = read?.attempt === attempt ? read : null
  const detail = answered?.detail
  // The invoice's own read names no customer: one that is no longer the row's is read from the catalog, and Yes waits for it.
  const other = detail && row.customerId && detail.customerId !== row.customerId ? detail.customerId : ''
  const [nameFailed, setNameFailed] = useState<number | null>(null)
  const customers = useRecordSummaries('customer', [other], attempt, setNameFailed)
  const named =
    detail && (other === '' || other in customers)
      ? { ...detail, customerName: other === '' ? row.customerName : customers[other].name || intl.formatMessage({ id: 'sales.missing' }) }
      : null
  const lines: PostedLines | undefined = named
    ? {
        lines: named.lines.map((line) => ({
          key: line.id,
          name: line.productName ?? intl.formatMessage({ id: 'sales.missing' }),
          code: null,
          unit: line.unitCode,
          quantity: line.quantity,
          amount: line.gross,
        })),
        sale: { currency: named.currency, total: named.gross, vatFree: named.isVatPayer === false },
      }
    : undefined

  return (
    <PostConfirm
      details={details(named)}
      lines={lines}
      pending={
        lines
          ? undefined
          : {
              failed: answered !== null && (!detail || nameFailed === attempt),
              amount: <MoneyText amount={row.gross} currency={row.currency} />,
              onRetry: () => setAttempt((previous) => previous + 1),
            }
      }
      notice={
        <>
          <ClosedDateNotice date={named?.issueDate ?? row.issueDate} />
          {named?.isVatPayer === false && <p className="muted">{intl.formatMessage({ id: 'form.noVat.total' })}</p>}
        </>
      }
      consequence="journal.post.confirm"
      debt={named ? debtOf?.(named) : undefined}
      onConfirm={() => named && onConfirm(named)}
      onCancel={onCancel}
    />
  )
}
