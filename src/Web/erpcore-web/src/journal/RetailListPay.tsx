import { useEffect, useRef, useState } from 'react'
import { RetailPayDialog, type PayRefusal } from '../documents/RetailPayDialog'
import { payFigures, type PayFigures } from '../documents/retailPost'
import type { EmployeeChoice } from '../employees/useEmployeeChoice'
import { getInvoice, type InvoiceDetail, type InvoiceSummary } from '../sales/api'
import type { PostPayment } from '../sales/retail'

/**
 * The post of a retail buyer's invoice from its list (ERPCO-512): the money is taken in the question, so the invoice is read
 * first. Where there is nothing to take, the invoice is not the row any more, or it cannot be read, the ordinary question
 * takes over.
 */
export function RetailListPay({
  row,
  customer,
  shop,
  employee,
  onPost,
  onOrdinary,
  onClose,
}: {
  row: InvoiceSummary
  customer: string
  shop: string
  employee: EmployeeChoice
  onPost: (read: InvoiceDetail, payment: PostPayment) => Promise<PayRefusal | null>
  onOrdinary: () => void
  /** `unsure` when a post was sent and refused here: the list may have something new to show. */
  onClose: (unsure: boolean) => void
}) {
  const [read, setRead] = useState<{ detail: InvoiceDetail; figures: PayFigures } | null>(null)
  const unsure = useRef(false)

  useEffect(() => {
    const abort = new AbortController()
    getInvoice(row.id, abort.signal).then(
      (detail) => {
        if (abort.signal.aborted) return
        const figures = payFigures(detail)
        const same = detail.status === 'draft' && detail.customerId === row.customerId && detail.warehouseId === row.warehouseId
        if (same && figures) setRead({ detail, figures })
        else onOrdinary()
      },
      () => {
        if (!abort.signal.aborted) onOrdinary()
      },
    )
    return () => abort.abort()
    // The question is about this row as it was asked; the callback is rebuilt on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [row.id])

  if (!read) return null
  const { detail, figures } = read
  return (
    <RetailPayDialog
      customer={customer}
      shop={shop}
      issueDate={detail.issueDate}
      currency={figures.currency}
      total={figures.total}
      advance={figures.advance}
      toPay={figures.toPay}
      note="journal.post.confirm"
      employee={employee}
      warehouseId={detail.warehouseId ?? ''}
      onPost={async (payment) => {
        const refused = await onPost(detail, payment)
        if (refused) unsure.current = true
        return refused
      }}
      onClose={() => onClose(unsure.current)}
    />
  )
}
