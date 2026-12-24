import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { OffToolbar } from '../components/OffToolbar'
import { SoonButton } from '../components/Soon'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { MarkConfirm } from '../journal/MarkConfirm'
import { useMemberNames } from '../journal/useMemberNames'
import { useRecordNames } from '../metadata/useRecordNames'
import { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { createOrder, getOrder, markOrder, updateOrder, type OrderDetail } from '../sales/orders'
import { useUnsavedChanges } from '../unsaved'
import { CommentField } from './CommentField'
import { CreateFromMenu } from './CreateFromMenu'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { DocumentStructureDialog } from './DocumentStructureDialog'
import { DocumentLines, DocumentTotals, sharedPercent } from './DocumentLines'
import type { Draft, LineDraft } from './draft'
import { FIELD_LABELS } from './fieldLabels'
import { useAsked } from './useAsked'
import { InvoiceFromOrderDialog } from './InvoiceFromOrderDialog'
import { missingInOrder, orderDraft, orderInput } from './orderDraft'
import { priceListOf, withPriceList } from './priceList'
import { PriceListField } from './PriceListField'
import { usePriceList } from './usePriceList'
import { useCompanyToday } from '../today'
import { ReferenceSelect } from './ReferenceSelect'
import { refusedAt, refusedLine, type Refused } from './refusedAt'
import { useFailureText } from './useFailureText'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { usePreview } from './usePreview'
import { WarehouseSelect } from './WarehouseSelect'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'

type Props = {
  /** The stored order to open; null starts a new one. */
  id: string | null
  onClose: () => void
  onOpenInvoice: (invoiceId: string) => void
}

/** Loads the order, then hands it to the editor; a new order needs no load. */
export function OrderForm({ id, onClose, onOpenInvoice }: Props) {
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
  return <OrderEditor initial={loaded} onClose={onClose} onOpenInvoice={onOpenInvoice} />
}

function OrderEditor({ initial, onClose, onOpenInvoice }: Omit<Props, 'id'> & { initial: OrderDetail | null }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLElement>(null)

  const [order, setOrder] = useState<OrderDetail | null>(initial)
  const [draft, setDraft] = useState<Draft>(() => orderDraft(initial))
  const [saved, setSaved] = useState<string>(() => JSON.stringify(orderInput(orderDraft(initial))))
  // A new order gets the company's date when the server answers: a typed date stays, and the form is not marked changed.
  useCompanyToday((today) => {
    if (initial || !today) return
    setDraft((current) => ({ ...current, issueDate: current.issueDate || today }))
    const blank = JSON.stringify(orderInput(orderDraft(null)))
    setSaved((current) =>
      withPriceList(current, '') === blank
        ? withPriceList(JSON.stringify(orderInput(orderDraft(null, today))), priceListOf(current))
        : current,
    )
  })
  const [confirmLeave, setConfirmLeave] = useState(false)
  const [confirmMark, setConfirmMark] = useState(false)
  const [invoicing, setInvoicing] = useState(false)
  const [structure, setStructure] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  const [refused, setRefused] = useState<Refused | null>(null)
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

  const readOnly = order?.status === 'invoiced'
  const changed = JSON.stringify(orderInput(draft)) !== saved
  useUnsavedChanges(changed && !readOnly)
  const prices = usePriceList({
    draft,
    setDraft,
    setSaved,
    editable: !readOnly,
    isNew: initial === null && order === null,
    savedName: order?.priceListName,
  })

  // A line picked here or an older answer may carry no product name, so it is looked up.
  const names = useRecordNames(
    'product',
    draft.lines.filter((line) => line.productId && !line.productLabel).map((line) => line.productId),
  )
  const lines = draft.lines.map((line) => ({ ...line, productLabel: line.productLabel || names[line.productId] || '' }))

  // An invoiced order stores no amounts, and pricing it again today could differ from its invoice: it shows "—".
  const preview = usePreview(draft, !readOnly)
  const amounts = (line: LineDraft) => preview.priced?.lines.get(line.key) ?? null
  const currency = preview.priced?.currency ?? null

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setRefused(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  const missing = useAsked(
    missingInOrder(draft).map((gap) => ({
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
    setDraft(fresh)
    setSaved(JSON.stringify(orderInput(fresh)))
    prices.settled()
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
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('journal.mark.failed'), { reason: said })))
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
    setRefused(null)
    if (!complete()) return
    setBusy(true)
    try {
      const input = orderInput(draft, order?.version)
      const next = order
        ? await updateOrder(order.id, input)
        : await keys.run(`create:${JSON.stringify(input)}`, (key) => createOrder(input, key))
      show(next)
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      const at = refusedAt(cause, draft)
      setRefused(at)
      setError(inSentence(reason(cause), (said) => saveFailure(intl, said, refusedLine(at))))
    } finally {
      setBusy(false)
    }
  }

  const title = order
    ? intl.formatMessage(message('order.title'), { date: formatDate(order.orderDate, format) })
    : intl.formatMessage(message('order.title.new'))
  const status = order?.markedForDeletion ? 'marked' : 'draft'
  const statusText = intl.formatMessage(
    message(readOnly ? 'journal.status.invoiced' : order?.markedForDeletion ? 'journal.marked' : 'sales.status.draft'),
  )
  const invoiceOff = readOnly
    ? intl.formatMessage(message('order.invoiced'))
    : !order || changed
      ? intl.formatMessage(message('order.saveFirst'))
      : order.markedForDeletion
        ? intl.formatMessage(message('order.marked'))
        : null
  // A mark is set on the stored order, so unsaved changes would be lost with the reload after it.
  const markOff = readOnly
    ? intl.formatMessage(message('order.invoiced'))
    : !order || changed
      ? intl.formatMessage(message('order.saveFirst'))
      : null
  /** What the mark question says it is about. */
  const facts: ConfirmDetail[] = [
    [intl.formatMessage(message('confirm.detail.document')), intl.formatMessage(message('journal.column.order'))],
    [intl.formatMessage(message('confirm.detail.date')), formatDate(draft.issueDate, format)],
    [intl.formatMessage(message('form.field.customer')), draft.customerLabel || names[draft.customerId]],
    [
      intl.formatMessage(message('confirm.detail.amount')),
      preview.priced ? <MoneyText amount={preview.priced.gross} currency={preview.priced.currency} /> : null,
    ],
  ]
  const members = useMemberNames(order?.createdBy != null)
  const responsible = order?.createdBy ? members.get(order.createdBy) : undefined
  const leave = () => (changed && !readOnly ? setConfirmLeave(true) : onClose())

  useDocumentKeys(form, {
    save: () => {
      if (!readOnly && !busy) void onSave()
    },
    close: leave,
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading title={title} status={{ state: readOnly ? 'invoiced' : status, text: statusText }} unsaved={changed && !readOnly} />

      <OffToolbar busy={busy} className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        <span className="document-primary">
          <FormButton
            text={intl.formatMessage(message('form.action.save'))}
            shortcut="save"
            primary
            offReason={readOnly ? intl.formatMessage(message('order.invoiced')) : null}
            busy={busy}
            onClick={() => void onSave()}
          />
        </span>
        {order?.invoiceId && (
          <button type="button" className="journal-button" onClick={() => onOpenInvoice(order.invoiceId!)}>
            {intl.formatMessage(message('order.openInvoice'))}
          </button>
        )}
        <FormButton
          text={intl.formatMessage(message(order?.markedForDeletion ? 'journal.action.unmark' : 'journal.action.markDeleted'))}
          offReason={markOff}
          busy={busy}
          onClick={() => (order?.markedForDeletion ? void onMark(false) : setConfirmMark(true))}
        />
        <span className="journal-toolbar-end">
          <CreateFromMenu
            offReason={invoiceOff}
            items={[{ id: 'invoice', label: 'order.invoice.title', onChoose: () => setInvoicing(true) }]}
          />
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

      {confirmLeave && <LeaveDialog onLeave={onClose} onStay={() => setConfirmLeave(false)} />}
      {confirmMark && <MarkConfirm details={facts} onConfirm={() => void onMark(true)} onCancel={() => setConfirmMark(false)} />}
      {alert && (
        <p role="alert" className="error" ref={holdRefusal}>
          <ProblemText said={alert} />
        </p>
      )}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}
      {readOnly && <LockedNotice>{intl.formatMessage(message('order.invoiced'))}</LockedNotice>}
      {structure && order && (
        <DocumentStructureDialog start={{ kind: 'order', id: order.id }} onClose={() => setStructure(false)} />
      )}
      {invoicing && order && (
        <InvoiceFromOrderDialog
          orderId={order.id}
          orderWarehouseId={order.warehouseId ?? ''}
          keys={keys}
          onInvoiced={onOpenInvoice}
          onClose={() => setInvoicing(false)}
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
              aria-invalid={refused?.field === 'date' || undefined}
              onChange={(event) => {
                prices.dateChanged()
                edit({ issueDate: event.target.value })
              }} />
          </label>
          <label>
            {intl.formatMessage(message('form.field.customer'))}
            <ReferenceSelect
              entity="customer"
              ariaLabel={intl.formatMessage(message('form.field.customer'))}
              value={draft.customerId}
              label={draft.customerLabel}
              disabled={readOnly}
              onChange={(customerId, customerLabel) => edit({ customerId, customerLabel })}
            />
          </label>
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
              disabled={readOnly}
              activeOnly
              inputProps={{ placeholder: intl.formatMessage(message('order.warehouse.none')) }}
              onChange={(warehouseId, name) => {
                // One created in the selection window is not in the list loaded with the form.
                if (warehouseId) {
                  setWarehouses((list) => (list.some((w) => w.id === warehouseId) ? list : [...list, { id: warehouseId, name }]))
                }
                edit({ warehouseId })
              }}
            />
          </label>
          <PriceListField prices={prices} />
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
          readOnly={readOnly}
          refused={refused}
          trimmed
          onChange={(next) => edit({ lines: next })}
          onProduct={prices.productChosen}
          priceHint={prices.hint}
        />
      </fieldset>

      <div className="document-foot">
        <fieldset className="form-body" disabled={busy}>
          <CommentField value={draft.comment} disabled={readOnly} onChange={(comment) => edit({ comment })} />
        </fieldset>
        <DocumentTotals totals={preview.priced} currency={currency} vatPercent={sharedPercent(lines, amounts)} />
      </div>
      {preview.failure && (
        <p role="status" className="muted">
          <ProblemText said={inSentence(preview.failure, (said) => intl.formatMessage(message('form.preview.failed'), { reason: said }))} />
        </p>
      )}
    </section>
  )
}
