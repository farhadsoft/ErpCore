import { useEffect, useEffectEvent, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PAYMENT_METHODS } from '../journal/paymentText'
import { useCompanyHead, type CompanyHead } from '../settings/useCompanyHead'
import { isNotPositive } from './money'
import { PrintHead, PrintSignatures } from './PrintSheet'
import { PrintNotices, type PrintTexts } from './PrintNotices'
import { PaymentReversedError, readReceipt, type Receipt, type ReceiptOf } from './readReceipt'
import { usePrintSheet } from './usePrintSheet'

const TEXTS: PrintTexts = { waiting: 'print.receipt.waiting', notReady: 'print.receipt.notReady', failed: 'print.receipt.failed' }
const REVERSED: PrintTexts = { ...TEXTS, failed: 'print.receipt.reversed' }

const FOR: Record<Receipt['target']['kind'], MessageKey> = {
  invoice: 'print.receipt.forInvoice',
  debt: 'opening.debt.oldDocument',
  order: 'journal.column.order',
}

/** Two copies on one sheet, cut in half: no page number, unlike the other papers. */
const PAGE = '@page { size: A4; margin: 15mm 15mm 18mm; background: white; }'

type Props = {
  of: ReceiptOf
  /** Printed some time after the payment: what is left to pay may have changed since, so it says when it was read. */
  later?: boolean
  /** Printed, or given up. */
  onDone: () => void
}

/** The receipt of one payment (ERPCO-772, drawn in ERPCO-773). It prints as soon as it is read; if it cannot be, it says so. */
export function PaymentReceipt({ of, later = false, onDone }: Props) {
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [failed, setFailed] = useState<PrintTexts | null>(null)
  const company = useCompanyHead()
  const job = usePrintSheet({ state: failed ? 'failed' : receipt && company ? 'ready' : 'loading', atOnce: true })

  useEffect(() => {
    const abort = new AbortController()
    readReceipt(of, abort.signal).then(
      (read) => !abort.signal.aborted && setReceipt(read),
      (cause: unknown) => !abort.signal.aborted && setFailed(cause instanceof PaymentReversedError ? REVERSED : TEXTS),
    )
    return () => abort.abort()
    // One receipt is of one payment, however often its screen is drawn.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Left in the page, it would take the place of whatever is printed next.
  const over = !job.waiting && !job.refused && !job.printedAt
  const done = useEffectEvent(onDone)
  useEffect(() => {
    if (over) done()
  }, [over])

  return (
    <>
      <PrintNotices job={job} texts={failed ?? TEXTS} />
      {job.printedAt && receipt && company && (
        <ReceiptSheet receipt={receipt} company={company} readAt={later ? job.printedAt : null} />
      )}
    </>
  )
}

function ReceiptSheet({ receipt, company, readAt }: { receipt: Receipt; company: CompanyHead; readAt: Date | null }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const { payment, customer, target, left } = receipt
  const money = (amount: string) => formatMoney(amount, payment.currency, format)

  // A payment may be entered for an earlier day: then the hour it was typed at is not the hour it was paid.
  const day = formatDate(payment.paymentDate, format)
  const recorded = payment.createdAt ? formatDateTime(payment.createdAt, format) : day
  const date = recorded.startsWith(day) ? recorded : day

  const owed = left === null ? null : money(isNotPositive(left) ? '0.00' : left)
  const facts: [MessageKey, ReactNode, string?][] = [
    ['sales.column.buyer', customer],
    ['print.receipt.amount', money(payment.amount), 'print-receipt-amount'],
    ['payment.method', text(PAYMENT_METHODS[payment.method])],
    [
      FOR[target.kind],
      [target.number, target.date && formatDate(target.date, format), target.amount && money(target.amount)].filter(Boolean).join(' · '),
    ],
    [
      'print.receipt.left',
      owed !== null && (
        <>
          <strong>{owed}</strong>
          {readAt && ` (${formatDateTime(readAt.toISOString(), format)})`}
        </>
      ),
    ],
    ['print.receipt.takenBy', payment.employeeName],
  ]

  const copy = (whose: MessageKey) => (
    <section className="print-copy">
      <PrintHead title={text('payment.title')} number={target.number} date={date} company={company} />
      <table className="print-facts">
        <tbody>
          {facts.map(
            ([label, value, className]) =>
              value && (
                <tr key={label} className={className}>
                  <th scope="row">{text(label)}</th>
                  <td>{value}</td>
                </tr>
              ),
          )}
        </tbody>
      </table>
      <PrintSignatures labels={['print.receipt.paidBy', 'print.receipt.receivedBy']} />
      <footer>
        <span>{text('print.receipt.notFiscal')}</span>
        <span>{text(whose)}</span>
      </footer>
    </section>
  )

  return createPortal(
    <div className="print-sheet print-receipt">
      <style>{PAGE}</style>
      {copy('print.receipt.buyerCopy')}
      {copy('print.receipt.shopCopy')}
    </div>,
    window.document.body,
  )
}
