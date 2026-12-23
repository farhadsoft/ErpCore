import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { MoneyText } from '../i18n/displayFormat'
import { getInvoice, type InvoiceDetail, type InvoiceSummary } from '../sales/api'
import { PostConfirm } from './PostConfirm'
import type { PostedLines } from './PostLines'

/**
 * The question before an invoice is posted from its list: the row has no lines, so the invoice is read when the question
 * opens, and Yes waits for it (GH #968). The list posts invoices only; a credit note is posted from its form.
 */
export function InvoicePostConfirm({
  row,
  details,
  onConfirm,
  onCancel,
}: {
  row: InvoiceSummary
  details: ConfirmDetail[]
  /** Yes, with the document as it was read for the question: a refusal is worded from its lines. */
  onConfirm: (detail: InvoiceDetail) => void
  onCancel: () => void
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
  const lines: PostedLines | undefined = detail
    ? {
        lines: detail.lines.map((line) => ({
          key: line.id,
          name: line.productName ?? intl.formatMessage({ id: 'sales.missing' }),
          code: null,
          unit: line.unitCode,
          quantity: line.quantity,
          amount: line.gross,
        })),
        sale: { currency: detail.currency, total: detail.gross },
      }
    : undefined

  return (
    <PostConfirm
      details={details}
      lines={lines}
      pending={
        lines
          ? undefined
          : {
              failed: answered !== null,
              amount: <MoneyText amount={row.gross} currency={row.currency} />,
              onRetry: () => setAttempt((previous) => previous + 1),
            }
      }
      consequence="journal.post.confirm"
      onConfirm={() => detail && onConfirm(detail)}
      onCancel={onCancel}
    />
  )
}
