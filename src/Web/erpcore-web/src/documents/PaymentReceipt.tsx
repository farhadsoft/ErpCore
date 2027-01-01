import { useEffect, useEffectEvent, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatMoney, formatTrimmedQuantity } from '../i18n/format'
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

const FOR: Record<NonNullable<Receipt['target']>['kind'], MessageKey> = {
  invoice: 'print.receipt.forInvoice',
  debt: 'opening.debt.oldDocument',
  order: 'journal.column.order',
}

/** Two copies on one sheet, cut in half: no page number, unlike the other papers. */
const PAGE = '@page { size: A4; margin: 15mm 15mm 18mm; background: white; }'

type Fact = [MessageKey, ReactNode, string?]

type Props = {
  of: ReceiptOf
  /** Printed, or given up. */
  onDone: () => void
}

/** The receipt of the money taken at once (ERPCO-772, drawn in ERPCO-773; one take on one paper, ERPCO-843). It prints as soon as it is read; if it cannot be, it says so. */
export function PaymentReceipt({ of, onDone }: Props) {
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
        <ReceiptSheet receipt={receipt} company={company} readAt={job.printedAt} />
      )}
    </>
  )
}

function ReceiptSheet({ receipt, company, readAt }: { receipt: Receipt; company: CompanyHead; readAt: Date }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const { payment, customer, target, left, lines, documents, amount, owedInAll } = receipt
  const money = (amount: string) => formatMoney(amount, payment.currency, format)

  // A payment may be entered for an earlier day: then the hour it was typed at is not the hour it was paid.
  const day = formatDate(payment.paymentDate, format)
  const recorded = payment.createdAt ? formatDateTime(payment.createdAt, format) : day
  const date = recorded.startsWith(day) ? recorded : day

  // A debt changes: each one on the paper says as of when, so that a later print is not read as the debt of the payment's day.
  const asOf = intl.formatMessage(message('print.receipt.asOf'), { date: formatDateTime(readAt.toISOString(), format) })
  const owed = (sum: string | null) =>
    sum !== null && (
      <>
        <strong>{money(isNotPositive(sum) ? '0.00' : sum)}</strong>
        {` (${asOf})`}
      </>
    )
  const facts: Fact[] = [
    ['sales.column.buyer', customer],
    ['print.receipt.amount', money(amount), 'print-receipt-amount'],
    ['payment.method', text(PAYMENT_METHODS[payment.method])],
  ]
  if (target) {
    facts.push([
      FOR[target.kind],
      [target.number, target.date && formatDate(target.date, format), target.amount && money(target.amount)].filter(Boolean).join(' · '),
    ])
  }
  const after: Fact[] = [
    ['print.receipt.left', owed(left)],
    ['print.receipt.owedInAll', owed(owedInAll)],
    ['print.receipt.takenBy', payment.employeeName],
  ]
  const rows = (list: Fact[]) =>
    list.map(
      ([label, value, className]) =>
        value && (
          <tr key={label} className={className}>
            <th scope="row">{text(label)}</th>
            <td>{value}</td>
          </tr>
        ),
    )

  const goods = lines && lines.length > 0
  const copy = (whose: MessageKey) => (
    <section className={goods ? 'print-copy print-goods' : 'print-copy'}>
      <PrintHead title={text('payment.title')} number={target?.number ?? null} date={date} company={company} />
      <table className="print-facts">
        <tbody>{rows(facts)}</tbody>
        {documents && (
          <tbody>
            <tr className="print-facts-head">
              <th colSpan={2} scope="rowgroup">
                {text('print.receipt.paidDocuments')}
              </th>
            </tr>
            {documents.map((document) => (
              <tr key={document.documentId}>
                <th scope="row">
                  {document.kind === 'invoice' ? document.number : intl.formatMessage(message('journal.oldDebt'), { number: document.number })}
                </th>
                <td>{money(document.amount)}</td>
              </tr>
            ))}
          </tbody>
        )}
        <tbody>{rows(after)}</tbody>
      </table>
      {goods && (
        <table className="print-lines">
          <colgroup>
            <col />
            <col style={{ width: '30mm' }} />
            <col style={{ width: '30mm' }} />
          </colgroup>
          <thead>
            <tr>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('posting.quantity')}</th>
              <th className="amount">{text('journal.column.amount')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((line) => (
              <tr key={line.id}>
                <td>{[line.productName, line.characteristic].filter(Boolean).join(' · ')}</td>
                <td className="amount">
                  {formatTrimmedQuantity(line.quantity, format)} {line.unitCode ? unitName(intl, line.unitCode) : ''}
                </td>
                <td className="amount">{money(line.gross)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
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
