import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { withTrace } from './withTrace'
import { ProductName } from '../catalog/ProductName'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { PendingField } from '../documents/PendingField'
import { useAsked } from '../documents/useAsked'
import { PostConfirm } from '../journal/PostConfirm'
import { CountUnpostedAsk, CountUnpostedBox } from './CountUnposted'
import { useUnpostedCheck } from './useUnpostedCheck'
import { usePhone } from '../components/usePhone'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import { createCount, getCount, postCount, reloadCount, setCountLines, type Count, type CountLineInput } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { LineCode, QuantityEntry } from './LineProduct'
import { useWarehouses } from './useWarehouses'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse } from '../auth/session'

type Props = {
  /** The stored count to open; null starts a new one. */
  id: string | null
  onClose: () => void
  /** The member may not write stock: a draft is shown, not edited. */
  viewOnly?: boolean
  /** Opens a record of another screen in its own window. */
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}

type LineDraft = {
  key: string
  productId: string
  productLabel: string
  countedQuantity: string
  /** Said by the product's picker; a stored line's are read from the product. */
  unit?: string
  code?: string
}
type Draft = { warehouseId: string; lines: LineDraft[] }
type Confirm = 'leave' | 'post' | 'postClose' | null

// A new line has no quantity: a count of 1 nobody typed would adjust stock.
const blankLine = (): LineDraft => ({ key: newLineKey(), productId: '', productLabel: '', countedQuantity: '' })

/** `ownShop` is the warehouse a new count starts with, for a member limited to one. */
function draftOf(count: Count | null, ownShop = ''): Draft {
  if (!count) return { warehouseId: ownShop, lines: [blankLine()] }
  return {
    warehouseId: count.warehouseId,
    lines: count.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      productLabel: '',
      countedQuantity: trimZeros(line.countedQuantity),
    })),
  }
}

const inputOf = (lines: LineDraft[]): CountLineInput[] =>
  lines.map((line) => ({
    productId: line.productId,
    countedQuantity: normalizeDecimal(line.countedQuantity.trim()),
  }))

const snapshot = (draft: Draft) => JSON.stringify([draft.warehouseId, inputOf(draft.lines)])

/** Loads the count, then hands it to the editor; a new count needs no load. */
export function CountForm({ id, onClose, viewOnly = false, openItem }: Props) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [loaded, setLoaded] = useState<Count | null>(null)
  const [failed, setFailed] = useState<{ reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!id) return
    const abort = new AbortController()
    getCount(id, abort.signal).then(
      (count) => !abort.signal.aborted && setLoaded(count),
      (cause: unknown) => !abort.signal.aborted && setFailed({ reason: reason(cause).text, cause }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the count.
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
  return <CountEditor initial={loaded} onClose={onClose} viewOnly={viewOnly} openItem={openItem} />
}

type Fault = { id: string; name: string } | { id: string; line: number }

type EditorProps = { initial: Count | null; onClose: () => void; viewOnly: boolean; openItem: Props['openItem'] }

function CountEditor({ initial, onClose, viewOnly, openItem }: EditorProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const warehouses = useWarehouses()
  // The last choice, by name: one created in the selection window is not in the list loaded with the form.
  const [picked, setPicked] = useState<{ id: string; name: string } | null>(null)
  const form = useRef<HTMLElement>(null)

  const [count, setCount] = useState<Count | null>(initial)
  const { user } = useAuth()
  const ownShop = onlyWarehouse(user)
  const [draft, setDraft] = useState<Draft>(() => draftOf(initial, ownShop))
  const [saved, setSaved] = useState(() => snapshot(draftOf(initial, ownShop)))
  // One key per create attempt of the same body: a retry after a lost answer replays that draft, an edited body is new.
  const [keys] = useState(() => new ActionKeys())
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  // The products the last refused post named: their stock moved after they were counted.
  const [moved, setMoved] = useState<string[]>([])

  const posted = count?.status === 'posted'
  // Nothing on screen can be changed: the count is posted, or the member may not write stock (GH #980).
  const readOnly = posted || viewOnly
  const warehouseName =
    picked?.id === draft.warehouseId
      ? picked.name
      : (warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ?? '')
  const changed = snapshot(draft) !== saved
  useUnsavedChanges(changed && !readOnly)
  // Who counted is chosen until the count is posted (ERPCO-548).
  const employee = useEmployeeChoice(!readOnly)
  const phone = usePhone()

  // A count carries no product names, so they are looked up; a read-only one shows each code and unit too.
  const [attempt, setAttempt] = useState(0)
  const [failedAttempt, setFailedAttempt] = useState<number | null>(null)
  const products = useRecordSummaries(
    'product',
    draft.lines.filter((line) => line.productId && (readOnly || !line.productLabel)).map((line) => line.productId),
    attempt,
    setFailedAttempt,
  )
  // A line of a reopened count has no name or unit until its product is read: the question before posting waits (GH #990).
  const unread = draft.lines.some((line) => line.productId && !line.productLabel && !products[line.productId])
  const nameOf = (line: LineDraft) => line.productLabel || products[line.productId]?.name || ''
  const codeOf = (line: LineDraft) => line.code ?? products[line.productId]?.code ?? null
  const unitOf = (line: LineDraft) => line.unit ?? products[line.productId]?.unit ?? null
  const stored = (productId: string) => count?.lines.find((line) => line.productId === productId)
  const shown = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const counted = (quantity: string, productId: string) =>
    quantityText(intl, format, quantity, products[productId]?.unit ?? null)
  const missing = intl.formatMessage(message('sales.missing'))
  // Decision 148: whoever can post this count is told what is not posted yet and holds its goods.
  const unposted = useUnpostedCheck(draft.warehouseId, draft.lines.map((line) => line.productId), !readOnly)
  const onOpenDocument =
    openItem && can(user, 'sales.read')
      ? (kind: 'invoice' | 'credit_note', documentId: string) =>
          openItem('sales', kind === 'credit_note' ? 'sales.returns' : 'sales.documents', documentId)
      : undefined

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setConfirm(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    edit({ lines: draft.lines.map((line) => (line.key === key ? { ...line, ...patch } : line)) })

  /** "Product (line 2)": what a line's field is called, on screen readers and in the list of what is missing. */
  const atLine = (key: 'form.line.product' | 'count.counted' | 'count.recounted', line: number) =>
    intl.formatMessage(message('form.required.line'), { field: intl.formatMessage(message(key)), line })

  /** The lines as the question before posting shows them: how many, and what was counted of each. */
  const postedLines = () => ({
    counted: true,
    lines: inputOf(draft.lines).map((line, index) => {
      const typed = draft.lines[index]
      return { key: typed.key, name: nameOf(typed), code: codeOf(typed), unit: unitOf(typed), quantity: line.countedQuantity }
    }),
  })

  /** What stops the save as the draft stands now: a field left empty, or a counted quantity that will not do. */
  function faults(): Fault[] {
    const found: Fault[] = []
    const gap = (id: string, name: string) => found.push({ id, name })
    if (!draft.warehouseId) gap('warehouse', intl.formatMessage(message('form.field.warehouse')))
    if (draft.lines.length === 0) gap('lines', intl.formatMessage(message('form.required.lines')))
    draft.lines.forEach((line, index) => {
      const quantity = normalizeDecimal(line.countedQuantity.trim())
      if (!line.productId) gap(`product:${line.key}`, atLine('form.line.product', index + 1))
      if (!quantity) gap(`counted:${line.key}`, atLine('count.counted', index + 1))
      // The column keeps four decimals; a fifth would be rounded away without a word.
      else if (!/^\d+(\.\d{1,4})?$/.test(quantity)) found.push({ id: `badCounted:${line.key}`, line: index + 1 })
    })
    return found
  }

  const wrong = useAsked(faults())
  const gaps = wrong.left.flatMap((fault) => ('name' in fault ? [fault.name] : []))
  const invalid = wrong.left.flatMap((fault) => ('line' in fault ? [fault.line] : []))
  const lacking = [
    gaps.length > 0 && intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }),
    invalid.length > 0 && intl.formatMessage(message('count.quantity.invalid'), { lines: invalid.join(', ') }),
  ]
    .filter(Boolean)
    .join('. ')
  const alert = error ?? (lacking ? { text: lacking } : null)
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  /** Names what is wrong before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    if (wrong.ask()) return true
    showRefusal()
    setNotice(null)
    return false
  }

  /**
   * Creates the count or replaces its lines. The answer orders lines by product, so the order on screen is kept.
   * `recounted` names the one product the person says they counted again, for this save only.
   */
  async function save(recounted?: string): Promise<Count> {
    const lines = inputOf(draft.lines)
    const sent = lines.map((line) => (line.productId === recounted ? { ...line, recounted: true } : line))
    const next = count
      ? await setCountLines(count.id, sent, count.version)
      : await keys.run(JSON.stringify({ warehouseId: draft.warehouseId, lines }), (idempotencyKey) =>
          createCount(draft.warehouseId, lines, idempotencyKey),
        )
    const fresh = draftOf(next)
    const position = (productId: string) => draft.lines.findIndex((line) => line.productId === productId)
    fresh.lines.sort((a, b) => position(a.productId) - position(b.productId))
    fresh.lines = fresh.lines.map((line) => {
      const typed = draft.lines.find((candidate) => candidate.productId === line.productId)
      return { ...line, productLabel: typed?.productLabel ?? '', unit: typed?.unit, code: typed?.code }
    })
    setCount(next)
    setDraft(fresh)
    setSaved(snapshot(fresh))
    return next
  }

  async function onSave(recounted?: string) {
    setConfirm(null)
    setError(null)
    if (!complete()) return
    setBusy(true)
    try {
      await save(recounted)
      if (recounted) setMoved((current) => current.filter((productId) => productId !== recounted))
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => saveFailure(intl, said)))
    } finally {
      setBusy(false)
    }
  }

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if (!complete()) return
    // The question speaks of what is unposted now, not of what was when the lines were typed.
    unposted.again()
    setConfirm(action)
  }

  async function onPost(close: boolean) {
    setConfirm(null)
    setError(null)
    setNotice(null)
    setBusy(true)
    let target: Count
    try {
      // Posting cannot be undone, so what is on screen is saved first; a count changed elsewhere since it was opened is
      // refused by its version.
      target = await save()
    } catch (cause) {
      setError(withTrace(inSentence(reason(cause), (said) => saveFailure(intl, said)), cause))
      setBusy(false)
      return
    }
    try {
      const answer = await postCount(target.id, target.version, employee.employeeId)
      // The parent may keep this form on screen after closing it; nothing may stay busy either way.
      if (!close) setCount(answer)
      setBusy(false)
      if (close) onClose()
      return
    } catch (cause) {
      if (employee.refused(cause)) {
        setBusy(false)
        return
      }
      // An answer under 500 says nothing was posted; no answer, or a server fault, leaves the outcome unknown.
      const answered =
        cause instanceof ForbiddenError || (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
      if (cause instanceof ProblemError && cause.moved) setMoved(cause.moved)
      // Posting a count has no idempotency key, so a lost answer is settled by looking, never by guessing: a count the
      // server already posted (also the refusal `inventory.count_posted` of a retry) becomes read-only, not "not posted".
      const alreadyPosted = cause instanceof ProblemError && cause.code === 'inventory.count_posted'
      if (!answered || alreadyPosted) {
        const now = await reloadCount(target.id).catch(() => null)
        if (now?.status === 'posted') {
          setCount(now)
          setBusy(false)
          if (close) onClose()
          return
        }
      }
      const journal = intl.formatMessage(message('nav.item.stocktaking'))
      // A shortage counts in the unit of the line that is short.
      const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
      const short = draft.lines.find((line) => line.productId === lacked)
      const failed = inSentence(reason(cause, short && unitOf(short)), (said) =>
        intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), { reason: said, journal }),
      )
      setError(withTrace(failed, cause))
    }
    setBusy(false)
  }

  const name = intl.formatMessage(message(count ? 'nav.item.stocktaking' : 'count.title.new'))
  const title = count?.number ? `${name} ${count.number}` : name
  const documentDate = count?.documentDate ? formatDate(count.documentDate, format) : null
  const warehouseFixed = intl.formatMessage(message('count.warehouseFixed'))
  // A new count can only be started in an active warehouse; a stored one shows its own, whatever its state.

  const leave = () => (changed && !readOnly ? setConfirm('leave') : onClose())
  const status = posted ? ('posted' as const) : ('draft' as const)

  useDocumentKeys(form, {
    postClose: readOnly || busy ? undefined : () => ask('postClose'),
    save: () => {
      if (!readOnly && !busy) void onSave()
    },
    close: leave,
  })

  const table = useLineTable({
    keys: draft.lines.map((line) => line.key),
    readOnly,
    onAdd: () => edit({ lines: [...draft.lines, blankLine()] }),
    onRemove: (key) => edit({ lines: draft.lines.filter((line) => line.key !== key) }),
  })
  const current = draft.lines.find((line) => line.key === table.current)

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={documentDate}
        status={{ state: status, text: intl.formatMessage(message(posted ? 'sales.status.posted' : 'sales.status.draft')) }}
        unsaved={changed && !readOnly}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A posted count cannot be changed or posted again, and a member without the right can do neither: no buttons. */}
        {!readOnly && (
          <>
            <span className="document-primary">
              {phone && <EmployeeBar choice={employee} warehouseId={draft.warehouseId} />}
              <FormButton
                text={intl.formatMessage(message('form.action.postClose'))}
                shortcut="postClose"
                primary
                busy={busy}
                onClick={() => ask('postClose')}
              />
              <FormButton text={intl.formatMessage(message('form.action.save'))} shortcut="save" busy={busy} onClick={() => void onSave()} />
            </span>
            <FormButton text={intl.formatMessage(message('journal.action.post'))} busy={busy} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? intl.formatMessage(message('posting.progress')) : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={leave} />
        </span>
      </div>

      {!readOnly && <EmployeeDialogs choice={employee} warehouseId={draft.warehouseId} place={warehouseName || undefined} />}
      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          notice={<CountUnpostedAsk check={unposted} />}
          waiting={unposted.on && unposted.fresh === undefined}
          title="count.post.title"
          details={[
            [intl.formatMessage(message('confirm.detail.document')), title],
            [
              intl.formatMessage(message('form.field.warehouse')),
              warehouseName,
            ],
            [intl.formatMessage(message('employee.label')), employee.name],
          ]}
          lines={postedLines()}
          pending={unread ? { failed: failedAttempt === attempt, onRetry: () => setAttempt(attempt + 1) } : undefined}
          consequence="count.post.confirm"
          onCancel={() => setConfirm(null)}
          onConfirm={() => void onPost(confirm === 'postClose')}
        />
      )}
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
      {posted ? (
        <LockedNotice>{intl.formatMessage(message('count.readonly'))}</LockedNotice>
      ) : (
        <p className="muted">{intl.formatMessage(message('count.expectedPending'))}</p>
      )}

      {/* Locked while a request is out: its answer replaces the draft, so anything typed meanwhile would be lost. */}
      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields">
          {count?.number ? (
            <label>
              {intl.formatMessage(message('journal.column.number'))}
              <input type="text" readOnly value={count.number} />
            </label>
          ) : (
            !posted && <PendingField label={intl.formatMessage(message('journal.column.number'))} />
          )}
          {documentDate ? (
            <label>
              {intl.formatMessage(message('journal.column.date'))}
              <input type="text" readOnly value={documentDate} />
            </label>
          ) : (
            !posted && <PendingField label={intl.formatMessage(message('journal.column.date'))} />
          )}
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={draft.warehouseId}
              label={warehouseName}
              disabled={count !== null}
              activeOnly
              inputProps={{
                title: count ? warehouseFixed : undefined,
                placeholder: intl.formatMessage(message('form.select.warehouse')),
              }}
              onChange={(warehouseId, name) => {
                setPicked({ id: warehouseId, name })
                edit({ warehouseId })
              }}
            />
          </label>
          {!phone && !readOnly && <EmployeeSelect choice={employee} warehouseId={draft.warehouseId} />}
          {posted && count?.employeeName && (
            <label>
              {intl.formatMessage(message('employee.label'))}
              <input type="text" readOnly value={count.employeeName} />
            </label>
          )}
        </div>

        <CountUnpostedBox
          check={unposted}
          counted={draft.lines.map((line) => ({ id: line.productId, name: nameOf(line), unit: unitOf(line) }))}
          onOpen={onOpenDocument}
        />

        <div className="line-panel">
          <LineToolbar
            table={table}
            removeName={intl.formatMessage(message('form.line.remove'), {
              product: (current && nameOf(current)) || intl.formatMessage(message('form.line.noProduct')),
            })}
          />
        <table className="document-lines" data-cards {...table.tableProps}>
          <thead>
            <tr>
              <th>{intl.formatMessage(message('form.line.no'))}</th>
              <th>{intl.formatMessage(message('form.line.product'))}</th>
              {posted && <th className="amount">{intl.formatMessage(message('count.expected'))}</th>}
              <th className="amount">{intl.formatMessage(message('count.counted'))}</th>
              {posted && <th className="amount">{intl.formatMessage(message('count.difference'))}</th>}
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((line, index) => {
              const booked = stored(line.productId)
              const n = index + 1
              const stale = !readOnly && moved.includes(line.productId)
              return (
                <tr key={line.key} {...table.rowProps(line.key)} data-refused={stale ? 'quantity' : undefined}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-label={intl.formatMessage(message('form.line.product'))}>
                    {readOnly ? (
                      <ProductName product={products[line.productId] ?? { name: line.productLabel, code: null, unit: null }} />
                    ) : (
                      <>
                        <ReferenceSelect
                          entity="product"
                          forLine
                          ariaLabel={atLine('form.line.product', n)}
                          value={line.productId}
                          label={nameOf(line)}
                          onChange={(productId, productLabel, row) =>
                            editLine(line.key, { productId, productLabel, unit: row?.unitCode, code: row?.code })
                          }
                        />
                        <LineCode code={codeOf(line)} />
                      </>
                    )}
                  </td>
                  {posted && (
                    <td className="amount" data-label={intl.formatMessage(message('count.expected'))}>{booked?.expectedQuantity != null ? counted(booked.expectedQuantity, line.productId) : missing}</td>
                  )}
                  <td className="amount" data-label={intl.formatMessage(message('count.counted'))}>
                    {readOnly ? (
                      counted(line.countedQuantity, line.productId)
                    ) : (
                      <>
                        <QuantityEntry unit={unitOf(line)}>
                          {(unitId) => (
                            <DecimalInput
                              label={atLine('count.counted', n)}
                              describedBy={unitId}
                              invalid={stale}
                              value={line.countedQuantity}
                              show={shown}
                              onChange={(countedQuantity) => editLine(line.key, { countedQuantity })}
                            />
                          )}
                        </QuantityEntry>
                        {stale && (
                          <button
                            type="button"
                            className="journal-button"
                            aria-label={atLine('count.recounted', n)}
                            onClick={() => void onSave(line.productId)}
                          >
                            {intl.formatMessage(message('count.recounted'))}
                          </button>
                        )}
                      </>
                    )}
                  </td>
                  {posted && (
                    <td className="amount" data-label={intl.formatMessage(message('count.difference'))}>
                      {booked?.difference != null ? counted(booked.difference, line.productId) : missing}
                    </td>
                  )}
                </tr>
              )
            })}
          </tbody>
        </table>
        </div>
      </fieldset>
    </section>
  )
}
