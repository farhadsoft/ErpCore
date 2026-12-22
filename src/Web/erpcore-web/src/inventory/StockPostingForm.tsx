import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { traceIdOfCause } from '../auth/problem'
import { SoonButton } from '../components/Soon'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { PostConfirm } from '../journal/PostConfirm'
import { message, type MessageKey } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import { postStock, type PostingInput, type PostingKind } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { Banner } from '../components/states'

type LineDraft = { key: string; productId: string; productLabel: string; quantity: string; unitCost: string }
type Choice = { id: string; label: string }

const NONE: Choice = { id: '', label: '' }

// A service has no stock: the server refuses it with `inventory.product_not_stocked`.
const STOCKED = { field: 'kind', value: 'goods' }

const blankLine = (): LineDraft => ({ key: newLineKey(), productId: '', productLabel: '', quantity: '', unitCost: '' })

// The columns keep four decimals; a fifth would be rounded away without a word.
const DECIMAL = /^\d{1,14}(\.\d{1,4})?$/

const TITLES: Record<PostingKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
}

/**
 * Mədaxil, Məxaric and Yerdəyişmə. The API posts at once, keeps no draft and gives no number, so this
 * is one form per document: fill it, confirm, post. "New" starts the next one from scratch; "Close" and "Post and
 * close" take the document's window away (there is no journal of these documents to return to yet, GH #772).
 */
export function StockPostingForm({ kind, onClose }: { kind: PostingKind; onClose: () => void }) {
  const [document, setDocument] = useState(0)
  return <PostingEditor key={document} kind={kind} onNew={() => setDocument((n) => n + 1)} onClose={onClose} />
}

function PostingEditor({ kind, onNew, onClose }: { kind: PostingKind; onNew: () => void; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()

  const [warehouse, setWarehouse] = useState(NONE)
  const [target, setTarget] = useState(NONE)
  const [lines, setLines] = useState<LineDraft[]>(() => [blankLine()])
  const [confirming, setConfirming] = useState<'post' | 'postClose' | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // The trace id of a failed answer: the reference to quote to support.
  const [reference, setReference] = useState<string | null>(null)
  // A refusal for lack of stock is a banner: nothing was posted, and the figures are in its sentence.
  const [short, setShort] = useState(false)
  // `posted`: recorded now; `recorded`: the server says it already was; `forbidden`: this user may not post. Each ends the form.
  const [end, setEnd] = useState<'posted' | 'recorded' | 'forbidden' | null>(null)
  // One source key for the life of the document: the server records it once, whatever is retried.
  const [sourceKey] = useState(() => `web:${kind}:${crypto.randomUUID()}`)
  const [keys] = useState(() => new ActionKeys())
  // `busy` only shows on the next render; a second click on the confirm button can arrive before it.
  const sending = useRef(false)
  // "Post and close" was confirmed: the window goes once the post is recorded, and stays to show any other answer.
  const closing = useRef(false)
  const form = useRef<HTMLElement>(null)

  const receipt = kind === 'receipt'
  const transfer = kind === 'transfer'
  const filled =
    warehouse.id !== '' ||
    target.id !== '' ||
    lines.some((line) => line.productId || line.quantity.trim() || line.unitCost.trim())
  useUnsavedChanges(filled && end === null)

  const shown = (value: string) => formatQuantity(value, format)
  const text = (key: MessageKey) => intl.formatMessage(message(key))

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))

  /** "Product (line 2)": what a line's field is called, on screen readers and in the list of what is missing. */
  const atLine = (key: MessageKey, line: number) =>
    intl.formatMessage(message('form.required.line'), { field: text(key), line })

  const input = (): PostingInput => ({
    warehouseId: warehouse.id,
    targetWarehouseId: transfer ? target.id : null,
    lines: lines.map((line) => ({
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()),
      unitCost: receipt ? normalizeDecimal(line.unitCost.trim()) : null,
    })),
    sourceKey,
  })

  /** Names what is wrong before anything is asked or sent; true when the document can be posted. */
  function complete(): boolean {
    const gaps: string[] = []
    const quantities: number[] = []
    const costs: number[] = []
    if (!warehouse.id) gaps.push(text(transfer ? 'posting.from' : 'form.field.warehouse'))
    if (transfer && !target.id) gaps.push(text('posting.to'))
    if (lines.length === 0) gaps.push(text('form.required.lines'))
    input().lines.forEach((line, index) => {
      const n = index + 1
      if (!line.productId) gaps.push(atLine('form.line.product', n))
      if (!line.quantity) gaps.push(atLine('posting.quantity', n))
      else if (!DECIMAL.test(line.quantity) || !/[1-9]/.test(line.quantity)) quantities.push(n)
      if (!receipt) return
      if (!line.unitCost) gaps.push(atLine('posting.unitCost', n))
      else if (!DECIMAL.test(line.unitCost)) costs.push(n)
    })
    const problems = [
      gaps.length > 0 && intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }),
      transfer && target.id !== '' && target.id === warehouse.id && text('posting.sameWarehouse'),
      quantities.length > 0 && intl.formatMessage(message('posting.quantity.invalid'), { lines: quantities.join(', ') }),
      costs.length > 0 && intl.formatMessage(message('posting.unitCost.invalid'), { lines: costs.join(', ') }),
    ].filter(Boolean)
    setError(problems.length > 0 ? problems.join('. ') : null)
    return problems.length === 0
  }

  /** Asks before posting; an incomplete document is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    if (complete()) setConfirming(action)
  }

  async function post(close: boolean) {
    if (sending.current) return
    sending.current = true
    closing.current = close
    setConfirming(null)
    setError(null)
    setReference(null)
    setShort(false)
    setBusy(true)
    const body = input()
    try {
      // A retry of the same content replays the stored answer; changed content takes a new key and meets the source key instead.
      await keys.run(JSON.stringify(body), (idempotencyKey) => postStock(kind, body, idempotencyKey))
      setEnd('posted')
    } catch (cause) {
      if (cause instanceof ProblemError && cause.code === 'inventory.already_posted') {
        setEnd('recorded')
      } else {
        if (cause instanceof ForbiddenError) setEnd('forbidden')
        setShort(cause instanceof ProblemError && cause.shortage !== undefined)
        const answered =
          cause instanceof ForbiddenError ||
          (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
        setError(
          intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), { reason: reason(cause) }),
        )
        setReference(traceIdOfCause(cause) ?? null)
      }
    }
    sending.current = false
    setBusy(false)
  }

  const title = text(TITLES[kind])
  const locked = busy || end !== null
  const posted = end === 'posted'
  const recorded = posted || end === 'recorded'

  // After the render that shows it posted, so the window no longer counts as unsaved work when it is closed.
  useEffect(() => {
    if (!posted || !closing.current) return
    closing.current = false
    onClose()
  }, [posted, onClose])

  useDocumentKeys(form, {
    postClose: locked ? undefined : () => ask('postClose'),
    // There are no drafts of these documents yet; the key is still taken, so the page is never "saved".
    save: () => {},
    close: onClose,
  })

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly: end !== null,
    onAdd: () => setLines((current) => [...current, blankLine()]),
    onRemove: (key) => setLines((current) => current.filter((line) => line.key !== key)),
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        status={{ state: recorded ? 'posted' : 'draft', text: text(recorded ? 'sales.status.posted' : 'sales.status.draft') }}
        unsaved={filled && end === null}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A recorded document cannot be posted again: its posting buttons are gone and "New" is the main action. */}
        {recorded ? (
          <button type="button" className="journal-button primary" onClick={onNew}>
            + {text('journal.action.create')}
          </button>
        ) : (
          <>
            <span className="document-primary">
              <FormButton text={text('form.action.postClose')} shortcut="postClose" primary busy={locked} onClick={() => ask('postClose')} />
              {/* The server keeps no draft of these documents yet (GH #772). */}
              <SoonButton className="journal-button">{text('form.action.save')}</SoonButton>
            </span>
            <FormButton text={text('journal.action.post')} busy={locked} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? text('posting.progress') : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={text('form.close')} shortcut="close" onClick={onClose} />
        </span>
      </div>

      {confirming && (
        <PostConfirm
          details={[
            [text('confirm.detail.document'), title],
            [text(transfer ? 'posting.from' : 'form.field.warehouse'), warehouse.label],
            [text('posting.to'), transfer ? target.label : null],
          ]}
          consequence={transfer ? 'posting.confirm.transfer' : 'posting.confirm.ledger'}
          onConfirm={() => void post(confirming === 'postClose')}
          onCancel={() => setConfirming(null)}
        />
      )}
      {error &&
        (short ? (
          <Banner role="alert">{error}</Banner>
        ) : (
          <p role="alert" className="error">
            {error}
          </p>
        ))}
      {error && reference && <p className="muted">{intl.formatMessage(message('state.details.reference'), { id: reference })}</p>}
      {end === 'recorded' && (
        <p role="alert" className="error">
          {text('posting.alreadyPosted')}
        </p>
      )}
      {posted && (
        <p role="status" className="muted">
          {text('posting.done')}
        </p>
      )}
      {!receipt && <p className="muted">{text('posting.averageCost')}</p>}
      {receipt && <p className="muted">{text('posting.unitCost.hint')}</p>}

      {/* Locked while a request is out, so what is on screen stays what was sent. */}
      <fieldset className="form-body" disabled={locked}>
        <div className="document-fields">
          <label>
            {text(transfer ? 'posting.from' : 'form.field.warehouse')}
            <WarehouseSelect
              ariaLabel={text(transfer ? 'posting.from' : 'form.field.warehouse')}
              value={warehouse.id}
              label={warehouse.label}
              disabled={locked}
              activeOnly
              onChange={(id, label) => setWarehouse({ id, label })}
            />
          </label>
          {transfer && (
            <label>
              {text('posting.to')}
              <WarehouseSelect
                ariaLabel={text('posting.to')}
                value={target.id}
                label={target.label}
                disabled={locked}
                activeOnly
                onChange={(id, label) => setTarget({ id, label })}
              />
            </label>
          )}
        </div>

        <div className="line-panel">
          <LineToolbar
            table={table}
            removeName={intl.formatMessage(message('form.line.remove'), {
              product: lines.find((line) => line.key === table.current)?.productLabel || text('form.line.noProduct'),
            })}
          />
        <table className="document-lines" data-cards {...table.tableProps}>
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('posting.quantity')}</th>
              {receipt && <th className="amount">{text('posting.unitCost')}</th>}
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => {
              const n = index + 1
              return (
                <tr key={line.key} {...table.rowProps(line.key)}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-label={text('form.line.product')}>
                    <ReferenceSelect
                      entity="product"
                      only={STOCKED}
                      ariaLabel={atLine('form.line.product', n)}
                      value={line.productId}
                      label={line.productLabel}
                      disabled={locked}
                      onChange={(productId, productLabel) => editLine(line.key, { productId, productLabel })}
                    />
                  </td>
                  <td className="amount" data-label={text('posting.quantity')}>
                    <DecimalInput
                      label={atLine('posting.quantity', n)}
                      value={line.quantity}
                      disabled={locked}
                      show={shown}
                      onChange={(quantity) => editLine(line.key, { quantity })}
                    />
                  </td>
                  {receipt && (
                    <td className="amount" data-label={text('posting.unitCost')}>
                      <DecimalInput
                        label={atLine('posting.unitCost', n)}
                        value={line.unitCost}
                        disabled={locked}
                        show={shown}
                        onChange={(unitCost) => editLine(line.key, { unitCost })}
                      />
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
