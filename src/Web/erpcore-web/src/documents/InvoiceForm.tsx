import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { SoonButton } from '../components/Soon'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { moveFocus } from '../components/arrowKeys'
import { ForbiddenError } from '../auth/apiFetch'
import { saveBlob } from '../download'
import { message } from '../i18n/locale'
import { MarkConfirm } from '../journal/MarkConfirm'
import { PostConfirm } from '../journal/PostConfirm'
import { useMemberNames } from '../journal/useMemberNames'
import { useRecordNames } from '../metadata/useRecordNames'
import {
  createInvoice,
  downloadDraftPreview,
  downloadInvoicePdf,
  getInvoice,
  listWarehouses,
  markInvoice,
  postInvoice,
  updateInvoice,
  type InvoiceDetail,
  type WarehouseName,
} from '../sales/api'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import { AvailabilityWarning } from './AvailabilityWarning'
import { CommentField } from './CommentField'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { CreateFromMenu } from './CreateFromMenu'
import { CreditNoteForm } from './CreditNoteForm'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { DocumentLines, DocumentTotals, sharedPercent } from './DocumentLines'
import { DocumentStructureDialog } from './DocumentStructureDialog'
import { MovementsDialog } from './MovementsDialog'
import { PaymentDialog } from './PaymentDialog'
import { ReferenceSelect } from './ReferenceSelect'
import {
  blankDraft,
  draftOf,
  inputOf,
  missingFields,
  snapshot,
  type Draft,
  type LineDraft,
} from './draft'
import { FIELD_LABELS } from './fieldLabels'
import { useFailureText } from './useFailureText'
import { usePreview } from './usePreview'
import { WarehouseSelect } from './WarehouseSelect'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'

type Tab = 'products' | 'extra'
type Confirm = null | 'leave' | 'openOrder' | 'mark' | 'post' | 'postClose'

/** How long the non-blocking "saved" notice stays on screen. */
const NOTICE_TIME = 5000

type Props = {
  /** The stored document to open; null starts a new draft. */
  id: string | null
  /** A stored invoice whose values fill a new draft (Kopyala). */
  copyOf?: string | null
  /** Opens this panel at once: Qaytarmalar's Yarat chooses the invoice, then lands on its credit note form. */
  startPanel?: 'creditNote'
  onClose: () => void
  /** Shows the order this invoice was made from. */
  onOpenOrder?: (id: string) => void
}

/** Loads the document, then hands it to the editor; a new draft needs no load. */
export function InvoiceForm({ id, copyOf = null, startPanel, onClose, onOpenOrder }: Props) {
  const intl = useIntl()
  // A credit note made from this invoice opens in its place.
  const [opened, setOpened] = useState<string | null>(null)
  const documentId = opened ?? id
  const source = documentId ?? copyOf
  const [loaded, setLoaded] = useState<{ source: string; detail: InvoiceDetail } | null>(null)
  const [failed, setFailed] = useState<{ source: string; reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!source) return
    const abort = new AbortController()
    getInvoice(source, abort.signal).then(
      (detail) => !abort.signal.aborted && setLoaded({ source, detail }),
      (cause: unknown) => {
        if (abort.signal.aborted) return
        const reason = cause instanceof ForbiddenError ? intl.formatMessage(message('sales.forbidden')) : String(cause instanceof Error ? cause.message : cause)
        setFailed({ source, reason, cause })
      },
    )
    return () => abort.abort()
    // The message reads the locale; a language change must not reload the document.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [source, attempt])

  if (source && failed?.source === source) {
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
  if (source && loaded?.source !== source) {
    return (
      <Skeleton />
    )
  }
  const detail = loaded?.detail ?? null
  return (
    <InvoiceEditor
      key={source ?? 'new'}
      initial={documentId ? detail : null}
      copyOf={documentId ? null : detail}
      // Only the document that was chosen opens on the panel; the credit note it makes opens as itself.
      startPanel={opened ? undefined : startPanel}
      onClose={onClose}
      onOpen={setOpened}
      onOpenOrder={onOpenOrder}
    />
  )
}

function InvoiceEditor({
  initial,
  copyOf,
  startPanel,
  onClose,
  onOpen,
  onOpenOrder,
}: {
  initial: InvoiceDetail | null
  copyOf: InvoiceDetail | null
  startPanel?: 'creditNote'
  onClose: () => void
  /** Shows another stored document in this one's place. */
  onOpen: (id: string) => void
  onOpenOrder?: (id: string) => void
}) {
  const intl = useIntl()
  const tabIds = useId()
  const format = useDisplayFormat()
  const form = useRef<HTMLElement>(null)
  const reason = useFailureText()
  const missing = intl.formatMessage(message('sales.missing'))

  const [detail, setDetail] = useState<InvoiceDetail | null>(initial)
  const [draft, setDraft] = useState<Draft>(() => (initial ? draftOf(initial) : copyOf ? draftOf(copyOf, false) : blankDraft()))
  // The values as last saved; a copy starts unsaved, so it counts as changed from the first moment.
  const [saved, setSaved] = useState<string>(() => (initial ? snapshot(draftOf(initial)) : snapshot(blankDraft())))
  const [tab, setTab] = useState<Tab>('products')
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])
  const [keys] = useState(() => new ActionKeys())
  const [panel, setPanel] = useState<null | 'payment' | 'movements' | 'creditNote' | 'structure'>(startPanel ?? null)

  const readOnly = detail !== null && (detail.status === 'posted' || detail.kind === 'credit_note')
  const changed = snapshot(draft) !== saved
  useUnsavedChanges(changed && !readOnly)
  const posted = detail?.status === 'posted'
  // A saved credit note cannot be changed, but its draft is still posted from here.
  const creditDraft = detail?.kind === 'credit_note' && !posted
  const lockedReason = intl.formatMessage(message(creditDraft ? 'form.readonly.creditDraft' : 'form.readonly'))
  const marked = detail?.status === 'draft' && detail.markedForDeletion === true
  // A stored, unchanged document shows its own amounts; anything typed since is priced by the server.
  const live = !readOnly && (detail === null || changed)
  const preview = usePreview(draft, live)

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  useEffect(() => {
    if (!notice) return
    const timer = setTimeout(() => setNotice(null), NOTICE_TIME)
    return () => clearTimeout(timer)
  }, [notice])

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  // A draft carries no buyer name (it is written at posting), so a reopened one is looked up.
  const names = useRecordNames('customer', draft.customerLabel === '' ? [draft.customerId] : [])

  function show(next: InvoiceDetail) {
    setDetail(next)
    const fresh = draftOf(next)
    // The name already on screen stays while the customer is the same.
    if (fresh.customerLabel === '' && fresh.customerId === draft.customerId) fresh.customerLabel = draft.customerLabel
    setDraft(fresh)
    setSaved(snapshot(fresh))
  }

  /** Names what is missing before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    const gaps = missingFields(draft)
    if (gaps.length === 0) return true
    const fields = gaps.map((gap) => {
      const field = intl.formatMessage(message(FIELD_LABELS[gap.field]))
      return gap.line === undefined ? field : intl.formatMessage(message('form.required.line'), { field, line: gap.line })
    })
    setNotice(null)
    setError(intl.formatMessage(message('form.required'), { fields: fields.join(', ') }))
    return false
  }

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if ((!detail || changed) && !complete()) return
    setConfirm(action)
  }

  /** Writes the form: a create (POST) for a new draft, an update (PUT with the version) for a stored one. */
  async function save(): Promise<InvoiceDetail> {
    const input = inputOf(draft, detail?.version)
    const next = detail
      ? await updateInvoice(detail.id, input)
      : await keys.run(`create:${JSON.stringify(input)}`, (key) => createInvoice(input, key))
    show(next)
    return next
  }

  async function onSave() {
    setError(null)
    if (!complete()) return
    setBusy(true)
    try {
      await save()
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      setError(saveFailure(intl, reason(cause)))
    } finally {
      setBusy(false)
    }
  }

  async function onPost(close: boolean) {
    setConfirm(null)
    setError(null)
    if ((!detail || changed) && !complete()) return
    setBusy(true)
    let target: InvoiceDetail | null = detail
    try {
      if (!target || changed) target = await save()
    } catch (cause) {
      setError(saveFailure(intl, reason(cause)))
      setBusy(false)
      return
    }
    const { id, version } = target
    try {
      await keys.run(`post:${id}:${version}`, (key) => postInvoice(id, key))
    } catch (cause) {
      setError(intl.formatMessage(message('form.postError'), { reason: reason(cause) }))
      setBusy(false)
      return
    }
    if (close) {
      onClose()
      return
    }
    // Posted from here on: the form turns read-only even if reading the number back fails.
    show({ ...target, status: 'posted' })
    try {
      show(await getInvoice(id))
    } catch (cause) {
      setError(intl.formatMessage(message('form.loadFailed'), { reason: reason(cause) }))
    } finally {
      setBusy(false)
    }
  }

  /** Marks the stored draft for deletion or takes the mark off, then shows what the server now holds. */
  async function onMark(value: boolean) {
    setConfirm(null)
    setError(null)
    if (!detail) return
    setBusy(true)
    try {
      await markInvoice(detail.id, value)
    } catch (cause) {
      setError(intl.formatMessage(message('journal.mark.failed'), { reason: reason(cause) }))
      setBusy(false)
      return
    }
    try {
      show(await getInvoice(detail.id))
    } catch (cause) {
      setError(intl.formatMessage(message('form.loadFailed'), { reason: reason(cause) }))
    } finally {
      setBusy(false)
    }
  }

  async function onPrint() {
    if (!detail) return
    setBusy(true)
    setError(null)
    try {
      const pdf = await downloadInvoicePdf(detail)
      saveBlob(pdf.blob, pdf.fileName)
    } catch (cause) {
      setError(intl.formatMessage(message('sales.pdf.failed'), { number: detail.number ?? missing, reason: reason(cause) }))
    } finally {
      setBusy(false)
    }
  }

  async function onPreview() {
    if (!detail) return
    setBusy(true)
    setError(null)
    try {
      const pdf = await downloadDraftPreview(detail)
      saveBlob(pdf.blob, pdf.fileName)
    } catch (cause) {
      setError(intl.formatMessage(message('form.previewError'), { reason: reason(cause) }))
    } finally {
      setBusy(false)
    }
  }

  function leave() {
    if (changed && !readOnly) setConfirm('leave')
    else onClose()
  }

  const title = !detail
    ? intl.formatMessage(message('form.title.new'))
    : detail.number
      ? intl.formatMessage(message(detail.kind === 'credit_note' ? 'form.title.credit_note' : 'form.title.invoice'), {
          number: detail.number,
        })
      : intl.formatMessage(message(creditDraft ? 'form.title.creditDraft' : 'form.title.draft'))

  const amounts = (line: LineDraft) => (live ? (preview.priced?.lines.get(line.key) ?? null) : line.server)
  const totals = live ? preview.priced : detail
  const currency = (live ? preview.priced?.currency : detail?.currency) ?? null
  /** What the questions about this document (post, mark) say it is about. */
  const facts: ConfirmDetail[] = [
    [intl.formatMessage(message('confirm.detail.document')), title],
    [intl.formatMessage(message('confirm.detail.date')), formatDate(draft.issueDate, format)],
    [intl.formatMessage(message('form.field.customer')), draft.customerLabel || names[draft.customerId]],
    [
      intl.formatMessage(message('confirm.detail.amount')),
      totals && currency ? <MoneyText amount={totals.gross} currency={currency} /> : null,
    ],
  ]
  const markedReason = intl.formatMessage(message('journal.reason.markedNoPost'))
  const status = posted ? 'posted' : marked ? 'marked' : 'draft'
  const statusText = intl.formatMessage(message(posted ? 'sales.status.posted' : marked ? 'journal.marked' : 'sales.status.draft'))
  const postOff = posted ? lockedReason : marked ? markedReason : null
  // A mark is set on the stored document, so unsaved changes would be lost with the reload after it.
  const markOff = posted
    ? intl.formatMessage(message('journal.reason.markDraftOnly'))
    : !detail || changed
      ? intl.formatMessage(message('structure.saveFirst'))
      : null
  const members = useMemberNames(detail?.createdBy != null)
  const responsible = detail?.createdBy ? members.get(detail.createdBy) : undefined
  const orderId = detail?.orderId ?? null

  const tabs: [Tab, string][] = [
    ['products', intl.formatMessage(message('form.tab.products'), { n: draft.lines.length })],
    ['extra', intl.formatMessage(message('form.tab.extra'))],
  ]

  // The credit note has its own keys while it is shown in this form's place.
  useDocumentKeys(
    form,
    panel === 'creditNote'
      ? {}
      : {
          postClose: postOff || busy ? undefined : () => ask('postClose'),
          save: () => {
            if (!readOnly && !busy) void onSave()
          },
          close: leave,
        },
  )

  if (panel === 'creditNote' && detail) {
    return <CreditNoteForm invoice={detail} keys={keys} onBack={() => setPanel(null)} onCreated={onOpen} />
  }

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={formatDate(draft.issueDate, format)}
        status={{ state: status, text: statusText }}
        unsaved={changed && !readOnly}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        <span className="document-primary">
          <FormButton
            text={intl.formatMessage(message('form.action.postClose'))}
            shortcut="postClose"
            primary
            offReason={postOff}
            busy={busy}
            onClick={() => ask('postClose')}
          />
          <FormButton
            text={intl.formatMessage(message('form.action.save'))}
            shortcut="save"
            offReason={readOnly ? lockedReason : null}
            busy={busy}
            onClick={() => void onSave()}
          />
        </span>
        <FormButton text={intl.formatMessage(message('journal.action.post'))} offReason={postOff} busy={busy} onClick={() => ask('post')} />
        <span className="journal-separator" aria-hidden="true" />
        <FormButton
          text={intl.formatMessage(message('form.action.print'))}
          offReason={posted ? null : intl.formatMessage(message('form.action.printFirst'))}
          busy={busy}
          onClick={() => void onPrint()}
        />
        {!posted && (
          <FormButton
            text={intl.formatMessage(message('form.action.preview'))}
            offReason={detail && !changed ? null : intl.formatMessage(message('form.action.previewSave'))}
            busy={busy}
            onClick={() => void onPreview()}
          />
        )}
        <FormButton
          text={intl.formatMessage(message(marked ? 'journal.action.unmark' : 'journal.action.markDeleted'))}
          offReason={markOff}
          busy={busy}
          onClick={() => (marked ? void onMark(false) : setConfirm('mark'))}
        />
        <span className="journal-toolbar-end">
          <CreateFromMenu
            offReason={
              !posted
                ? intl.formatMessage(message('form.action.printFirst'))
                : detail.kind === 'credit_note'
                  ? intl.formatMessage(message('form.basedOn.nothing'))
                  : null
            }
            items={[
              { id: 'payment', label: 'payment.title', onChoose: () => setPanel('payment') },
              { id: 'creditNote', label: 'form.basedOn.creditNote', onChoose: () => setPanel('creditNote') },
            ]}
          />
          {detail ? (
            <button type="button" className="journal-button" onClick={() => setPanel('structure')}>
              {intl.formatMessage(message('structure.title'))}
            </button>
          ) : (
            <SoonButton className="journal-button" reason={intl.formatMessage(message('structure.saveFirst'))}>
              {intl.formatMessage(message('structure.title'))}
            </SoonButton>
          )}
          {posted ? (
            <button type="button" className="journal-button" onClick={() => setPanel('movements')}>
              {intl.formatMessage(message('form.action.more'))}
            </button>
          ) : (
            <SoonButton className="journal-button" reason={intl.formatMessage(message('form.movements.draft'))}>
              {intl.formatMessage(message('form.action.more'))}
            </SoonButton>
          )}
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={leave} />
        </span>
      </div>

      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {confirm === 'openOrder' && orderId && (
        <LeaveDialog onLeave={() => onOpenOrder?.(orderId)} onStay={() => setConfirm(null)} />
      )}
      {confirm === 'mark' && <MarkConfirm details={facts} onConfirm={() => void onMark(true)} onCancel={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          details={facts}
          consequence="journal.post.confirm"
          onConfirm={() => void onPost(confirm === 'postClose')}
          onCancel={() => setConfirm(null)}
        />
      )}
      {error && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={error}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setError(null)}
        />
      )}
      {notice && (
        <p role="status" className="toast">
          {notice}
        </p>
      )}
      {readOnly && <LockedNotice>{lockedReason}</LockedNotice>}
      {/* The server compares the stored draft, so the warning waits while what is on screen differs from it. */}
      {detail && detail.kind === 'invoice' && detail.status === 'draft' && !changed && (
        <AvailabilityWarning invoiceId={detail.id} />
      )}
      {panel === 'payment' && detail && (
        <PaymentDialog
          invoiceId={detail.id}
          keys={keys}
          onClose={() => setPanel(null)}
          onPaid={() => {
            setPanel(null)
            setNotice(intl.formatMessage(message('payment.saved')))
          }}
        />
      )}
      {panel === 'structure' && detail && (
        <DocumentStructureDialog
          start={{ kind: detail.kind === 'credit_note' ? 'credit_note' : 'invoice', id: detail.id }}
          onClose={() => setPanel(null)}
        />
      )}
      {panel === 'movements' && detail && (
        <MovementsDialog
          sourceType={detail.kind === 'credit_note' ? 'sales.credit_note' : 'sales.invoice'}
          sourceId={detail.id}
          onClose={() => setPanel(null)}
        />
      )}

      {/* What is on its way replaces the draft when it is answered, so nothing is edited meanwhile. The tabs stay usable. */}
      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields">
          <label>
            {intl.formatMessage(message('form.field.number'))}
            <input type="text" readOnly value={detail?.number ?? missing} />
          </label>
          <label>
            {intl.formatMessage(message('form.field.customer'))}
            <ReferenceSelect
              entity="customer"
              ariaLabel={intl.formatMessage(message('form.field.customer'))}
              value={draft.customerId}
              label={draft.customerLabel || names[draft.customerId] || ''}
              disabled={readOnly}
              onChange={(customerId, customerLabel) => edit({ customerId, customerLabel })}
            />
          </label>
          <label>
            {intl.formatMessage(message('form.field.issueDate'))}
            <input type="date" value={draft.issueDate} disabled={readOnly} onChange={(event) => edit({ issueDate: event.target.value })} />
          </label>
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={draft.warehouseId}
              label={warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ?? ''}
              disabled={readOnly}
              onChange={(warehouseId, name) => {
                // One created in the selection window is not in the list loaded with the form.
                if (warehouseId) {
                  setWarehouses((list) => (list.some((w) => w.id === warehouseId) ? list : [...list, { id: warehouseId, name }]))
                }
                edit({ warehouseId })
              }}
            />
          </label>
          <label>
            {intl.formatMessage(message('form.field.saleDate'))}
            <input type="date" value={draft.saleDate} disabled={readOnly} onChange={(event) => edit({ saleDate: event.target.value })} />
          </label>
          {orderId && onOpenOrder && (
            <div>
              <span>{intl.formatMessage(message('form.field.order'))}</span>
              <button
                type="button"
                className="journal-button"
                onClick={() => (changed && !readOnly ? setConfirm('openOrder') : onOpenOrder(orderId))}
              >
                {intl.formatMessage(message('form.order.open'))}
              </button>
            </div>
          )}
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
      </fieldset>

      <div role="tablist" className="document-tabs" aria-label={intl.formatMessage(message('form.tabs'))} onKeyDown={(event) => moveFocus(event, 'horizontal')}>
        {tabs.map(([id, text]) => (
          <button
            key={id}
            type="button"
            role="tab"
            id={`${tabIds}tab-${id}`}
            aria-selected={tab === id}
            aria-controls={`${tabIds}panel-${id}`}
            tabIndex={tab === id ? 0 : -1}
            onClick={() => setTab(id)}
          >
            {text}
          </button>
        ))}
      </div>

      <fieldset className="form-body" disabled={busy}>
        {tab === 'products' && (
          <div role="tabpanel" id={`${tabIds}panel-products`} aria-labelledby={`${tabIds}tab-products`}>
            <DocumentLines
              lines={draft.lines}
              amounts={amounts}
              totals={totals}
              currency={currency}
              readOnly={readOnly}
              onChange={(lines) => edit({ lines })}
            />
          </div>
        )}

        {tab === 'extra' && (
          <div role="tabpanel" id={`${tabIds}panel-extra`} aria-labelledby={`${tabIds}tab-extra`} className="document-fields">
            <label>
              {intl.formatMessage(message('form.field.dueDate'))}
              <input type="date" value={draft.dueDate} disabled={readOnly} onChange={(event) => edit({ dueDate: event.target.value })} />
            </label>
            <label>
              {intl.formatMessage(message('form.field.exemptionBasis'))}
              <input
                type="text"
                value={draft.exemptionBasis}
                disabled={readOnly}
                onChange={(event) => edit({ exemptionBasis: event.target.value })}
              />
            </label>
          </div>
        )}
      </fieldset>

      <div className="document-foot">
        {/* A credit note has no comment. */}
        {detail?.kind !== 'credit_note' && (
          <fieldset className="form-body" disabled={busy}>
            <CommentField value={draft.comment} disabled={readOnly} onChange={(comment) => edit({ comment })} />
          </fieldset>
        )}
        <DocumentTotals totals={totals} currency={currency} vatPercent={sharedPercent(draft.lines, amounts)} />
      </div>
      {preview.failure && (
        <p role="status" className="muted">
          {intl.formatMessage(message('form.preview.failed'), { reason: preview.failure })}
        </p>
      )}
    </section>
  )
}
