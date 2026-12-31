import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { draftOf, inputOf } from '../documents/draft'
import { useTotalChanged, type Named } from '../documents/namedSale'
import { RetailPayDialog, type Change, type PayRefusal } from '../documents/RetailPayDialog'
import type { Pinned } from '../documents/ReferenceSelect'
import { payFigures, type PayFigures } from '../documents/retailPost'
import { useFailureText } from '../documents/useFailureText'
import type { EmployeeChoice } from '../employees/useEmployeeChoice'
import { inSentence } from '../i18n/useProblemTitle'
import { message } from '../i18n/locale'
import { draftShortage, getInvoice, updateInvoice, type InvoiceDetail, type InvoiceSummary } from '../sales/api'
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
  naming,
  onPost,
  onOrdinary,
  onShort,
  onClose,
}: {
  row: InvoiceSummary
  customer: string
  shop: string
  employee: EmployeeChoice
  /** The customer list without the shops' own buyers, for naming who pays a part (ERPCO-965). */
  naming?: Pinned
  /** `named` is a customer chosen in the window, already saved on the invoice that is handed on. */
  onPost: (read: InvoiceDetail, payment: PostPayment, change?: Change, named?: boolean) => Promise<PayRefusal | null>
  onOrdinary: () => void
  /** The goods of this draft are not all there: no money is asked for (ERPCO-801). */
  onShort: (read: InvoiceDetail, cause: unknown) => void
  /** `unsure` when a post was sent and refused here: the list may have something new to show. */
  onClose: (unsure: boolean) => void
}) {
  const [read, setRead] = useState<{ detail: InvoiceDetail; figures: PayFigures } | null>(null)
  const unsure = useRef(false)
  const intl = useIntl()
  const reason = useFailureText()
  const totalChanged = useTotalChanged()
  const { user } = useAuth()

  useEffect(() => {
    const abort = new AbortController()
    getInvoice(row.id, abort.signal).then(
      async (detail) => {
        if (abort.signal.aborted) return
        const figures = payFigures(detail)
        const same = detail.status === 'draft' && detail.customerId === row.customerId && detail.warehouseId === row.warehouseId
        if (!same || !figures) return onOrdinary()
        const short = await draftShortage(detail.id)
        if (abort.signal.aborted) return
        if (short) onShort(detail, short)
        else setRead({ detail, figures })
      },
      () => {
        if (!abort.signal.aborted) onOrdinary()
      },
    )
    return () => abort.abort()
    // The question is about this row as it was asked; the callbacks are rebuilt on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [row.id])

  if (!read) return null
  const { detail, figures } = read

  /** The chosen customer is saved on the invoice first: the server takes no money with a post of theirs. */
  async function postFor(named: Named, payment: PostPayment, change?: Change): Promise<PayRefusal | null> {
    let sale = detail
    if (sale.customerId !== named.id) {
      try {
        sale = await updateInvoice(sale.id, { ...inputOf(draftOf(sale), sale.version), customerId: named.id })
      } catch (cause) {
        return { said: inSentence(reason(cause), (text) => intl.formatMessage(message('form.postError'), { reason: text })) }
      }
      // The list's row is old now, whatever comes next.
      unsure.current = true
      setRead({ detail: sale, figures })
    }
    return totalChanged(sale.gross, named, sale.currency) ?? onPost(sale, payment, change, true)
  }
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
      // An invoice made from an order keeps the order's customer.
      naming={(detail.orderId ?? null) === null && can(user, 'sales.write') ? naming : undefined}
      onPost={async (payment, change, named) => {
        const refused = await (named ? postFor(named, payment, change) : onPost(detail, payment, change))
        if (refused) unsure.current = true
        return refused
      }}
      onClose={() => onClose(unsure.current)}
    />
  )
}
