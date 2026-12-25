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

type Chain = { order: OrderDetail | null; invoices: { invoice: InvoiceDetail; notes: InvoiceSummary[] }[]; focus: InvoiceDetail | null }

/** One posted invoice's money; `number` names it where several are shown. */
type InvoiceMoney = { id: string; number: string; payments: Payment[]; receivable: Receivable }

type Money = { invoices: InvoiceMoney[] } | { forbidden: true } | { error: string } | null

const TOTALS = ['structure.gross', 'structure.credited', 'structure.paid', 'structure.outstanding'] as const

const figureOf = (receivable: Receivable, key: (typeof TOTALS)[number]) =>
  receivable[key.slice('structure.'.length) as 'gross' | 'credited' | 'paid' | 'outstanding']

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

/**
 * Order → its invoices → each one's credit notes, read through the links the documents carry, whichever of them the user started
 * from. `focus` is the invoice the user came from, or the order's only one; without it the money of every posted invoice is shown.
 */
async function loadChain(start: StructureStart, signal: AbortSignal): Promise<Chain> {
  let order: OrderDetail | null = null
  let from: InvoiceDetail | null = null
  if (start.kind === 'order') {
    order = await getOrder(start.id, signal)
  } else {
    const document = await getInvoice(start.id, signal)
    from =
      document.kind === 'credit_note' && document.correctsInvoiceId ? await getInvoice(document.correctsInvoiceId, signal) : document
    if (from.orderId) order = await getOrder(from.orderId, signal)
  }
  const listed = order?.invoices?.map((invoice) => invoice.id) ?? (order?.invoiceId ? [order.invoiceId] : [])
  const ids = from && !listed.includes(from.id) ? [...listed, from.id] : listed
  const invoices = await Promise.all(
    ids.map(async (id) => {
      const invoice = from?.id === id ? from : await getInvoice(id, signal)
      return { invoice, notes: invoice.status === 'posted' ? await creditNotesOf(invoice.id, signal) : [] }
    }),
  )
  return { order, invoices, focus: from ?? (invoices.length === 1 ? invoices[0].invoice : null) }
}

/**
 * "Sənəd strukturu": the order, the invoices made from it, their credit notes, each with its own amount as
 * the server stored it, and under them the money taken and given back, invoice by invoice when more than one is posted.
 * Payments are a permission of their own, so without it the documents still show and a note says why the payments do not.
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

  // Whose money is asked for: the invoice in focus, else every posted one of the order. Only a posted invoice owes anything.
  const loaded = chain && 'invoices' in chain ? chain : null
  const owing = !loaded
    ? []
    : loaded.focus
      ? [loaded.focus].filter((invoice) => invoice.status === 'posted')
      : loaded.invoices.map(({ invoice }) => invoice).filter((invoice) => invoice.status === 'posted')
  const asked = owing.map((invoice) => invoice.id).join()
  // Only then does each figure need the name of its invoice.
  const several = owing.length > 1
  useEffect(() => {
    if (!asked) return
    const abort = new AbortController()
    Promise.all(
      owing.map(async (invoice) => {
        const [payments, receivable] = await Promise.all([
          getJson<Payment[]>(withQuery('/api/payments/payments', { invoiceId: invoice.id }), abort.signal),
          getReceivable(invoice.id, abort.signal),
        ])
        return { id: invoice.id, number: invoice.number ?? '', payments, receivable }
      }),
    ).then(
      (invoices) => !abort.signal.aborted && setMoney({ invoices }),
      (cause: unknown) =>
        !abort.signal.aborted &&
        setMoney(cause instanceof ForbiddenError ? { forbidden: true } : { error: reason(cause) }),
    )
    return () => abort.abort()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [asked])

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

  const shownMoney = money && 'invoices' in money ? money.invoices : []
  // The server answers the newest first; a history reads from the oldest, across the invoices too.
  const payments = shownMoney
    .flatMap(({ number, payments }) => [...payments].reverse().map((payment) => ({ payment, number })))
    .sort((a, b) => a.payment.paymentDate.localeCompare(b.payment.paymentDate))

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
    const { order, invoices } = chain
    const invoiceNodes = invoices.map(({ invoice, notes }) =>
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
      ),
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
                invoiceNodes.length > 0 ? <ul>{invoiceNodes}</ul> : undefined,
              )
            : invoiceNodes}
        </ul>
        {money && 'forbidden' in money && <p className="muted">{label('structure.paymentsForbidden')}</p>}
        {money && 'error' in money && (
          <p role="alert" className="error">
            {money.error}
          </p>
        )}
        {several && shownMoney.length > 0 && (
          <table className="movements structure-balances">
            <thead>
              <tr>
                <th scope="col">{label('order.invoices.document')}</th>
                {TOTALS.map((key) => (
                  <th key={key} scope="col" className="amount">
                    {label(key)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {shownMoney.map(({ id, number, receivable }) => (
                <tr key={id}>
                  <th scope="row">{number}</th>
                  {TOTALS.map((key) => {
                    const amount = figureOf(receivable, key)
                    return (
                      <td key={key} className="amount" data-label={label(key)}>
                        {amount === undefined ? label('sales.missing') : <MoneyText amount={amount} currency={receivable.currency} />}
                      </td>
                    )
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {payments.length > 0 && (
          <table className={`movements structure-payments${several ? ' several' : ''}`}>
            <caption>{label('structure.payments')}</caption>
            <thead>
              <tr>
                <th scope="col">{label('journal.column.date')}</th>
                {several && <th scope="col">{label('order.invoices.document')}</th>}
                <th scope="col" className="payment-entry">
                  {label('journal.column.entry')}
                </th>
                <th scope="col">{label('payment.method')}</th>
                <th scope="col" className="amount">
                  {label('journal.column.amount')}
                </th>
              </tr>
            </thead>
            <tbody>
              {/* The sign is the server's. */}
              {payments.map(({ payment, number }) => (
                <tr key={payment.id}>
                  <td>{formatDate(payment.paymentDate, format)}</td>
                  {several && <td>{number}</td>}
                  {/* A narrow screen leaves out the word of an ordinary payment, not of money given back or undone. */}
                  <td
                    className="payment-entry"
                    data-plain={(payment.kind !== 'refund' && !payment.reversesId && !payment.reversedById) || undefined}
                  >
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
        {!several &&
          shownMoney.map(({ id, receivable }) => (
            <dl key={id} className="structure-totals">
              {TOTALS.map((key) => {
                const amount = figureOf(receivable, key)
                return amount === undefined ? null : (
                  <div key={key}>
                    <dt>{label(key)}</dt>
                    <dd className="amount">
                      <MoneyText amount={amount} currency={receivable.currency} />
                    </dd>
                  </div>
                )
              })}
            </dl>
          ))}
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
