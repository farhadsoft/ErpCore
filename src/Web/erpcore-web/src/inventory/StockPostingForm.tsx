import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { withTrace } from './withTrace'
import { productText } from '../catalog/productText'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { PendingField } from '../documents/PendingField'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useAsked } from '../documents/useAsked'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatQuantity } from '../i18n/format'
import { PostConfirm } from '../journal/PostConfirm'
import { WarnIcon } from '../journal/ZeroCostNote'
import { message, type MessageKey } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { getCompany } from '../settings/api'
import { useUnsavedChanges } from '../unsaved'
import { postStock, type PostedStock, type PostingInput, type PostingKind } from './api'
import { LineCode, QuantityEntry } from './LineProduct'
import { useInventoryFailure } from './useInventoryFailure'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { Banner } from '../components/states'

type LineDraft = {
  key: string
  productId: string
  productLabel: string
  quantity: string
  unitCost: string
  /** Said by the product's picker. */
  unit?: string
  code?: string
}
type Choice = { id: string; label: string }

/** One thing that stops the post: a field left empty, one warehouse chosen twice, or a number of a line that will not do. */
type Fault =
  | { id: string; kind: 'gap'; name: string }
  | { id: string; kind: 'sameWarehouse' }
  | { id: string; kind: 'quantity' | 'unitCost'; line: number }

const NONE: Choice = { id: '', label: '' }

// A service has no stock: the server refuses it with `inventory.product_not_stocked`.
const STOCKED = { field: 'kind', value: 'goods' }

const blankLine = (): LineDraft => ({ key: newLineKey(), productId: '', productLabel: '', quantity: '', unitCost: '' })

const isZero = (value: string) => !/[1-9]/.test(value)

/**
 * The numbers of the lines that cost 0, when the server warns of it: a receipt by its unit cost, an issue or a transfer by
 * what left the warehouse.
 */
function freeLines(kind: PostingKind, answer: PostedStock): number[] {
  const receipt = kind === 'receipt'
  if (!answer.warnings?.includes(receipt ? 'unit_cost_zero' : 'issue_cost_zero')) return []
  const perLine = receipt ? answer.movements : answer.movements.filter((movement) => movement.quantity.startsWith('-'))
  return perLine.flatMap((movement, index) => {
    const cost = receipt ? movement.unitCost : movement.totalCost?.amount
    return cost != null && isZero(cost) ? [index + 1] : []
  })
}

// The columns keep four decimals; a fifth would be rounded away without a word.
const DECIMAL = /^\d{1,14}(\.\d{1,4})?$/

const TITLES: Record<PostingKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
}

/**
 * A new Mədaxil, Məxaric or Yerdəyişmə. The API posts at once and keeps no draft, so this is one form per document:
 * fill it, confirm, post. "New" starts the next one from scratch; "Close" and "Post and close" go back to the journal.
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
  // A receipt's costs are in the company's own currency; without it they print with none.
  const [currency, setCurrency] = useState('')
  const [error, setError] = useState<Said | null>(null)
  // A refusal for lack of stock is a banner: nothing was posted, and the figures are in its sentence.
  const [short, setShort] = useState(false)
  // `posted`: recorded now; `recorded`: the server says it already was; `forbidden`: this user may not post. Each ends the form.
  const [end, setEnd] = useState<'posted' | 'recorded' | 'forbidden' | null>(null)
  const [answer, setAnswer] = useState<PostedStock | null>(null)
  // One source key for the life of the document: the server records it once, whatever is retried.
  const [sourceKey] = useState(() => `web:${kind}:${crypto.randomUUID()}`)
  const [keys] = useState(() => new ActionKeys())
  // `busy` only shows on the next render; a second click on the confirm button can arrive before it.
  const sending = useRef(false)
  // "Post and close" was confirmed: the window goes once the post is recorded, and stays to show any other answer.
  const closing = useRef(false)
  // "Close" was pressed on a filled document: ask before it is dropped.
  const [leaving, setLeaving] = useState(false)
  const form = useRef<HTMLElement>(null)

  const receipt = kind === 'receipt'
  const transfer = kind === 'transfer'
  const filled =
    warehouse.id !== '' ||
    target.id !== '' ||
    lines.some((line) => line.productId || line.quantity.trim() || line.unitCost.trim())
  useUnsavedChanges(filled && end === null)

  useEffect(() => {
    if (!receipt) return
    const abort = new AbortController()
    getCompany(abort.signal).then(
      (company) => !abort.signal.aborted && setCurrency(company.baseCurrency),
      () => undefined,
    )
    return () => abort.abort()
  }, [receipt])

  const shown = (value: string) => formatQuantity(value, format)
  const text = (key: MessageKey) => intl.formatMessage(message(key))

  /** A lack-of-stock refusal speaks of the lines and the warehouse they leave: once either changes, it is no longer true. */
  function dropShortage() {
    if (!short) return
    setShort(false)
    setError(null)
  }

  const editLine = (key: string, patch: Partial<LineDraft>) => {
    dropShortage()
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))
  }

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

  /** The lines as the question before posting shows them. */
  const postedLines = () => ({
    lines: input().lines.map((line, index) => {
      const { key, productLabel, unit, code } = lines[index]
      return {
        key,
        name: productLabel,
        code: code ?? null,
        unit: unit ?? null,
        quantity: line.quantity,
        unitCost: line.unitCost ?? undefined,
      }
    }),
    cost: receipt ? { currency } : undefined,
  })

  /** What stops the post as the document stands now. */
  function faults(): Fault[] {
    const found: Fault[] = []
    const gap = (id: string, name: string) => found.push({ id, kind: 'gap', name })
    if (!warehouse.id) gap('warehouse', text(transfer ? 'posting.from' : 'form.field.warehouse'))
    if (transfer && !target.id) gap('target', text('posting.to'))
    if (lines.length === 0) gap('lines', text('form.required.lines'))
    input().lines.forEach((line, index) => {
      const n = index + 1
      const { key } = lines[index]
      if (!line.productId) gap(`product:${key}`, atLine('form.line.product', n))
      if (!line.quantity) gap(`quantity:${key}`, atLine('posting.quantity', n))
      else if (!DECIMAL.test(line.quantity) || !/[1-9]/.test(line.quantity)) {
        found.push({ id: `badQuantity:${key}`, kind: 'quantity', line: n })
      }
      if (!receipt) return
      if (!line.unitCost) gap(`unitCost:${key}`, atLine('posting.unitCost', n))
      else if (!DECIMAL.test(line.unitCost)) found.push({ id: `badUnitCost:${key}`, kind: 'unitCost', line: n })
    })
    if (transfer && target.id !== '' && target.id === warehouse.id) found.push({ id: 'sameWarehouse', kind: 'sameWarehouse' })
    return found
  }

  const wrong = useAsked(faults())
  const gaps = wrong.left.flatMap((fault) => (fault.kind === 'gap' ? [fault.name] : []))
  const linesWith = (kind: 'quantity' | 'unitCost') =>
    wrong.left.flatMap((fault) => (fault.kind === kind ? [fault.line] : [])).join(', ')
  const lacking = [
    gaps.length > 0 && intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }),
    wrong.left.some((fault) => fault.kind === 'sameWarehouse') && text('posting.sameWarehouse'),
    linesWith('quantity') && intl.formatMessage(message('posting.quantity.invalid'), { lines: linesWith('quantity') }),
    linesWith('unitCost') && intl.formatMessage(message('posting.unitCost.invalid'), { lines: linesWith('unitCost') }),
  ]
    .filter(Boolean)
    .join('. ')
  const alert = error ?? (lacking ? { text: lacking } : null)
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  /** Asks before posting; an incomplete document is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if (wrong.ask()) setConfirming(action)
    else showRefusal()
  }

  async function post(close: boolean) {
    if (sending.current) return
    sending.current = true
    closing.current = close
    setConfirming(null)
    setError(null)
    setShort(false)
    setBusy(true)
    const body = input()
    try {
      // A retry of the same content replays the stored answer; changed content takes a new key and meets the source key instead.
      setAnswer(await keys.run(JSON.stringify(body), (idempotencyKey) => postStock(kind, body, idempotencyKey)))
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
        // A shortage counts in the unit of the line that is short.
        const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
        const failed = inSentence(reason(cause, lines.find((line) => line.productId === lacked)?.unit), (said) =>
          intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), {
            reason: said,
            journal: text(TITLES[kind]),
          }),
        )
        setError(withTrace(failed, cause))
      }
    }
    sending.current = false
    setBusy(false)
  }

  const title = answer?.number ? `${text(TITLES[kind])} ${answer.number}` : text(TITLES[kind])
  const date = answer?.documentDate ? formatDate(answer.documentDate, format) : null
  const locked = busy || end !== null
  const posted = end === 'posted'
  const recorded = posted || end === 'recorded'
  // Where this document is listed once it is recorded: its own journal.
  const journal = { journal: text(TITLES[kind]) }

  // After the render that shows it posted, so the window no longer counts as unsaved work when it is closed.
  useEffect(() => {
    if (!posted || !closing.current) return
    closing.current = false
    onClose()
  }, [posted, onClose])

  const leave = () => (filled && end === null ? setLeaving(true) : onClose())

  useDocumentKeys(form, {
    postClose: locked ? undefined : () => ask('postClose'),
    // There are no drafts of these documents yet; the key is still taken, so the page is never "saved".
    save: () => {},
    close: leave,
  })

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly: end !== null,
    onAdd: () => setLines((current) => [...current, blankLine()]),
    onRemove: (key) => {
      dropShortage()
      setLines((current) => current.filter((line) => line.key !== key))
    },
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={date}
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
            {/* No "Save": the server keeps no draft of these documents yet (GH #772). */}
            <span className="document-primary">
              <FormButton text={text('form.action.postClose')} shortcut="postClose" primary busy={locked} onClick={() => ask('postClose')} />
            </span>
            <FormButton text={text('journal.action.post')} busy={locked} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? text('posting.progress') : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={text('form.close')} shortcut="close" onClick={leave} />
        </span>
      </div>

      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
      {confirming && (
        <PostConfirm
          details={[
            [text('confirm.detail.document'), title],
            [text(transfer ? 'posting.from' : 'form.field.warehouse'), warehouse.label],
            [text('posting.to'), transfer ? target.label : null],
          ]}
          lines={postedLines()}
          consequence={transfer ? 'posting.confirm.transfer' : 'posting.confirm.ledger'}
          onConfirm={() => void post(confirming === 'postClose')}
          onCancel={() => setConfirming(null)}
        />
      )}
      {alert &&
        (short && error ? (
          <Banner role="alert" ref={holdRefusal}>
            <ProblemText said={alert} />
          </Banner>
        ) : (
          <p role="alert" className="error" ref={holdRefusal}>
            <ProblemText said={alert} />
          </p>
        ))}
      {end === 'recorded' && (
        <p role="alert" className="error">
          {intl.formatMessage(message('posting.alreadyPosted'), journal)}
        </p>
      )}
      {posted && (
        <p role="status" className="muted">
          {intl.formatMessage(message('posting.done'), journal)}
        </p>
      )}
      {answer &&
        freeLines(kind, answer).map((line) => (
          <Banner key={line} role="alert">
            <WarnIcon />
            {intl.formatMessage(message(receipt ? 'stockDoc.zeroCost.receipt' : 'stockDoc.zeroCost.issue'), {
              line,
              product: productText(
                { name: lines[line - 1]?.productLabel ?? '', code: lines[line - 1]?.code ?? null, unit: null },
                text('sales.missing'),
              ),
            })}
          </Banner>
        ))}
      {!receipt && <p className="muted">{text('posting.averageCost')}</p>}
      {receipt && !recorded && <p className="muted">{text('posting.unitCost.hint')}</p>}

      {/* Locked while a request is out, so what is on screen stays what was sent. */}
      <fieldset className="form-body" disabled={locked}>
        <div className="document-fields">
          {/* The server gives both when it posts, so until then there is no box for either. */}
          {answer?.number ? (
            <label>
              {text('journal.column.number')}
              <input type="text" readOnly value={answer.number} />
            </label>
          ) : (
            !recorded && <PendingField label={text('journal.column.number')} />
          )}
          {date ? (
            <label>
              {text('journal.column.date')}
              <input type="text" readOnly value={date} />
            </label>
          ) : (
            !recorded && <PendingField label={text('journal.column.date')} />
          )}
          <label>
            {text(transfer ? 'posting.from' : 'form.field.warehouse')}
            <WarehouseSelect
              ariaLabel={text(transfer ? 'posting.from' : 'form.field.warehouse')}
              value={warehouse.id}
              label={warehouse.label}
              disabled={locked}
              activeOnly
              onChange={(id, label) => {
                dropShortage()
                setWarehouse({ id, label })
              }}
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
                      forLine
                      onChange={(productId, productLabel, row) =>
                        editLine(line.key, { productId, productLabel, unit: row?.unitCode, code: row?.code })
                      }
                    />
                    <LineCode code={line.code} />
                  </td>
                  <td className="amount" data-label={text('posting.quantity')}>
                    <QuantityEntry unit={line.unit}>
                      {(unitId) => (
                        <DecimalInput
                          label={atLine('posting.quantity', n)}
                          describedBy={unitId}
                          value={line.quantity}
                          disabled={locked}
                          show={shown}
                          onChange={(quantity) => editLine(line.key, { quantity })}
                        />
                      )}
                    </QuantityEntry>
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
