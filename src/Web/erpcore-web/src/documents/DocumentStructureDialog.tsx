import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, withQuery, type Payment } from '../journal/api'
import { PaymentEntry } from '../journal/PaymentEntry'
import { PAYMENT_METHODS } from '../journal/paymentText'
import { useReason } from '../journal/useJournal'
import { getInvoice, INVOICE_PAGE_SIZE, listInvoices, type InvoiceDetail, type InvoiceSummary } from '../sales/api'
import { getOrder, type OrderDetail } from '../sales/orders'
import { getReceivable, type Receivable } from '../sales/payments'
import { DocumentDialog } from './DocumentDialog'

/** The document the structure was opened from; any member of the chain leads to the same tree. */
export type StructureStart = { kind: 'order' | 'invoice' | 'credit_note'; id: string }

type Chain = { order: OrderDetail | null; invoice: InvoiceDetail | null; notes: InvoiceSummary[] }

type Money = { payments: Payment[]; receivable: Receivable } | { forbidden: true } | { error: string } | null

/** Every credit note of one invoice, page by page, in the server's order (newest first). */
async function creditNotesOf(invoiceId: string, signal: AbortSignal): Promise<InvoiceSummary[]> {
  const notes: InvoiceSummary[] = []
  let cursor: string | null = null
  for (;;) {
    const page = await listInvoices(cursor, signal, { correctsInvoiceId: invoiceId })
    notes.push(...page)
    if (page.length < INVOICE_PAGE_SIZE) return notes
    cursor = page[page.length - 1].id
  }
}

/** Order → invoice → credit notes, read through the links the documents carry, whichever of them the user started from. */
async function loadChain(start: StructureStart, signal: AbortSignal): Promise<Chain> {
  let order: OrderDetail | null = null
  let invoice: InvoiceDetail | null = null
  if (start.kind === 'order') {
    order = await getOrder(start.id, signal)
    if (order.invoiceId) invoice = await getInvoice(order.invoiceId, signal)
  } else {
    const document = await getInvoice(start.id, signal)
    invoice =
      document.kind === 'credit_note' && document.correctsInvoiceId ? await getInvoice(document.correctsInvoiceId, signal) : document
    if (invoice.orderId) order = await getOrder(invoice.orderId, signal)
  }
  const notes = invoice && invoice.status === 'posted' ? await creditNotesOf(invoice.id, signal) : []
  return { order, invoice, notes }
}

/**
 * "Sənəd strukturu": the order, the invoice made from it, the invoice's credit notes, each with its own amount as
 * the server stored it, and under them the money taken and given back. Payments are a permission of their own, so without it the documents still show and a note says why
 * the payments do not.
 */
export function DocumentStructureDialog({ start, onClose }: { start: StructureStart; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [chain, setChain] = useState<Chain | { error: string } | null>(null)
  const [money, setMoney] = useState<Money>(null)

  useEffect(() => {
    const abort = new AbortController()
    loadChain(start, abort.signal).then(
      (loaded) => !abort.signal.aborted && setChain(loaded),
      (cause: unknown) => !abort.signal.aborted && setChain({ error: reason(cause) }),
    )
    return () => abort.abort()
    // Asked once per opening of the dialog.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const invoiceId = chain && 'invoice' in chain && chain.invoice?.status === 'posted' ? chain.invoice.id : null
  useEffect(() => {
    if (!invoiceId) return
    const abort = new AbortController()
    Promise.all([
      getJson<Payment[]>(withQuery('/api/payments/payments', { invoiceId }), abort.signal),
      getReceivable(invoiceId, abort.signal),
    ]).then(
      ([payments, receivable]) => !abort.signal.aborted && setMoney({ payments, receivable }),
      (cause: unknown) =>
        !abort.signal.aborted &&
        setMoney(cause instanceof ForbiddenError ? { forbidden: true } : { error: reason(cause) }),
    )
    return () => abort.abort()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [invoiceId])

  const current = (kind: StructureStart['kind'], id: string) => kind === start.kind && id === start.id
  const item = (key: string, isCurrent: boolean, text: ReactNode, amount: ReactNode, children?: ReactNode) => (
    <li key={key} aria-current={isCurrent ? 'true' : undefined} data-current={isCurrent || undefined}>
      <span className="structure-row">
        {isCurrent ? <strong>{text}</strong> : text}
        {isCurrent && <span className="muted">{label('structure.current')}</span>}
        {amount && <span className="amount">{amount}</span>}
      </span>
      {children}
    </li>
  )
  const documentName = (document: InvoiceSummary): ReactNode => (
    <>
      {`${label(document.kind === 'credit_note' ? 'sales.kind.creditNote' : 'sales.kind.invoice')} ${
        document.number ?? label('sales.status.draft')
      } · ${formatDate(document.issueDate, format)}`}
      {document.markedForDeletion && ' '}
      {document.markedForDeletion && <span className="muted structure-flag">{label('journal.marked')}</span>}
    </>
  )
  // Only a posted credit note lowers what is owed; a draft (marked or not) is shown at its own amount, muted, as not counted.
  const noteAmount = (note: InvoiceSummary): ReactNode =>
    note.status === 'posted' ? (
      <MoneyText amount={`-${note.gross}`} currency={note.currency} />
    ) : (
      <span className="muted" data-counted="false">
        <MoneyText amount={note.gross} currency={note.currency} /> ({label('structure.notCounted')})
      </span>
    )

  let body: ReactNode
  if (!chain) {
    body = (
      <p className="muted" role="status">
        {label('sales.list.loading')}
      </p>
    )
  } else if ('error' in chain) {
    body = (
      <p role="alert" className="error">
        {chain.error}
      </p>
    )
  } else {
    const { order, invoice, notes } = chain
    const invoiceNode =
      invoice &&
      item(
        invoice.id,
        current('invoice', invoice.id),
        documentName(invoice),
        <MoneyText amount={invoice.gross} currency={invoice.currency} />,
        notes.length > 0 ? (
          <ul>
            {notes.map((note) =>
              item(
                note.id,
                current('credit_note', note.id),
                documentName(note),
                noteAmount(note),
              ),
            )}
          </ul>
        ) : undefined,
      )
    body = (
      <>
        <ul className="document-structure" aria-label={label('structure.title')}>
          {order
            ? item(
                order.id,
                current('order', order.id),
                <>
                  {intl.formatMessage(message('order.title'), { date: formatDate(order.orderDate, format) })}
                  {order.markedForDeletion && ' '}
                  {order.markedForDeletion && <span className="muted structure-flag">{label('journal.marked')}</span>}
                </>,
                null,
                invoiceNode ? <ul>{invoiceNode}</ul> : undefined,
              )
            : invoiceNode}
        </ul>
        {money && 'forbidden' in money && <p className="muted">{label('structure.paymentsForbidden')}</p>}
        {money && 'error' in money && (
          <p role="alert" className="error">
            {money.error}
          </p>
        )}
        {money && 'payments' in money && money.payments.length > 0 && (
          <table className="movements structure-payments">
            <caption>{label('structure.payments')}</caption>
            <thead>
              <tr>
                <th scope="col">{label('journal.column.date')}</th>
                <th scope="col">{label('journal.column.entry')}</th>
                <th scope="col">{label('payment.method')}</th>
                <th scope="col" className="amount">
                  {label('journal.column.amount')}
                </th>
              </tr>
            </thead>
            <tbody>
              {/* The server answers the newest first; a history reads from the oldest. The sign is the server's. */}
              {[...money.payments].reverse().map((payment) => (
                <tr key={payment.id}>
                  <td>{formatDate(payment.paymentDate, format)}</td>
                  <td>
                    <PaymentEntry payment={payment} />
                  </td>
                  <td>{label(PAYMENT_METHODS[payment.method])}</td>
                  <td className="amount">
                    <MoneyText amount={payment.amount} currency={payment.currency} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {money && 'receivable' in money && (
          <dl className="structure-totals">
            {(
              [
                ['structure.gross', money.receivable.gross],
                ['structure.credited', money.receivable.credited],
                ['structure.paid', money.receivable.paid],
                ['structure.outstanding', money.receivable.outstanding],
              ] as const
            ).map(([key, amount]) =>
              amount === undefined ? null : (
                <div key={key}>
                  <dt>{label(key)}</dt>
                  <dd className="amount">
                    <MoneyText amount={amount} currency={money.receivable.currency} />
                  </dd>
                </div>
              ),
            )}
          </dl>
        )}
      </>
    )
  }

  return (
    <DocumentDialog title={label('structure.title')} onClose={onClose}>
      {body}
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {label('movements.close')}
          <kbd aria-hidden="true">Esc</kbd>
        </button>
      </div>
    </DocumentDialog>
  )
}
