import { useEffect, useEffectEvent, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse } from '../auth/session'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { OffToolbar } from '../components/OffToolbar'
import { SoonButton } from '../components/Soon'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { MarkConfirm } from '../journal/MarkConfirm'
import { useMemberNames } from '../journal/useMemberNames'
import { ProblemError } from '../metadata/api'
import { useRecordNames } from '../metadata/useRecordNames'
import { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { createOrder, getOrder, markOrder, updateOrder, type OrderDetail } from '../sales/orders'
import { useUnsavedChanges } from '../unsaved'
import { useWindowState } from '../components/windowContext'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { CommentField } from './CommentField'
import { CreateFromMenu } from './CreateFromMenu'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { DocumentStructureDialog } from './DocumentStructureDialog'
import { DocumentLines, DocumentTotals, sharedPercent } from './DocumentLines'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { orderName, orderTitle } from './documentName'
import { OrderStateLine, OrderStateRoom } from './OrderStateMark'
import { useOrderStates } from './useOrderStates'
import type { Draft, LineDraft } from './draft'
import { FIELD_LABELS } from './fieldLabels'
import { useAsked } from './useAsked'
import { useSeries } from '../series/useSeries'
import { InvoiceFromOrderDialog } from './InvoiceFromOrderDialog'
import { OrderTransfers } from './OrderTransfers'
import { SendForOrderDialog } from './SendForOrderDialog'
import { isPositive, movedByLine } from '../sales/orderSend'
import { missingInOrder, orderDraft, orderInput } from './orderDraft'
import { invoiceState } from './orderInvoices'
import { priceListOf, withPriceList } from './priceList'
import { PriceListField } from './PriceListField'
import { usePriceList } from './usePriceList'
import { useCompanyToday } from '../today'
import { ReferenceSelect } from './ReferenceSelect'
import { RetailFix, RetailHint } from './RetailNotes'
import { useRetailBuyers, useShopChoice } from './useRetailBuyers'
import { buyerOfShop, retailBuyer } from '../sales/retail'
import { lineItems, lineSaid, priceItems } from './lineSaid'
import { refusedAt, refusedCells, refusedLine, stillRefused, type Refused, type RefusedCell } from './refusedAt'
import { useFailureText } from './useFailureText'
import { refusedMark, withOrderDocuments } from './orderDocuments'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { usePreview } from './usePreview'
import { OrderMoneyDialog } from './OrderMoneyDialog'
import { OrderMoneyPanel } from './OrderMoneyPanel'
import { OrderMoneyReverse, OrderMoneyTakeBack } from './OrderMoneyReverse'
import { useInvoiceNumbers } from './useInvoiceNumbers'
import { above, useOrderMoney } from './useOrderMoney'
import type { AdvanceApplication, AdvanceRow, OrderAdvances } from '../sales/advances'
import { WarehouseSelect } from './WarehouseSelect'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'

type Props = {
  /** The stored order to open; null starts a new one. */
  id: string | null
  onClose: () => void
  onOpenInvoice: (invoiceId: string) => void
  /** Opens a transfer made for the order; without it the numbers are plain text. */
  onOpenTransfer?: (documentId: string) => void
}

/** Loads the order, then hands it to the editor; a new order needs no load. */
export function OrderForm({ id, onClose, onOpenInvoice, onOpenTransfer }: Props) {
  const intl = useIntl()
  const reason = useFailureText()
  const [loaded, setLoaded] = useState<OrderDetail | null>(null)
  const [failed, setFailed] = useState<{ reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!id) return
    const abort = new AbortController()
    getOrder(id, abort.signal).then(
      (order) => !abort.signal.aborted && setLoaded(order),
      (cause: unknown) => !abort.signal.aborted && setFailed({ reason: reason(cause).text, cause }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the order.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, attempt])

  if (failed) {
    return (
      <section className="records document">
        <button type="button" className="journal-button" onClick={onClose}>
          {intl.formatMessage(message('form.close'))}
        </button>
        <LoadError
          text={intl.formatMessage(message('form.loadFailed'), { reason: failed.reason })}
          cause={failed.cause}
          onRetry={() => {
            setFailed(null)
            setAttempt((previous) => previous + 1)
          }}
        />
      </section>
    )
  }
  if (id && !loaded) {
    return (
      <Skeleton />
    )
  }
  return <OrderEditor initial={loaded} onClose={onClose} onOpenInvoice={onOpenInvoice} onOpenTransfer={onOpenTransfer} />
}

function OrderEditor({ initial, onClose, onOpenInvoice, onOpenTransfer }: Omit<Props, 'id'> & { initial: OrderDetail | null }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLElement>(null)

  const [order, setOrder] = useState<OrderDetail | null>(initial)
  const ownShop = onlyWarehouse(useAuth().user)
  const [draft, setDraft] = useState<Draft>(() => orderDraft(initial, '', ownShop))
  const [saved, setSaved] = useState<string>(() => JSON.stringify(orderInput(orderDraft(initial, '', ownShop))))
  // A new order gets the company's date when the server answers: a typed date stays, and the form is not marked changed.
  useCompanyToday((today) => {
    if (initial || !today) return
    setDraft((current) => ({ ...current, issueDate: current.issueDate || today }))
    const blank = JSON.stringify(orderInput(orderDraft(null, '', ownShop)))
    setSaved((current) =>
      withPriceList(current, '') === blank
        ? withPriceList(JSON.stringify(orderInput(orderDraft(null, today, ownShop))), priceListOf(current))
        : current,
    )
  })
  // What to do once the user agrees to lose unsaved changes: close the form, or open one of the order's invoices.
  const [leaving, setLeaving] = useState<(() => void) | null>(null)
  const [confirmMark, setConfirmMark] = useState(false)
  const [invoicing, setInvoicing] = useState(false)
  const [sending, setSending] = useState(false)
  const [structure, setStructure] = useState(false)
  const [busy, setBusy] = useState(false)
  // `cells`: the wrong fields a refused save lists one by one, in the order of the list. A later message replaces both.
  const [error, setError] = useState<(Said & { cells?: RefusedCell[] }) | null>(null)
  const [refused, setRefused] = useState<Refused[]>([])
  const [notice, setNotice] = useState<string | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  const retail = useRetailBuyers()
  const standing = retailBuyer(retail.buyers, draft.customerId)
  const shopBuyer = buyerOfShop(retail.buyers, draft.warehouseId)
  const customerChoice = useShopChoice(retail.buyers, shopBuyer)
  // A save refused for another shop's retail buyer: the banner offers this shop's.
  const [fix, setFix] = useState<Said | null>(null)
  const [swapped, setSwapped] = useState(false)

  const invoiced = order?.status === 'invoiced'
  const { user } = useAuth()
  // Without sales.write the server refuses a save, a mark and an invoice: the order opens locked (GH #1178).
  const mayWrite = can(user, 'sales.write')
  // Without payments.read nothing about money is asked or shown; the server still refuses what money forbids.
  const moneyRead = useOrderMoney(order?.id, can(user, 'payments.read'), `${order?.version}:${order?.markedForDeletion}`)
  const money = moneyRead.money
  const held = money !== null && above(money.held)
  // From the first row on the order keeps its customer and warehouse, also after all of it was given back.
  const recorded = money !== null && money.rows.length > 0
  // The window keeps the figures it was opened with: a later read that fails must not close it over what it has to say.
  const [moneyDialog, setMoneyDialog] = useState<{ kind: 'take' | 'back'; money: OrderAdvances } | null>(null)
  const [undoing, setUndoing] = useState<AdvanceRow | null>(null)
  const [takingBack, setTakingBack] = useState<{ use: AdvanceApplication; currency: string } | null>(null)
  const invoiceNumbers = useInvoiceNumbers(order, money?.applications)
  // A part-sold order is still open, but what an invoice was made from stays as it was. A member of some shops is not shown
  // the other shops' invoices; what is left on the lines counts them all.
  const invoices = order?.invoices ?? []
  const live = invoices.filter((invoice) => !invoice.markedForDeletion)
  const soldSome = order?.lines.some((line) => line.openQuantity != null && Number(line.openQuantity) < Number(line.quantity)) ?? false
  const partSold = !invoiced && (soldSome || live.length > 0)
  // Goods sent to the shop fix the order too: the server refuses a change once it has a transfer.
  const transfers = order?.transfers ?? []
  const toSend = order?.toSend ?? []
  const lockedBecause = invoiced
    ? 'order.invoiced'
    : partSold
      ? order?.markedForDeletion
        ? 'order.closedRest'
        : 'order.partlySold'
      : transfers.length > 0
        ? 'order.send.locked'
        : null
  const readOnly = lockedBecause !== null || !mayWrite
  // The money was taken for these goods at these prices: the lines stay while some of it is held.
  const linesLocked = readOnly || held
  const changed = JSON.stringify(orderInput(draft)) !== saved
  const { book } = useSeries(linesLocked ? [] : draft.lines.map((line) => line.productId))
  useUnsavedChanges(changed && !readOnly)
  const prices = usePriceList({
    draft,
    setDraft,
    setSaved,
    editable: !linesLocked,
    isNew: initial === null && order === null,
    savedName: order?.priceListName,
  })

  // In a window of its own nothing this form opens takes its place, so what was typed stays where it is.
  const documentWindow = useDocumentWindow()
  useDocumentName(order?.id ?? null, {
    number: order?.number,
    party: draft.customerLabel || undefined,
    date: draft.issueDate ? formatDate(draft.issueDate, format) : undefined,
  })
  // A window shown again may hold what has since changed (an invoice made from it, another window). A form with nothing
  // typed reads it again; one with typed values keeps them, and the server refuses a save of an old version.
  const { visit } = useWindowState()
  const readAt = useRef(visit)
  const readsOnShow = documentWindow !== null && !changed && !busy
  const states = useOrderStates(order, money && `${money.held} ${money.rows.length}`, readsOnShow)
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!readsOnShow || !order) return
    moneyRead.reread()
    getOrder(order.id, signal).then(
      (next) => !signal.aborted && apply(next),
      () => undefined, // what is on screen stays, and the next action says what is wrong
    )
  })
  const apply = useEffectEvent((next: OrderDetail) => {
    if (!changed && !busy && JSON.stringify(next) !== JSON.stringify(order)) show(next)
  })
  useEffect(() => {
    if (readAt.current === visit) return
    readAt.current = visit
    const abort = new AbortController()
    reread(abort.signal)
    return () => abort.abort()
  }, [visit])

  // A line picked here or an older answer may carry no product name, so it is looked up.
  const names = useRecordNames(
    'product',
    draft.lines.filter((line) => line.productId && !line.productLabel).map((line) => line.productId),
  )
  const lines = draft.lines.map((line) => ({ ...line, productLabel: line.productLabel || names[line.productId] || '' }))

  // An invoiced or part-sold order stores no amounts, and pricing it again today could differ from its invoices: it shows "—".
  // So does any order for a member without sales.write: the server refuses them the preview.
  const preview = usePreview(draft, mayWrite && !invoiced && !partSold)
  const amounts = (line: LineDraft) => preview.priced?.lines.get(line.key) ?? null
  const currency = preview.priced?.currency ?? null
  // An order stores no VAT status: it follows the preview, and today's status until there is one.
  const payerToday = useVatPayerToday()
  const vatFree = !(preview.payer ?? payerToday ?? true)

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setFix(null)
    const next = { ...draft, ...patch }
    // A mark goes when its own value changes; the others stay, with the list (decision 174).
    setRefused((current) => stillRefused(current, draft, next))
    // The list counts the rows as they were saved: with a row added or removed its numbers would be wrong.
    if (next.lines.length !== draft.lines.length || next.lines.some((line, index) => line.key !== draft.lines[index].key)) {
      setError((current) => (current?.cells ? null : current))
    }
    setDraft((current) => ({ ...current, ...patch }))
  }

  const missing = useAsked(
    missingInOrder(draft, book).map((gap) => ({
      ...gap,
      id: gap.line === undefined ? gap.field : `${gap.field}:${draft.lines[gap.line - 1].key}`,
    })),
  )
  const fields = missing.left.map((gap) => {
    const field = intl.formatMessage(message(FIELD_LABELS[gap.field]))
    return gap.line === undefined ? field : intl.formatMessage(message('form.required.line'), { field, line: gap.line })
  })
  const alert = error ?? (fields.length > 0 ? { text: intl.formatMessage(message('form.required'), { fields: fields.join(', ') }) } : null)
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  function complete(): boolean {
    if (missing.ask()) return true
    showRefusal()
    setNotice(null)
    return false
  }

  function show(next: OrderDetail) {
    const fresh = orderDraft(next)
    // The names already on screen stay, so a saved form does not blink.
    fresh.customerLabel ||= draft.customerLabel
    fresh.lines = fresh.lines.map((line) => ({
      ...line,
      productLabel: line.productLabel || (lines.find((shown) => shown.productId === line.productId)?.productLabel ?? ''),
    }))
    setOrder(next)
    // What was marked and listed belongs to the draft that is replaced here.
    setRefused([])
    setError((current) => (current?.cells ? null : current))
    setDraft(fresh)
    setSaved(JSON.stringify(orderInput(fresh)))
    prices.settled()
  }

  /** A retail buyer goes with the warehouse; a named customer, and an empty field, stay as they are. */
  function placed(warehouseId: string) {
    if (!standing) {
      edit({ warehouseId })
      return
    }
    const next = buyerOfShop(retail.buyers, warehouseId)
    edit({ warehouseId, customerId: next?.id ?? '', customerLabel: next?.name ?? '' })
    setSwapped(next !== undefined && next.id !== standing.id)
  }

  /** Another shop's retail buyer orders in its own shop only; with a buyer of this shop, one button puts it. */
  function otherShop() {
    const said = (key: MessageKey, values?: Record<string, string>): Said => ({
      text: saveFailure(intl, intl.formatMessage(message(key), values), undefined),
    })
    if (standing && shopBuyer) {
      setFix(said('retail.otherShop', {
        buyerShop: warehouseName(standing.warehouseId) ?? '',
        shop: warehouseName(draft.warehouseId) ?? '',
      }))
    } else setError(said('retail.order.otherShopSave'))
  }

  /** Marks the stored order for deletion or takes the mark off, then shows what the server now holds. */
  async function onMark(value: boolean) {
    setConfirmMark(false)
    setError(null)
    if (!order) return
    setBusy(true)
    try {
      await markOrder(order.id, value)
    } catch (cause) {
      // One code for two cases (a save and a mark). On a mark it means a draft invoice, one this member may not be shown too.
      const said = reason(cause)
      const holds = value && cause instanceof ProblemError && cause.code === 'sales.order_has_documents'
      const text = holds
        ? await refusedMark(intl, order.id, intl.formatMessage(message('order.mark.draft')))
        : await withOrderDocuments(intl, cause, order.id, said.text)
      const named = { ...said, text }
      setError(inSentence(named, (text) => intl.formatMessage(message('journal.mark.failed'), { reason: text })))
      if (cause instanceof ProblemError) moneyRead.reread()
      setBusy(false)
      return
    }
    try {
      show(await getOrder(order.id))
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.loadFailed'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  async function onSave() {
    setError(null)
    setRefused([])
    setFix(null)
    if (!complete()) return
    setBusy(true)
    try {
      const input = orderInput(draft, order?.version, book)
      const next = order
        ? await updateOrder(order.id, input)
        : await keys.run(`create:${JSON.stringify(input)}`, (key) => createOrder(input, key))
      // Only the read of one order says what is left to send. The order is saved even where that read fails.
      show(await getOrder(next.id).catch(() => next))
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      const at = refusedAt(cause, draft)
      const cells = refusedCells(cause, draft)
      const several = cells.length > 1
      setRefused(several ? cells : at ? [at] : [])
      if (cause instanceof ProblemError && cause.code === 'sales.order_advance_other_shop') otherShop()
      // `lines` carry the product names the rows show.
      else {
        const sent = { ...draft, lines }
        const said = reason(cause)
        if (order) said.text = await withOrderDocuments(intl, cause, order.id, said.text)
        setError(
          several
            ? {
                ...said,
                text: saveFailure(intl, intl.formatMessage(message('lineRefusal.several'))),
                items: priceItems(intl, reason, cause, sent)?.map(({ item }) => item) ?? lineItems(intl, said, cause, cells, sent),
                cells,
              }
            : inSentence(lineSaid(intl, said, cause, at, sent), (text) => saveFailure(intl, text, refusedLine(at))),
        )
      }
      // The server may have refused it for money taken since it was read: the lines and the panel must show that.
      if (cause instanceof ProblemError) moneyRead.reread()
    } finally {
      setBusy(false)
    }
  }

  /** A click on a listed fault goes to its field. */
  function goToCell(index: number) {
    const cell = error?.cells?.[index]
    if (!cell) return
    const { key, field } = cell
    const row = form.current?.querySelector(`tr[data-line="${key}"]`)
    const box = row?.querySelector<HTMLElement>(
      field === 'characteristicId'
        ? '[data-field="productId"] [aria-invalid="true"]'
        : `[data-field="${field}"] :is(input, select, button)`,
    )
    box?.focus()
    box?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
  }

  const title = order ? orderTitle(intl, order, format) : intl.formatMessage(message('order.title.new'))
  const status = order?.markedForDeletion ? 'marked' : 'draft'
  const statusText = intl.formatMessage(
    message(invoiced ? 'journal.status.invoiced' : order?.markedForDeletion ? 'journal.marked' : 'sales.status.draft'),
  )
  const invoiceOff = invoiced
    ? intl.formatMessage(message('order.invoiced'))
    : !order || changed
      ? intl.formatMessage(message('order.saveFirst'))
      : order.markedForDeletion
        ? intl.formatMessage(message('order.marked'))
        : null
  // A mark is set on the stored order, so unsaved changes would be lost with the reload after it.
  // A draft invoice still counts on the order; with posted ones only, marking closes what is left.
  const markOff = invoiced
    ? intl.formatMessage(message('order.invoiced'))
    : !order || changed
      ? intl.formatMessage(message('order.saveFirst'))
      : held && !order.markedForDeletion
        ? intl.formatMessage(message('order.money.markHeld'))
        : !order.markedForDeletion && invoices.some((invoice) => invoice.status === 'draft' && !invoice.markedForDeletion)
        ? intl.formatMessage(message('order.mark.draft'))
        : !order.markedForDeletion && toSend.some((row) => isPositive(row.inTransit))
          ? intl.formatMessage(message('order.send.markInTransit'))
          : null
  /** What the mark question says it is about. */
  const facts: ConfirmDetail[] = [
    [intl.formatMessage(message('confirm.detail.document')), orderName(intl, order?.number)],
    [intl.formatMessage(message('confirm.detail.date')), formatDate(draft.issueDate, format)],
    [intl.formatMessage(message('form.field.customer')), draft.customerLabel || names[draft.customerId]],
    [
      intl.formatMessage(message('confirm.detail.amount')),
      preview.priced ? <MoneyText amount={preview.priced.gross} currency={preview.priced.currency} /> : null,
    ],
  ]
  const members = useMemberNames(order?.createdBy != null)
  const responsible = order?.createdBy ? members.get(order.createdBy) : undefined
  const unlessUnsaved = (then: () => void) => (changed && !readOnly ? setLeaving(() => then) : then())
  const leave = () => unlessUnsaved(onClose)
  // Opening another document loses nothing where each has its own window.
  const toAnother = (then: () => void) => (documentWindow ? then() : unlessUnsaved(then))
  const warehouseName = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name
  const movedOfLine = order && transfers.length > 0 ? movedByLine(order.lines, toSend) : null

  const mayTake = can(user, 'payments.write') && money !== null && above(money.canTake) && !order?.markedForDeletion
  // An order is "invoiced" once its invoices cover its goods, drafts included, and money is still taken while they are drafts:
  // the menu then stays open for the receipt alone.
  const payOnly = invoiced && mayTake
  // Goods still go to the shop for an invoiced order: the warehouse sends what the shop does not hold.
  const maySend = can(user, 'sales.order_transfer') && toSend.length > 0 && !order?.markedForDeletion
  const sendOnly = invoiced && maySend && toSend.some((row) => isPositive(row.leftToSend))
  const notInvoice = payOnly || sendOnly
  // A transfer is opened from the warehouse's own item, which needs both rights; without them its number is plain text.
  const openTransfer =
    onOpenTransfer && can(user, 'inventory.write') && can(user, 'inventory.read')
      ? (documentId: string) => toAnother(() => onOpenTransfer(documentId))
      : undefined
  // Money is moved on the order as it is stored.
  const moneyOff = changed && !readOnly ? intl.formatMessage(message('order.saveFirst')) : null

  function moneyMoved(said: MessageKey) {
    setMoneyDialog(null)
    setUndoing(null)
    setTakingBack(null)
    setError(null)
    setNotice(intl.formatMessage(message(said)))
    moneyRead.reread()
  }

  useDocumentKeys(form, {
    save: () => {
      if (!readOnly && !busy) void onSave()
    },
    close: leave,
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        status={{ state: invoiced ? 'invoiced' : status, text: statusText }}
        unsaved={changed && !readOnly}
        note={
          states?.sold ? (
            <OrderStateLine states={{ ...states, sold: states.sold }} />
          ) : money && held ? (
            <>
              {intl.formatMessage(message('order.money.heldShort'))}{' '}
              <strong>
                <MoneyText amount={money.held} currency={money.currency} />
              </strong>
            </>
          ) : (
            // The line's room is kept while it is read, so the form below does not jump after a save.
            order && <OrderStateRoom rows={can(user, 'payments.read') ? 3 : 2} />
          )
        }
      />

      <OffToolbar busy={busy} className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {mayWrite && (
          <span className="document-primary">
            <FormButton
              text={intl.formatMessage(message('form.action.save'))}
              shortcut="save"
              primary
              offReason={lockedBecause && intl.formatMessage(message(lockedBecause))}
              busy={busy}
              onClick={() => void onSave()}
            />
          </span>
        )}
        {/* With several invoices "the invoice" names none: the list under the lines opens each of them. */}
        {order?.invoiceId && live.length <= 1 && (
          <button type="button" className="journal-button" onClick={() => toAnother(() => onOpenInvoice(order.invoiceId!))}>
            {intl.formatMessage(message('order.openInvoice'))}
          </button>
        )}
        {mayWrite && (
          <FormButton
            text={intl.formatMessage(message(order?.markedForDeletion ? 'journal.action.unmark' : 'journal.action.markDeleted'))}
            offReason={markOff}
            busy={busy}
            onClick={() => (order?.markedForDeletion ? void onMark(false) : setConfirmMark(true))}
          />
        )}
        <span className="journal-toolbar-end">
          {(mayWrite || mayTake || maySend) && (
            <CreateFromMenu
              offReason={notInvoice ? null : invoiceOff}
              items={[
                ...(mayWrite && !notInvoice ? [{ id: 'invoice', label: 'order.invoice.title' as const, onChoose: () => setInvoicing(true) }] : []),
                ...(maySend ? [{ id: 'transfer', label: 'nav.item.transfer' as const, onChoose: () => setSending(true) }] : []),
                ...(mayTake ? [{ id: 'payment', label: 'payment.title' as const, onChoose: () => money && setMoneyDialog({ kind: 'take', money }) }] : []),
              ]}
            />
          )}
          {order ? (
            <button type="button" className="journal-button" onClick={() => setStructure(true)}>
              {intl.formatMessage(message('structure.title'))}
            </button>
          ) : (
            <SoonButton className="journal-button" reason={intl.formatMessage(message('order.saveFirst'))}>
              {intl.formatMessage(message('structure.title'))}
            </SoonButton>
          )}
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={leave} />
        </span>
      </OffToolbar>

      {leaving && <LeaveDialog onLeave={leaving} onStay={() => setLeaving(null)} />}
      {confirmMark && (
        <MarkConfirm
          details={facts}
          also={partSold ? intl.formatMessage(message('order.mark.closesRest')) : undefined}
          onConfirm={() => void onMark(true)}
          onCancel={() => setConfirmMark(false)}
        />
      )}
      {alert && (
        <div role="alert" className="error form-refusal" ref={holdRefusal}>
          <ProblemText said={alert} onItem={error?.cells ? goToCell : undefined} />
        </div>
      )}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}
      {lockedBecause && !mayWrite && <LockedNotice>{intl.formatMessage(message(lockedBecause))}</LockedNotice>}
      {!readOnly && recorded && (
        <LockedNotice>{intl.formatMessage(message(held ? 'order.money.locked' : 'order.money.partyLocked'))}</LockedNotice>
      )}
      {structure && order && (
        <DocumentStructureDialog start={{ kind: 'order', id: order.id }} onClose={() => setStructure(false)} />
      )}
      {invoicing && order && (
        <InvoiceFromOrderDialog
          order={order}
          keys={keys}
          // The order's window stays mounted under the invoice's: the dialog closes before the invoice is shown.
          onOpenInvoice={(invoiceId) => {
            setInvoicing(false)
            onOpenInvoice(invoiceId)
          }}
          onReread={show}
          onClose={() => setInvoicing(false)}
        />
      )}
      {sending && order && (
        <SendForOrderDialog
          order={order}
          rows={toSend}
          keys={keys}
          reread={async () => {
            const next = await getOrder(order.id)
            show(next)
            return next.toSend ?? []
          }}
          onSent={() => {
            setSending(false)
            setError(null)
            getOrder(order.id).then(show, (cause: unknown) =>
              setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.loadFailed'), { reason: said }))),
            )
          }}
          onClose={() => setSending(false)}
          sent={
            <OrderTransfers
              compact
              transfers={transfers}
              warehouseName={warehouseName}
              onOpen={openTransfer}
            />
          }
        />
      )}

      {fix && shopBuyer && (
        <RetailFix
          said={fix}
          buyer={shopBuyer}
          disabled={busy}
          onUse={() => edit({ customerId: shopBuyer.id, customerLabel: shopBuyer.name })}
        />
      )}
      {/* The answer to a save replaces the draft, so nothing is edited while one is on its way. */}
      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields">
          <label>
            {intl.formatMessage(message('form.field.issueDate'))}
            <input
              type="date"
              value={draft.issueDate}
              disabled={readOnly}
              aria-invalid={refused.some((one) => one.field === 'date') || undefined}
              onChange={(event) => {
                prices.dateChanged()
                edit({ issueDate: event.target.value })
              }} />
          </label>
          <div className={retail.buyers.length > 0 ? 'retail-customer retail-wide' : 'retail-customer'}>
            <label>
              {intl.formatMessage(message('form.field.customer'))}
              <ReferenceSelect
                entity="customer"
                ariaLabel={intl.formatMessage(message('form.field.customer'))}
                value={draft.customerId}
                label={draft.customerLabel || standing?.name || ''}
                disabled={readOnly || recorded}
                arrange={customerChoice}
                inputProps={fix ? { 'aria-invalid': true } : undefined}
                onChange={(customerId, customerLabel) => {
                  setSwapped(false)
                  edit({ customerId, customerLabel })
                }}
              />
            </label>
            <RetailHint text={swapped ? 'retail.swapped' : null} />
          </div>
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={draft.warehouseId}
              // A warehouse the list does not have (not read yet, or not allowed): it stays the choice, so a save keeps it.
              label={
                warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ??
                intl.formatMessage(message('order.warehouse.unlisted'))
              }
              disabled={readOnly || recorded}
              activeOnly
              inputProps={{ placeholder: intl.formatMessage(message('order.warehouse.none')) }}
              onChange={(warehouseId, name) => {
                // One created in the selection window is not in the list loaded with the form.
                if (warehouseId) {
                  setWarehouses((list) => (list.some((w) => w.id === warehouseId) ? list : [...list, { id: warehouseId, name }]))
                }
                placed(warehouseId)
              }}
            />
          </label>
          <PriceListField prices={prices} invalid={refused.some((one) => one.field === 'priceList')} />
          {currency && (
            <label>
              {intl.formatMessage(message('form.field.currency'))}
              <input type="text" readOnly value={currency} />
            </label>
          )}
          {responsible && (
            <label>
              {intl.formatMessage(message('form.field.responsible'))}
              <input type="text" readOnly value={responsible} />
            </label>
          )}
        </div>

        <DocumentLines
          lines={lines}
          amounts={amounts}
          totals={preview.priced}
          currency={currency}
          readOnly={linesLocked}
          refused={refused}
          vatFree={vatFree}
          onChange={(next) => edit({ lines: next })}
          onProduct={prices.productChosen}
          priceHint={prices.hint}
          stockWarehouseId={draft.warehouseId}
          priceAt={{ listId: draft.priceListId, on: draft.issueDate }}
          series={{ book, warehouseId: draft.warehouseId }}
          moved={movedOfLine ? (index) => movedOfLine[index] ?? null : undefined}
          progress={
            soldSome
              ? (index) => {
                  const line = order?.lines[index]
                  if (line?.openQuantity == null) return null
                  const sold = addDecimals([line.quantity, `-${line.openQuantity}`])
                  return sold === null ? null : { sold, open: line.openQuantity }
                }
              : undefined
          }
        />
      </fieldset>

      {invoices.length > 0 && (
        <div className="records">
          <table className="document-lines movements order-invoices">
            <caption>{intl.formatMessage(message('order.invoices'))}</caption>
            <thead>
              <tr>
                <th scope="col">{intl.formatMessage(message('order.invoices.document'))}</th>
                <th scope="col">{intl.formatMessage(message('journal.column.date'))}</th>
                <th scope="col">{intl.formatMessage(message('order.invoices.warehouse'))}</th>
                <th scope="col">{intl.formatMessage(message('order.invoices.state'))}</th>
              </tr>
            </thead>
            <tbody>
              {invoices.map((invoice) => (
                <tr key={invoice.id} className={invoice.markedForDeletion ? 'muted' : undefined}>
                  <td>
                    <button type="button" className="link-button" onClick={() => toAnother(() => onOpenInvoice(invoice.id))}>
                      {intl.formatMessage(message('sales.kind.invoice'))}
                      {invoice.number && ` ${invoice.number}`}
                    </button>
                  </td>
                  <td>{formatDate(invoice.issueDate, format)}</td>
                  <td>
                    {warehouses.find((warehouse) => warehouse.id === invoice.warehouseId)?.name ??
                      intl.formatMessage(message('sales.missing'))}
                  </td>
                  <td>{intl.formatMessage(message(invoiceState(invoice)))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {transfers.length > 0 && (
        <OrderTransfers
          transfers={transfers}
          warehouseName={warehouseName}
          onOpen={openTransfer}
        />
      )}

      <div className="document-foot">
        <fieldset className="form-body" disabled={busy}>
          <CommentField value={draft.comment} disabled={readOnly} onChange={(comment) => edit({ comment })} />
        </fieldset>
        <DocumentTotals
          totals={preview.priced}
          currency={currency}
          vatPercent={sharedPercent(lines, amounts)}
          noVat={vatFree ? intl.formatMessage(message('form.noVat.total')) : undefined}
        />
      </div>
      {money && recorded && (
        <OrderMoneyPanel
          money={money}
          invoiceNumbers={invoiceNumbers}
          offReason={moneyOff}
          onTake={mayTake ? () => setMoneyDialog({ kind: 'take', money }) : undefined}
          onGiveBack={can(user, 'payments.refund') ? () => setMoneyDialog({ kind: 'back', money }) : undefined}
          onReverse={can(user, 'payments.reverse') ? setUndoing : undefined}
          onTakeBack={can(user, 'payments.reverse') ? (use) => setTakingBack({ use, currency: money.currency }) : undefined}
        />
      )}
      {moneyRead.failure && (
        <LoadError
          text={intl.formatMessage(message('order.money.readFailed'), { reason: moneyRead.failure.text })}
          onRetry={moneyRead.reread}
        />
      )}
      {moneyDialog && order && (
        <OrderMoneyDialog
          kind={moneyDialog.kind}
          orderId={order.id}
          number={order.number}
          warehouseId={order.warehouseId ?? null}
          money={moneyDialog.money}
          total={preview.priced?.gross ?? null}
          keys={keys}
          onReread={moneyRead.reread}
          onSaved={() => moneyMoved(moneyDialog.kind === 'take' ? 'payment.saved' : 'refund.saved')}
          onClose={() => setMoneyDialog(null)}
        />
      )}
      {undoing && (
        <OrderMoneyReverse
          order={title}
          row={undoing}
          keys={keys}
          onReversed={() => moneyMoved('journal.reverse.done')}
          // An answer lost on the way leaves unknown whether it was reversed: the money is read again however it is closed.
          onClose={() => {
            setUndoing(null)
            moneyRead.reread()
          }}
        />
      )}
      {takingBack && (
        <OrderMoneyTakeBack
          use={takingBack.use}
          currency={takingBack.currency}
          invoiceNumber={invoiceNumbers.get(takingBack.use.invoiceId) ?? null}
          keys={keys}
          onTakenBack={() => moneyMoved('order.money.takeBack.done')}
          // As with a reversal: after a lost answer the money is read again however the window is closed.
          onClose={() => {
            setTakingBack(null)
            moneyRead.reread()
          }}
        />
      )}
      {preview.failure && (
        <p role="status" className="muted">
          <ProblemText said={inSentence(preview.failure, (said) => intl.formatMessage(message('form.preview.failed'), { reason: said }))} />
        </p>
      )}
    </section>
  )
}
