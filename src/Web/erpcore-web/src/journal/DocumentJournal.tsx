import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { ProblemText } from '../components/ProblemText'
import { documentName } from '../documents/documentName'
import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ListExportLinks } from '../components/ListExportLinks'
import { usePhone } from '../components/usePhone'
import { draftOf } from '../documents/draft'
import { PdfScreen } from '../documents/PdfScreen'
import { closedNamed, keptAsDraft, postRefusal } from '../documents/postRefusal'
import type { Change, PayRefusal } from '../documents/RetailPayDialog'
import { useRecordNamed, type Unrecorded } from '../documents/namedSale'
import { leftOwed, payFigures, paymentKey, usePayRefusal } from '../documents/retailPost'
import { PaidNotice } from '../documents/PaidNotice'
import type { ReceiptOf } from '../documents/readReceipt'
import { PaymentDialog } from '../documents/PaymentDialog'
import { useFailureText } from '../documents/useFailureText'
import { useRetailBuyers, useShopChoice } from '../documents/useRetailBuyers'
import { useUnmarkRefusal } from '../documents/useUnmarkRefusal'
import { saveBlob } from '../download'
import { LoadError } from '../components/states'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { referenceOf, type Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { LIST_EXPORTS } from '../reporting/api'
import {
  INVOICE_PAGE_SIZE,
  downloadInvoicePdf,
  getInvoice,
  listInvoices,
  listWarehouses,
  markInvoice,
  onSalePosted,
  postInvoice,
  type InvoiceDetail,
  type InvoiceSummary,
} from '../sales/api'
import { ActionKeys, answerLost } from '../sales/actionKeys'
import { retailBuyer, sellsOnCredit, type PostPayment } from '../sales/retail'
import { ColumnChooser } from './ColumnChooser'
import { CommentText } from './CommentText'
import { COLUMNS, useHiddenColumns, type ColumnId } from './columns'
import {
  CustomerFilter,
  PeriodPopover,
  STATUS_OPTIONS,
  SearchField,
  StatusSelect,
  WarehouseSelect,
} from './JournalFilters'
import type { JournalActions } from './JournalToolbar'
import { JournalView, type JournalColumn } from './JournalView'
import { PaymentCell, useBalances } from './PaymentCell'
import { MarkConfirm } from './MarkConfirm'
import { InvoicePostConfirm } from './InvoicePostConfirm'
import type { ShopDebt } from './PostConfirm'
import { PageTotals } from './PageTotals'
import { RetailListPay } from './RetailListPay'
import { ALL_TIME, type PeriodChoice } from './period'
import { pagerOf, seenCount, useDebounced, useJournal } from './useJournal'
import { useReason } from '../i18n/useProblemTitle'
import { useMemberNames } from './useMemberNames'
import { useWindowState } from '../components/windowContext'
import { EmployeeDialogs } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { usePeriodRange } from '../today'
import { usePrintForm, type Paper } from '../documents/usePrintForm'

type Props = {
  /** `invoice` is Satış sənədləri; `credit_note` is Qaytarmalar (a credit note is made from a posted invoice). */
  kind: InvoiceSummary['kind']
  /** Opens a document; without it the number is shown but cannot open anything yet. */
  onOpen?: (row: InvoiceSummary) => void
  /** + Yarat; without it there is no such button. In Qaytarmalar it asks which invoice the return is for. */
  onCreate?: () => void
  /** Kopyala of the selected row; without it there is no such button. */
  onCopy?: (row: InvoiceSummary) => void
  /** Opens the order an invoice was made from. */
  onOpenOrder?: (orderId: string) => void
  /** Asked before a post or a mark: true leaves the row alone, because its own window holds unsaved work. */
  holdsBack?: (row: InvoiceSummary) => boolean
  /** Whose column choice to remember in this browser. */
  userId?: string
  /** The filters the list opens with, when a link asked for them. */
  initialPeriod?: PeriodChoice
  initialStatus?: 'draft' | ''
}

/**
 * The journal over sales documents. The server filters and pages (50 rows at a time). Amounts are shown as
 * the server sent them; the only sum is the page total, added digit by digit.
 */
export function DocumentJournal({
  kind,
  onOpen,
  onCreate,
  onCopy,
  onOpenOrder,
  holdsBack,
  userId,
  initialPeriod = ALL_TIME,
  initialStatus = '',
}: Props) {
  const { visit } = useWindowState()
  const intl = useIntl()
  const { user } = useAuth()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))

  const [actionError, setActionError] = useState<string | null>(null)
  /** Why the last post was refused: its dialog says it as the document's own does (GH #814). */
  const [refusal, setRefusal] = useState<Said | null>(null)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [period, setPeriod] = useState<PeriodChoice>(initialPeriod)
  const [text, setText] = useState('')
  const [status, setStatus] = useState<'draft' | 'posted' | 'marked' | ''>(initialStatus)
  const [warehouseId, setWarehouseId] = useState('')
  const [customer, setCustomer] = useState({ id: '', label: '' })
  // The row the deletion question is about.
  const [asking, setAsking] = useState<InvoiceSummary | null>(null)
  const [warehouses, setWarehouses] = useState<ReadonlyMap<string, string>>(() => new Map())
  // The row the post confirmation asks about; the confirmation shows only while that row is still the selected, visible one.
  const [confirmId, setConfirmId] = useState<string | null>(null)
  // A retail buyer's row whose invoice turned out to have nothing to take: it gets the ordinary question.
  const [plainId, setPlainId] = useState<string | null>(null)
  // A sale on credit just posted from the list, whose money is being taken.
  const [taking, setTaking] = useState<InvoiceDetail | null>(null)
  // The sale just paid in cash from the list: its change and receipt (GH #1590).
  const [sold, setSold] = useState<{ invoiceId: string; of: ReceiptOf; change?: Change } | null>(null)
  // What a customer named in the payment window paid, and did not get recorded after the post.
  const [unrecorded, setUnrecorded] = useState<Unrecorded | null>(null)
  const recordNamed = useRecordNamed()
  // A sale posted from its own window too: that buyer's notice is not the next one's (GH #1636).
  useEffect(() => onSalePosted(() => setSold(null)), [])
  const retail = useRetailBuyers()
  const namedChoice = useShopChoice(retail.buyers, undefined)
  const payRefusal = usePayRefusal()
  /** The document whose PDF a phone has open over the list (GH #895). */
  const [showing, setShowing] = useState<{ row: InvoiceSummary; paper: Paper } | null>(null)
  const printForm = usePrintForm()
  const phone = usePhone()
  const [postKeys] = useState(() => new ActionKeys())
  const [busy, setBusy] = useState<ReadonlySet<string>>(() => new Set())
  const readOnly = kind === 'credit_note'
  // The server refuses a mark without sales.write (GH #1178) and a post without sales.post (GH #1182): neither carries the other.
  const mayWrite = can(user, 'sales.write')
  const mayPost = can(user, 'sales.post')
  // A credit note never carries an order or a comment, so Qaytarmalar has no such columns.
  // Nor money still to take: a credit note is never paid, and the column needs the right to read money (decision 183).
  const mayReadMoney = can(user, 'payments.read')
  const columns = COLUMNS.filter(([id]) =>
    id === 'payment' ? !readOnly && mayReadMoney : !readOnly || (id !== 'order' && id !== 'comment'),
  )
  const [hidden, toggleColumn] = useHiddenColumns(kind, userId)
  const reason = useReason('sales.forbidden')
  const unmarkRefusal = useUnmarkRefusal()
  const failure = useFailureText()
  const range = usePeriodRange(period)
  const needle = useDebounced(text).trim()
  const filter = {
    kind,
    status: status || undefined,
    from: range.from ?? undefined,
    to: range.to ?? undefined,
    q: needle || undefined,
    warehouseId: warehouseId || undefined,
    customerId: customer.id || undefined,
  }
  const journal = useJournal<InvoiceSummary>(
    JSON.stringify(filter),
    async (cursor, signal) => {
      const page = await listInvoices(cursor, signal, filter)
      return { rows: page, next: page.length === INVOICE_PAGE_SIZE ? page[page.length - 1].id : null }
    },
    'sales.forbidden',
  )
  const { rows, reload } = journal

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(new Map(list.map((warehouse) => [warehouse.id, warehouse.name]))),
      () => undefined, // an unknown or unreadable warehouse shows "—"
    )
    return () => abort.abort()
  }, [visit])

  const members = useMemberNames(!hidden.has('responsible'))

  const customerOf = (row: InvoiceSummary) => row.buyerName ?? (row.customerName || null)
  /** What a question about this row says it is about. */
  const factsOf = (row: InvoiceSummary): ConfirmDetail[] => [
    [intl.formatMessage(message('confirm.detail.document')), documentName(intl, row.kind, row.number)],
    [intl.formatMessage(message('confirm.detail.date')), formatDate(row.issueDate, format)],
    [intl.formatMessage(message('form.field.customer')), customerOf(row)],
    [intl.formatMessage(message('confirm.detail.amount')), <MoneyText amount={row.gross} currency={row.currency} />],
  ]
  const shows = (id: ColumnId) => !hidden.has(id) && columns.some(([column]) => column === id)
  const balances = useBalances(
    shows('payment') ? rows.filter((row) => row.status === 'posted' && row.kind === 'invoice').map((row) => row.id) : [],
  )

  // Only a row on screen can be acted on: a filtered-out one is not selected.
  const selected = rows.find((row) => row.id === selectedId) ?? null
  const confirmRow = selected && selected.id === confirmId ? selected : null
  // A post from the list names the employee a new document would: the question says who (ERPCO-548).
  const employee = useEmployeeChoice(confirmRow !== null)
  // Its own shop's retail buyer owes nothing, so the question before the post takes the money (ERPCO-512).
  const buyer = confirmRow ? retailBuyer(retail.buyers, confirmRow.customerId) : undefined
  const takingFrom =
    buyer && confirmRow && confirmRow.id !== plainId && buyer.warehouseId === confirmRow.warehouseId && can(user, 'payments.write')
      ? buyer
      : null
  const filtered = range.from !== null || range.to !== null || needle !== '' || status !== '' || warehouseId !== '' || customer.id !== ''

  /** Selecting another row drops a pending post confirmation. */
  function choose(id: string) {
    setSelectedId(id)
    if (id !== confirmId) setConfirmId(null)
  }

  function clearFilters() {
    setPeriod(ALL_TIME)
    setText('')
    setStatus('')
    setWarehouseId('')
    setCustomer({ id: '', label: '' })
  }

  function markBusy(id: string, on: boolean) {
    setBusy((current) => {
      const next = new Set(current)
      if (on) next.add(id)
      else next.delete(id)
      return next
    })
  }

  async function print(row: InvoiceSummary) {
    setActionError(null)
    const paper = await printForm.choose(row)
    if (!paper) return
    if (phone) {
      setShowing({ row, paper })
      return
    }
    markBusy(row.id, true)
    try {
      const pdf = await downloadInvoicePdf(row, undefined, paper.form)
      saveBlob(pdf.blob, pdf.fileName)
    } catch (cause) {
      setActionError(
        intl.formatMessage(message('sales.pdf.failed'), { number: row.number ?? missing, reason: reason(cause) }),
      )
    } finally {
      markBusy(row.id, false)
    }
  }

  async function mark(row: InvoiceSummary) {
    setConfirmId(null)
    setActionError(null)
    markBusy(row.id, true)
    try {
      await markInvoice(row.id, !row.markedForDeletion)
      reload()
    } catch (cause) {
      const price = row.markedForDeletion ? unmarkRefusal(cause) : null
      setActionError(
        intl.formatMessage(message('journal.mark.failed'), { reason: price ? [price, ...(failure(cause).items ?? [])].join(' ') + referenceOf(cause) : reason(cause) }),
      )
    } finally {
      markBusy(row.id, false)
    }
  }

  /** A shop's sale on credit is asked as one (decision 182). */
  function debtOf(row: InvoiceSummary, read: InvoiceDetail): ShopDebt | undefined {
    if (read.status !== 'draft' || !read.warehouseId || !sellsOnCredit(retail.buyers, read.warehouseId, read.customerId)) return
    const figures = payFigures(read)
    const left = figures && leftOwed(figures, can(user, 'payments.read'))
    if (!left) return
    return {
      customer: read.customerName || missing,
      left,
      currency: read.currency,
      customerId: can(user, 'payments.read') ? read.customerId : undefined,
      onTake: can(user, 'payments.write') ? () => void post(row, read, undefined, true) : undefined,
    }
  }

  /**
   * Posts the row as it was read for the question; with money, a refusal about it goes back to the payment window.
   * `take` opens the ordinary payment window once a sale on credit is posted. With `named` the money is a customer's who was
   * chosen in the payment window, and is recorded after the post.
   */
  async function post(
    row: InvoiceSummary,
    read: InvoiceDetail,
    payment?: PostPayment,
    take = false,
    change?: Change,
    named = false,
  ): Promise<PayRefusal | null> {
    // The payment window stays until the answer.
    if (!payment) setConfirmId(null)
    setActionError(null)
    setRefusal(null)
    // The last buyer's change and receipt are not the next one's.
    setSold(null)
    // Posted already, by an attempt whose answer was lost or from another window: the list shows it.
    if (read.status !== 'draft') {
      setConfirmId(null)
      reload()
      return null
    }
    markBusy(row.id, true)
    const { employeeId } = employee
    // Only the shop's own buyer's money goes with the post.
    const sent = named ? undefined : payment
    try {
      await postKeys.run(`${row.id}:${read.version}:${employeeId ?? ''}${paymentKey(sent)}`, (key) =>
        postInvoice(row.id, read.version, key, employeeId, sent),
      )
      const later = named && payment ? await recordNamed(postKeys, row.id, payment, employeeId, read.currency) : undefined
      setConfirmId(null)
      reload()
      if (payment?.method === 'cash' && !later?.unrecorded) {
        setSold({ invoiceId: row.id, of: later?.payment ? { payment: later.payment } : { invoiceId: row.id }, change })
      }
      if (later?.unrecorded) setUnrecorded(later.unrecorded)
      // Read again for the number the post gave it; without one the window still takes the money.
      if (take || later?.unrecorded) setTaking(await getInvoice(row.id).catch(() => read))
    } catch (cause) {
      // A named customer's money does not go with the post, yet a lost answer keeps their window: the next press asks the same
      // post again and then records it, instead of dropping what was typed.
      const kept = sent || (named && answerLost(cause)) ? payRefusal(cause, read.currency) : null
      if (kept) return { ...kept, said: keptAsDraft(intl, closedSale(kept.said, cause, read, row.customerName), cause, read.kind) }
      setConfirmId(null)
      // The chosen customer is saved on the draft although it was not posted: the row shows them.
      if (named) reload()
      await postRefused(row, read, cause)
    } finally {
      markBusy(row.id, false)
    }
    return null
  }

  /** Why a draft read for its question was not posted, in the words its form would use. */
  const refusalOf = (read: InvoiceDetail, cause: unknown) =>
    postRefusal(intl, failure, cause, draftOf(read), can(user, 'inventory.write')).said

  /** A refused sale dated in the closed period is named by its date and buyer; a return has its own words from the server. */
  const closedSale = (said: Said, cause: unknown, read: InvoiceDetail, party: string | null | undefined) =>
    read.kind === 'invoice' ? closedNamed(intl, format, said, cause, { date: read.issueDate, party }) : said

  /** Says why the post was refused; the retail refusals also do what answers them. */
  async function postRefused(row: InvoiceSummary, read: InvoiceDetail, cause: unknown) {
    const code = cause instanceof ProblemError ? cause.code : undefined
    // Changed elsewhere after the question was read, or posted by an answer that was lost: the list shows it as it is now.
    if (code === 'sales.stale_version' || code === 'sales.payment_not_allowed_on_posted') reload()
    if (code === 'sales.retail_nothing_to_pay') {
      setPlainId(row.id)
      setConfirmId(row.id)
      return
    }
    if (code === 'sales.retail_buyer_full_payment_required') {
      if (!can(user, 'payments.write')) {
        const why = intl.formatMessage(message('retail.noPaymentRight'))
        const words = { text: intl.formatMessage(message('form.postError'), { reason: why }) }
        setRefusal(keptAsDraft(intl, words, cause, read.kind))
        return
      }
      // The list did not know the buyer for a retail one: read them again, and take the money.
      const buyers = await retail.reload().catch(() => [])
      if (retailBuyer(buyers, row.customerId)?.warehouseId === row.warehouseId) {
        setPlainId(null)
        setConfirmId(row.id)
        return
      }
    }
    // Refused for the name: the list asks for another one, and the post is then asked again (ERPCO-548).
    if (employee.refused(cause)) return
    const said = closedSale(refusalOf(read, cause), cause, read, row.customerName)
    setRefusal(code === 'sales.payment_not_allowed_on_posted' ? failure(cause) : keptAsDraft(intl, said, cause, read.kind))
  }

  const select = intl.formatMessage(message('journal.reason.select'))
  // A credit note is made from its invoice: Qaytarmalar's Yarat chooses the invoice, and it has no copy or post of its own.
  const actions: JournalActions = {
    create: onCreate ? { kind: 'live', onClick: onCreate } : undefined,
    copy:
      readOnly || !onCopy
        ? undefined
        : selected
          ? { kind: 'live', onClick: () => onCopy(selected) }
          : { kind: 'off', reason: select },
    post: readOnly || !mayPost
      ? undefined
      : !selected
        ? { kind: 'off', reason: select }
        : selected.status !== 'draft'
          ? { kind: 'off', reason: intl.formatMessage(message('journal.reason.onlyDraft')) }
          : selected.markedForDeletion
            ? { kind: 'off', reason: intl.formatMessage(message('journal.reason.markedNoPost')) }
            : {
                kind: 'live',
                onClick: () => {
                  if (holdsBack?.(selected)) return
                  setPlainId(null)
                  setConfirmId(selected.id)
                },
                busy: busy.has(selected.id),
              },
    // A credit note's draft can be marked too.
    markDeleted: !mayWrite
      ? undefined
      : !selected
        ? { kind: 'off', reason: select }
        : selected.status !== 'draft'
          ? { kind: 'off', reason: intl.formatMessage(message('journal.reason.onlyDraft')) }
          : {
              kind: 'live',
              label: selected.markedForDeletion ? 'journal.action.unmark' : undefined,
              onClick: () => {
                if (holdsBack?.(selected)) return
                if (selected.markedForDeletion) void mark(selected)
                else setAsking(selected)
              },
              busy: busy.has(selected.id),
            },
    print: !selected
      ? { kind: 'off', reason: select }
      : selected.status !== 'posted'
        ? { kind: 'off', reason: intl.formatMessage(message('journal.reason.postFirst')) }
        : { kind: 'live', onClick: () => void print(selected), busy: busy.has(selected.id) },
  }

  function cell(id: ColumnId, row: InvoiceSummary) {
    switch (id) {
      case 'customer':
        return customerOf(row) ?? missing
      case 'warehouse':
        return (row.warehouseId && warehouses.get(row.warehouseId)) || missing
      case 'amount':
        return <MoneyText amount={row.gross} currency={row.currency} />
      case 'currency':
        return row.currency
      case 'payment': {
        const balance = balances.of.get(row.id)
        return balance ? <PaymentCell balance={balance} phone={phone} /> : missing
      }
      case 'order':
        return row.orderId ? (
          <button
            type="button"
            className="journal-number"
            onClick={(event) => {
              event.stopPropagation()
              onOpenOrder?.(row.orderId!)
            }}
          >
            {row.orderNumber ?? intl.formatMessage(message('journal.column.order'))}
          </button>
        ) : (
          missing
        )
      case 'comment':
        return row.comment ? <CommentText text={row.comment} /> : missing
      case 'employee':
        return row.employeeName || missing
      case 'responsible':
        return (row.createdBy && members.get(row.createdBy)) || missing
      default:
        return null
    }
  }

  const table: JournalColumn<InvoiceSummary>[] = [
    { label: 'journal.column.date', className: 'date', own: true, card: 'aside', cell: (row) => formatDate(row.issueDate, format) },
    {
      label: 'journal.column.number',
      card: 'title',
      cell: (row) => (
        <>
          <button
            type="button"
            className="journal-number plain"
            onClick={(event) => {
              event.stopPropagation()
              choose(row.id)
              onOpen?.(row)
            }}
          >
            {row.number ?? missing}
          </button>
          {row.kind === 'credit_note' && <span className="tag">{intl.formatMessage(message('sales.kind.creditNote'))}</span>}
        </>
      ),
    },
    // The state has its own first column.
    ...columns
      .filter(([id]) => id !== 'status' && shows(id))
      .map(([id, label]) => ({
        label,
        numeric: id === 'amount',
        // The amount on the card is written with its currency.
        card: id === 'currency' && shows('amount') ? ('skip' as const) : undefined,
        cell: (row: InvoiceSummary) => cell(id, row),
        total:
          id === 'amount'
            ? (shown: ReadonlyArray<InvoiceSummary>) => (
                // Posted documents only (ERPCO-801): a draft is not a sale yet.
                <PageTotals
                  items={shown.filter((row) => row.status === 'posted').map((row) => ({ amount: row.gross, currency: row.currency }))}
                />
              )
            : undefined,
      })),
  ]

  return (
    <>
      <JournalView<InvoiceSummary>
        title={kind === 'invoice' ? 'journal.title.invoice' : 'journal.title.credit_note'}
        count="journal.count.documents"
        seen={seenCount(journal)}
        actions={actions}
        selected={selected?.number}
        filters={
          <>
            <PeriodPopover value={period} onChange={setPeriod} />
            <CustomerFilter value={customer.id} label={customer.label} onChange={(id, label) => setCustomer({ id, label })} />
            <StatusSelect value={status} options={STATUS_OPTIONS.documents} onChange={setStatus} />
            <WarehouseSelect
              value={warehouseId}
              options={[...warehouses].map(([id, name]) => ({ id, name }))}
              onChange={setWarehouseId}
            />
            <SearchField value={text} onChange={setText} />
          </>
        }
        chooser={<ColumnChooser columns={columns} hidden={hidden} onToggle={toggleColumn} />}
        exports={<ListExportLinks list={LIST_EXPORTS.invoices} filters={filter} />}
        actionError={actionError}
        notice={
          <>
            {sold && (
              <PaidNotice
                key={sold.invoiceId}
                of={sold.of}
                change={sold.change}
                focusClose
                onClose={() => setSold(null)}
              />
            )}
            {balances.failed && (
              <LoadError
                text={intl.formatMessage(message('payment.state.unreadable'))}
                cause={balances.failed.cause}
                onRetry={balances.failed.retry}
              />
            )}
          </>
        }
        columns={table}
        rows={rows}
        rowKey={(row) => row.id}
        state={{
          of: (row) => (row.status === 'posted' ? 'posted' : row.markedForDeletion ? 'marked' : 'draft'),
          legend: ['posted', 'draft', 'marked'],
          iconOnly: hidden.has('status'),
        }}
        selection={{
          key: selectedId,
          onSelect: (row) => choose(row.id),
          onDrop: () => {
            setSelectedId(null)
            setConfirmId(null)
          },
          onOpen: (row) => onOpen?.(row),
          // A return's draft has no number to tap, so on a phone its card opens it (ERPCO-1024).
          tapOpens: readOnly,
        }}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={reload}
        pager={pagerOf(journal)}
        filtered={filtered}
        onClear={clearFilters}
        empty={{
          none: 'journal.empty.title',
          filtered: 'journal.empty.filtered',
          hint: readOnly ? 'credit.empty.hint' : mayWrite ? 'journal.empty.hint' : undefined,
        }}
        hint="journal.hint.open"
      />
      {showing && (
        <PdfScreen
          title={intl.formatMessage(message(showing.row.kind === 'credit_note' ? 'form.title.credit_note' : 'form.title.invoice'), {
            number: showing.row.number ?? missing,
          })}
          sendable
          load={(signal) => downloadInvoicePdf(showing.row, signal, showing.paper.form)}
          failureText={(cause) =>
            intl.formatMessage(message('sales.pdf.failed'), { number: showing.row.number ?? missing, reason: reason(cause) })
          }
          onClose={() => setShowing(null)}
        />
      )}
      {printForm.question}
      {confirmRow && takingFrom && (
        <RetailListPay
          key={confirmRow.id}
          row={confirmRow}
          customer={takingFrom.name}
          shop={(confirmRow.warehouseId && warehouses.get(confirmRow.warehouseId)) || missing}
          employee={employee}
          naming={namedChoice}
          onPost={(read, payment, change, named) => post(confirmRow, read, payment, false, change, named)}
          onOrdinary={() => setPlainId(confirmRow.id)}
          onShort={(read, cause) => {
            setConfirmId(null)
            setRefusal(refusalOf(read, cause))
          }}
          onClose={(unsure) => {
            setConfirmId(null)
            if (unsure) reload()
          }}
        />
      )}
      {confirmRow && !takingFrom && (
        <InvoicePostConfirm
          key={confirmRow.id}
          row={confirmRow}
          details={(read) => {
            const shown = read ?? confirmRow
            return [
              ...factsOf(shown).slice(0, -1),
              [intl.formatMessage(message('form.field.warehouse')), shown.warehouseId && warehouses.get(shown.warehouseId)],
              [intl.formatMessage(message('employee.label')), employee.name],
            ]
          }}
          onCancel={() => setConfirmId(null)}
          onConfirm={(read) => void post(confirmRow, read)}
          debtOf={(read) => debtOf(confirmRow, read)}
        />
      )}
      {taking && (
        <PaymentDialog
          invoiceId={taking.id}
          number={taking.number}
          customerName={taking.buyerName ?? (taking.customerName || null)}
          warehouseId={taking.warehouseId}
          keys={postKeys}
          afterPost
          unrecorded={unrecorded}
          onClose={() => {
            setTaking(null)
            setUnrecorded(null)
            reload()
          }}
          onPaid={() => {
            setTaking(null)
            setUnrecorded(null)
            reload()
          }}
        />
      )}
      {/* Only the refused name's list: the own-name question must not cover the question before a post. */}
      {employee.list && <EmployeeDialogs choice={employee} />}
      {refusal && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={<ProblemText said={refusal} />}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setRefusal(null)}
        />
      )}
      {asking && (
        <MarkConfirm
          details={factsOf(asking)}
          onCancel={() => setAsking(null)}
          onConfirm={() => {
            setAsking(null)
            void mark(asking)
          }}
        />
      )}
    </>
  )
}
