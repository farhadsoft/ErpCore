import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { traceIdOfCause } from '../auth/problem'
import { LeaveDialog } from '../components/LeaveDialog'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { PostConfirm } from '../journal/PostConfirm'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordNames } from '../metadata/useRecordNames'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import { createCount, getCount, postCount, reloadCount, setCountLines, type Count, type CountLineInput } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouses } from './useWarehouses'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'

type Props = {
  /** The stored count to open; null starts a new one. */
  id: string | null
  onClose: () => void
}

type LineDraft = { key: string; productId: string; productLabel: string; countedQuantity: string }
type Draft = { warehouseId: string; lines: LineDraft[] }
type Confirm = 'leave' | 'post' | 'postClose' | null

// A new line has no quantity: a count of 1 nobody typed would adjust stock.
const blankLine = (): LineDraft => ({ key: newLineKey(), productId: '', productLabel: '', countedQuantity: '' })

function draftOf(count: Count | null): Draft {
  if (!count) return { warehouseId: '', lines: [blankLine()] }
  return {
    warehouseId: count.warehouseId,
    lines: count.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      productLabel: '',
      countedQuantity: line.countedQuantity,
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
export function CountForm({ id, onClose }: Props) {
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
      (cause: unknown) => !abort.signal.aborted && setFailed({ reason: reason(cause), cause }),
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
  return <CountEditor initial={loaded} onClose={onClose} />
}

function CountEditor({ initial, onClose }: { initial: Count | null; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const warehouses = useWarehouses()
  // The last choice, by name: one created in the selection window is not in the list loaded with the form.
  const [picked, setPicked] = useState<{ id: string; name: string } | null>(null)
  const form = useRef<HTMLElement>(null)

  const [count, setCount] = useState<Count | null>(initial)
  const [draft, setDraft] = useState<Draft>(() => draftOf(initial))
  const [saved, setSaved] = useState(() => snapshot(draftOf(initial)))
  // One key per create attempt of the same body: a retry after a lost answer replays that draft, an edited body is new.
  const [keys] = useState(() => new ActionKeys())
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // The trace id of a failed answer: the reference to quote to support.
  const [reference, setReference] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  const readOnly = count?.status === 'posted'
  const warehouseName =
    picked?.id === draft.warehouseId
      ? picked.name
      : (warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ?? '')
  const changed = snapshot(draft) !== saved
  useUnsavedChanges(changed && !readOnly)

  // A count carries no product names, so they are looked up.
  const names = useRecordNames(
    'product',
    draft.lines.filter((line) => line.productId && !line.productLabel).map((line) => line.productId),
  )
  const nameOf = (line: LineDraft) => line.productLabel || names[line.productId] || ''
  const stored = (productId: string) => count?.lines.find((line) => line.productId === productId)
  const shown = (quantity: string) => formatQuantity(quantity, format)
  const missing = intl.formatMessage(message('sales.missing'))

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setConfirm(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    edit({ lines: draft.lines.map((line) => (line.key === key ? { ...line, ...patch } : line)) })

  /** "Product (line 2)": what a line's field is called, on screen readers and in the list of what is missing. */
  const atLine = (key: 'form.line.product' | 'count.counted', line: number) =>
    intl.formatMessage(message('form.required.line'), { field: intl.formatMessage(message(key)), line })

  /** Names what is wrong before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    const gaps: string[] = []
    const invalid: number[] = []
    if (!draft.warehouseId) gaps.push(intl.formatMessage(message('form.field.warehouse')))
    if (draft.lines.length === 0) gaps.push(intl.formatMessage(message('form.required.lines')))
    draft.lines.forEach((line, index) => {
      const quantity = normalizeDecimal(line.countedQuantity.trim())
      if (!line.productId) gaps.push(atLine('form.line.product', index + 1))
      if (!quantity) gaps.push(atLine('count.counted', index + 1))
      // The column keeps four decimals; a fifth would be rounded away without a word.
      else if (!/^\d+(\.\d{1,4})?$/.test(quantity)) invalid.push(index + 1)
    })
    if (gaps.length === 0 && invalid.length === 0) return true
    const parts = [
      gaps.length > 0 && intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }),
      invalid.length > 0 && intl.formatMessage(message('count.quantity.invalid'), { lines: invalid.join(', ') }),
    ]
    setNotice(null)
    setError(parts.filter(Boolean).join('. '))
    return false
  }

  /** Creates the count or replaces its lines. The answer orders lines by product, so the order on screen is kept. */
  async function save(): Promise<Count> {
    const lines = inputOf(draft.lines)
    const next = count
      ? await setCountLines(count.id, lines)
      : await keys.run(JSON.stringify({ warehouseId: draft.warehouseId, lines }), (idempotencyKey) =>
          createCount(draft.warehouseId, lines, idempotencyKey),
        )
    const fresh = draftOf(next)
    const position = (productId: string) => draft.lines.findIndex((line) => line.productId === productId)
    fresh.lines.sort((a, b) => position(a.productId) - position(b.productId))
    fresh.lines = fresh.lines.map((line) => ({
      ...line,
      productLabel: draft.lines.find((typed) => typed.productId === line.productId)?.productLabel ?? '',
    }))
    setCount(next)
    setDraft(fresh)
    setSaved(snapshot(fresh))
    return next
  }

  async function onSave() {
    setConfirm(null)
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

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if (!complete()) return
    setConfirm(action)
  }

  async function onPost(close: boolean) {
    setConfirm(null)
    setError(null)
    setReference(null)
    setNotice(null)
    setBusy(true)
    let target: Count
    try {
      // A count carries no version: its stored lines may have changed since it was opened, and posting cannot be
      // undone. Saving first posts what is on screen.
      target = await save()
    } catch (cause) {
      setError(saveFailure(intl, reason(cause)))
      setReference(traceIdOfCause(cause) ?? null)
      setBusy(false)
      return
    }
    try {
      const posted = await postCount(target.id)
      // The parent may keep this form on screen after closing it; nothing may stay busy either way.
      if (!close) setCount(posted)
      setBusy(false)
      if (close) onClose()
      return
    } catch (cause) {
      // An answer under 500 says nothing was posted; no answer, or a server fault, leaves the outcome unknown.
      const answered =
        cause instanceof ForbiddenError || (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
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
      setError(intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), { reason: reason(cause) }))
      setReference(traceIdOfCause(cause) ?? null)
    }
    setBusy(false)
  }

  const title = intl.formatMessage(message(count ? 'nav.item.stocktaking' : 'count.title.new'))
  const warehouseFixed = intl.formatMessage(message('count.warehouseFixed'))
  // A new count can only be started in an active warehouse; a stored one shows its own, whatever its state.

  const leave = () => (changed && !readOnly ? setConfirm('leave') : onClose())
  const status = readOnly ? ('posted' as const) : ('draft' as const)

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
        status={{ state: status, text: intl.formatMessage(message(readOnly ? 'sales.status.posted' : 'sales.status.draft')) }}
        unsaved={changed && !readOnly}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A posted count cannot be changed or posted again: its posting buttons are gone. */}
        {!readOnly && (
          <>
            <span className="document-primary">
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

      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          title="count.post.title"
          details={[
            [intl.formatMessage(message('confirm.detail.document')), title],
            [
              intl.formatMessage(message('form.field.warehouse')),
              warehouseName,
            ],
          ]}
          consequence="count.post.confirm"
          onCancel={() => setConfirm(null)}
          onConfirm={() => void onPost(confirm === 'postClose')}
        />
      )}
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {error && reference && <p className="muted">{intl.formatMessage(message('state.details.reference'), { id: reference })}</p>}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}
      {readOnly ? (
        <LockedNotice>{intl.formatMessage(message('count.readonly'))}</LockedNotice>
      ) : (
        <p className="muted">{intl.formatMessage(message('count.expectedPending'))}</p>
      )}

      {/* Locked while a request is out: its answer replaces the draft, so anything typed meanwhile would be lost. */}
      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields">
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
        </div>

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
              {readOnly && <th className="amount">{intl.formatMessage(message('count.expected'))}</th>}
              <th className="amount">{intl.formatMessage(message('count.counted'))}</th>
              {readOnly && <th className="amount">{intl.formatMessage(message('count.difference'))}</th>}
            </tr>
          </thead>
          <tbody>
            {draft.lines.map((line, index) => {
              const posted = stored(line.productId)
              const n = index + 1
              return (
                <tr key={line.key} {...table.rowProps(line.key)}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-label={intl.formatMessage(message('form.line.product'))}>
                    {readOnly ? (
                      nameOf(line) || missing
                    ) : (
                      <ReferenceSelect
                        entity="product"
                        ariaLabel={atLine('form.line.product', n)}
                        value={line.productId}
                        label={nameOf(line)}
                        onChange={(productId, productLabel) => editLine(line.key, { productId, productLabel })}
                      />
                    )}
                  </td>
                  {readOnly && (
                    <td className="amount" data-label={intl.formatMessage(message('count.expected'))}>{posted?.expectedQuantity != null ? shown(posted.expectedQuantity) : missing}</td>
                  )}
                  <td className="amount" data-label={intl.formatMessage(message('count.counted'))}>
                    {readOnly ? (
                      shown(line.countedQuantity)
                    ) : (
                      <DecimalInput
                        label={atLine('count.counted', n)}
                        value={line.countedQuantity}
                        show={shown}
                        onChange={(countedQuantity) => editLine(line.key, { countedQuantity })}
                      />
                    )}
                  </td>
                  {readOnly && (
                    <td className="amount" data-label={intl.formatMessage(message('count.difference'))}>
                      {posted?.difference != null ? shown(posted.difference) : missing}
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
