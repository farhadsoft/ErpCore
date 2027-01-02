import { memo, useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { pinnedBar } from '../components/pinnedBar'
import { ProblemText } from '../components/ProblemText'
import { Banner } from '../components/states'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { foldCase } from '../documents/foldSearch'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatQuantity } from '../i18n/format'
import type { MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { ColumnMatch, useColumnMatchText } from '../import/ColumnMatch'
import { LeftOut, leftOutCount } from '../import/LeftOut'
import { choiceOf, isBound, newMatch, rowsOf, type FileChoice, type Match } from '../import/match'
import { RecordImport } from '../import/RecordImport'
import { FileRefusal, type OpeningUpload } from '../inventory/openingFileApi'
import { withTrace } from '../inventory/withTrace'
import { getDefinition, ProblemError } from '../metadata/api'
import type { EntityDefinition } from '../metadata/types'
import { recordWritePermission } from '../metadata/writePermission'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import {
  downloadDebtTemplate,
  loadDebtFile,
  lookDebtFile,
  previewDebtFile,
  type DebtLoad,
  type DebtPreview,
  type DebtSide,
} from './debtFileApi'
import { useDebtFileText } from './debtFileText'

/** The server's bound on the body; a larger file is not sent. */
const MAX_BYTES = 2 * 1024 * 1024

const TYPES: Record<string, string> = {
  csv: 'text/csv',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
}

const HEADER_REFUSED = 'metadata.import_header_invalid'

/** `id` is new for every choice, so the same file chosen again is checked again and loaded under its own key. */
type Chosen = OpeningUpload & { id: number; name: string }

/**
 * Whether the same file may be taken the next time: the server did not answer or was busy, or the period can be opened. A fault of
 * the file stays one.
 */
const mayPass = (cause: unknown) =>
  !(cause instanceof ProblemError) ||
  cause.status >= 500 ||
  cause.status === 409 ||
  cause.status === 429 ||
  cause.code === 'identity.period_closed'

type Props = {
  side: DebtSide
  /** The company's start date: a debt is written as of it. */
  startDate: string
  /** The page has no block of the other side: the member does not see it, or the country takes no old debts of customers. */
  noOtherBlock?: boolean
  onClose: () => void
}

/**
 * Old debts from a file (ERPCO-958), of customers or to suppliers. A chosen file is checked at once and nothing is written;
 * "Load" writes every debt or none of them.
 */
export function DebtFile(props: Props) {
  const [round, setRound] = useState(0)
  return <FileLoad key={round} {...props} onAnother={() => setRound((n) => n + 1)} />
}

function FileLoad({ side, startDate, noOtherBlock, onClose, onAnother }: Props & { onAnother: () => void }) {
  const intl = useIntl()
  const language = intl.locale.split('-')[0]
  const format = useDisplayFormat()
  const { text, reason, headerProblem, columnNote } = useDebtFileText(side, noOtherBlock, startDate)

  const [file, setFile] = useState<Chosen | null>(null)
  const [fileFault, setFileFault] = useState<MessageKey | null>(null)
  const picks = useRef(0)
  const [attempt, setAttempt] = useState(0)
  const key = file ? `${file.id}|${attempt}` : null
  const [checked, setChecked] = useState<{ key: string; preview?: DebtPreview; failed?: unknown } | null>(null)
  const current = checked !== null && checked.key === key ? checked : null
  // Which column is which (ERPCO-997): asked when the headers are not known, and kept for this file.
  const [matched, setMatched] = useState<{ fileId: number; match: Match; open: boolean } | null>(null)
  const [said, setSaid] = useState<{ fileId: number; choice: FileChoice } | null>(null)
  const matching = matched !== null && matched.fileId === file?.id ? matched : null
  const matchOpen = matching?.open === true
  const choice = said !== null && said.fileId === file?.id ? said.choice : undefined
  const matchText = useColumnMatchText()
  // While the columns are being matched, what was checked before is not what would be loaded.
  const preview = matchOpen ? undefined : current?.preview

  const [keys] = useState(() => new ActionKeys())
  const sending = useRef(false)
  const [confirming, setConfirming] = useState(false)
  const [busy, setBusy] = useState(false)
  // A load that got no answer: the debts may be written or not.
  const [unknown, setUnknown] = useState(false)
  const [failure, setFailure] = useState<Said | null>(null)
  const [result, setResult] = useState<DebtLoad | null>(null)
  const [templateFailure, setTemplateFailure] = useState<Said | null>(null)
  const [leaving, setLeaving] = useState(false)
  const form = useRef<HTMLElement>(null)
  useUnsavedChanges(busy || unknown)

  // Opened from the foot of a long page: the new screen starts at its top.
  useEffect(() => {
    form.current?.scrollIntoView?.({ block: 'start' })
  }, [])

  /** The columns of the file, shown for matching. */
  async function openColumns(chosen: Chosen, signal?: AbortSignal) {
    const look = await lookDebtFile(side, chosen, language, undefined, signal)
    // Another file may be chosen by now.
    if (!signal?.aborted && picks.current === chosen.id) setMatched({ fileId: chosen.id, match: newMatch(look), open: true })
  }

  useEffect(() => {
    if (!key || !file) return
    const abort = new AbortController()
    previewDebtFile(side, file, abort.signal, choice).then(
      (answer) => !abort.signal.aborted && setChecked({ key, preview: answer }),
      async (failed: unknown) => {
        if (failed instanceof FileRefusal && failed.code === HEADER_REFUSED && !abort.signal.aborted) {
          if (matching) setMatched((latest) => latest && { ...latest, open: true })
          // Where the columns cannot be read either, the check's own refusal is said.
          else await openColumns(file, abort.signal).catch(() => {})
        }
        if (!abort.signal.aborted) setChecked({ key, failed })
      },
    )
    return () => abort.abort()
    // The key names the file and the try.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  const count = (value: number) => formatQuantity(String(value), format)

  const unmatched = matching
    ? [
        ...matchText.problems(matching.match),
        // A debt is of somebody: the name says who, and so does the tax ID.
        ...(!matching.match.reading &&
        rowsOf(matching.match) > 0 &&
        !isBound(matching.match, side) &&
        !isBound(matching.match, 'taxId')
          ? [text(`debtFile.match.party.${side}`)]
          : []),
      ]
    : []

  // A file may be loaded by tax IDs alone, and then a row without one names nobody.
  const noName =
    matching !== null &&
    !matching.match.reading &&
    rowsOf(matching.match) > 0 &&
    !isBound(matching.match, side) &&
    isBound(matching.match, 'taxId')

  /** From a checked file back to its columns. */
  function changeColumns() {
    if (!file) return
    setFailure(null)
    if (matching) return setMatched({ ...matching, open: true })
    openColumns(file).catch((cause: unknown) => {
      if (picks.current === file.id) setFailure(withTrace(reason(cause), cause))
    })
  }

  function checkColumns() {
    if (!file || !matching) return
    setFailure(null)
    setUnknown(false)
    setSaid({ fileId: file.id, choice: choiceOf(matching.match) })
    setMatched({ ...matching, open: false })
    setAttempt((n) => n + 1)
  }

  async function choose(picked: File) {
    const id = ++picks.current
    // What was said about the last file is not true of the next one.
    setFailure(null)
    setUnknown(false)
    setFile(null)
    setFileFault(null)
    const type = TYPES[picked.name.split('.').pop()?.toLowerCase() ?? '']
    if (!type) return setFileFault('openingFile.wrongType')
    if (picked.size > MAX_BYTES) return setFileFault('openingFile.tooLarge')
    try {
      const bytes = await picked.arrayBuffer()
      if (picks.current === id) setFile({ id, name: picked.name, bytes, type })
    } catch {
      if (picks.current === id) setFileFault('openingFile.refusal.unreadable')
    }
  }

  async function template() {
    setTemplateFailure(null)
    try {
      await downloadDebtTemplate(side, intl.locale)
    } catch (cause) {
      setTemplateFailure(withTrace(reason(cause), cause))
    }
  }

  async function load() {
    if (sending.current || !file) return
    sending.current = true
    setConfirming(false)
    setFailure(null)
    setBusy(true)
    try {
      // Other columns are another load, with its own key.
      const action = `${side}|${file.id}|${JSON.stringify(choice ?? null)}`
      setResult(await keys.run(action, (idempotencyKey) => loadDebtFile(side, file, idempotencyKey, choice)))
      setUnknown(false)
    } catch (cause) {
      const answered =
        cause instanceof ForbiddenError ||
        (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
      setUnknown(!answered)
      // A row went bad after the check: check again, so the table says which.
      if (cause instanceof ProblemError && cause.code === 'metadata.import_rows_invalid') setAttempt((n) => n + 1)
      const said = inSentence(reason(cause), (words) =>
        text(answered ? 'openingFile.loadError' : 'debtFile.unknownOutcome', { reason: words }),
      )
      setFailure(withTrace(said, cause))
    }
    sending.current = false
    setBusy(false)
  }

  const offReason = !file
    ? text('openingFile.off.noFile')
    : matchOpen
      ? text('columnMatch.off')
      : !preview
        ? text('openingFile.off.unchecked')
        : preview.counts.invalid > 0
          ? text('openingFile.blocked')
          : preview.counts.toSave === 0
            ? text('debtFile.nothing')
            : null

  const leave = () => {
    if (busy) return
    if (unknown) setLeaving(true)
    else onClose()
  }

  useDocumentKeys(form, {
    postClose: busy || result || offReason ? undefined : () => setConfirming(true),
    // Nothing is kept as a draft; the key is still taken, so the page is never "saved".
    save: () => {},
    close: leave,
  })

  const money = (amount: string, currency: string) => formatMoney(amount, currency, format)
  /** How many debts a load writes: a customer's rows are debts, a supplier's rows are added up into one. */
  const debts = (of: DebtPreview | DebtLoad) => (side === 'customer' ? of.counts.toSave : of.counts.parties)
  /** Said before saving and in the question: the number and the date a row without them gets (decision 211). */
  const filled =
    preview && side === 'customer' && preview.counts.filled > 0 && preview.totalNumber && preview.totalDate
      ? text('debtFile.filled', {
          count: count(preview.counts.filled),
          number: preview.totalNumber,
          date: formatDate(preview.totalDate, format),
        })
      : null

  /** Every row of the file that is not written: above the column names, a total, or without an amount. */
  const notWritten = preview ? leftOutCount(preview) + preview.counts.empty : 0

  const title = text(`debtFile.title.${side}`)
  const columns = current?.failed instanceof FileRefusal ? current.failed.columns : []
  const checkFailure =
    current && current.failed !== undefined
      ? withTrace(
          inSentence(reason(current.failed), (words) => text('openingFile.checkFailed', { reason: words })),
          current.failed,
        )
      : null

  return (
    <section className="records document debt-file" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        status={{ state: result ? 'posted' : 'draft', text: text(result ? 'sales.status.posted' : 'sales.status.draft') }}
        unsaved={busy || unknown}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {result ? (
          <button type="button" className="journal-button primary" onClick={onAnother}>
            {text('openingFile.another')}
          </button>
        ) : (
          <span className="document-primary" ref={pinnedBar}>
            <FormButton
              text={text('openingFile.load')}
              shortcut="postClose"
              primary
              offReason={offReason}
              busy={busy}
              onClick={() => setConfirming(true)}
            />
          </span>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? text('openingFile.loading') : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={text('form.close')} shortcut="close" busy={busy} onClick={leave} />
        </span>
      </div>

      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
      {confirming && file && preview && (
        <ConfirmDialog
          className="opening-confirm"
          title={text('debtFile.confirm.title')}
          details={[
            [text('journal.column.date'), formatDate(preview.entryDate, format)],
            [text('openingFile.confirm.file'), file.name],
          ]}
          totals={[
            [text('debtFile.confirm.debts'), count(debts(preview))],
            [text(`debtFile.confirm.parties.${side}`), count(preview.counts.parties)],
            ...(notWritten > 0 ? [[text('import.detail.leftOut'), count(notWritten)] as [string, string]] : []),
            [text('debtFile.total'), money(preview.counts.amount, preview.currency)],
          ]}
          message={[filled, text('debtFile.confirm.message')].filter(Boolean).join(' ')}
          confirmLabel={text('openingFile.load')}
          cancelLabel={text('form.close')}
          onConfirm={() => void load()}
          onCancel={() => setConfirming(false)}
        />
      )}
      {failure && (
        <p role="alert" className="error">
          <ProblemText said={failure} />
        </p>
      )}

      {result ? (
        <>
          <p role="status">
            {text('debtFile.done', { count: count(debts(result)), amount: money(result.counts.amount, result.currency) })}
          </p>
          <Banner>{text('debtFile.compare')}</Banner>
        </>
      ) : (
        <>
          <p className="muted">{text(`debtFile.intro.${side}`, { date: formatDate(startDate, format) })}</p>
          <p className="muted">{text('openingFile.limit')}</p>
          {side === 'supplier' && <p className="muted">{text('debtFile.oneSupplierOneFile')}</p>}
          <p className="muted">{text('debtFile.ownFile')}</p>
          <p>
            <button type="button" className="journal-button" onClick={() => void template()}>
              {text('openingFile.template')}
            </button>
          </p>
          {templateFailure && (
            <p role="alert" className="error">
              <ProblemText said={templateFailure} />
            </p>
          )}

          {/* Locked while the load is out, so what is on screen stays what was sent. */}
          <fieldset className="form-body" disabled={busy}>
            <p>
              {/* The browser words its own file button in its own language, so the label is the button and the input is only hidden. */}
              <label className="journal-button settings-file">
                {text('openingFile.choose')}
                <input
                  className="visually-hidden"
                  type="file"
                  accept=".xlsx,.csv"
                  onChange={(event) => {
                    const picked = event.target.files?.[0]
                    // Cleared, so the same file can be chosen again once it is corrected.
                    event.target.value = ''
                    if (picked) void choose(picked)
                  }}
                />
              </label>{' '}
              {file && <span className="muted">{text('openingFile.chosen', { name: file.name })}</span>}{' '}
              {/* Also after a refused check: what it refused may be something chosen with the columns. */}
              {!matchOpen && current && (preview || matching) && (
                <button type="button" className="link-button" onClick={changeColumns}>
                  {text('columnMatch.change')}
                </button>
              )}
            </p>
          </fieldset>

          {fileFault && (
            <p role="alert" className="error">
              {text(fileFault)}
            </p>
          )}
          {key && !current && (
            <p role="status" className="muted">
              {text('openingFile.checking')}
            </p>
          )}
          {matchOpen && matching && file && (
            <>
              <ColumnMatch
                match={matching.match}
                relook={(asked) => lookDebtFile(side, file, language, asked)}
                onChange={(change) =>
                  setMatched((latest) => (latest?.fileId === matching.fileId ? { ...latest, match: change(latest.match) } : latest))
                }
                problems={unmatched}
                noteOf={columnNote}
                disabled={busy}
              >
                {noName && <Banner>{text(`debtFile.match.noName.${side}`)}</Banner>}
              </ColumnMatch>
              <p>
                <button type="button" className="journal-button primary" disabled={busy || unmatched.length > 0} onClick={checkColumns}>
                  {text('columnMatch.check', { count: rowsOf(matching.match) })}
                </button>
              </p>
            </>
          )}
          {/* The first refusal is what the table answers; one that comes after the matching is said. */}
          {checkFailure && !(matchOpen && !choice) && (
            <div role="alert" className="error refusal-list">
              <p>
                <ProblemText said={checkFailure} />
              </p>
              {columns.length > 0 && (
                <ul>
                  {columns.map((problem, index) => (
                    <li key={index}>{headerProblem(problem)}</li>
                  ))}
                </ul>
              )}
              {/* A column refusal without the table under it: the columns could not be read, which may pass. */}
              {(mayPass(current?.failed) || (columns.length > 0 && !matching)) && (
                <button type="button" className="journal-button" onClick={() => setAttempt((n) => n + 1)}>
                  {text('journal.retry')}
                </button>
              )}
            </div>
          )}
          {preview && current && file && (
            <>
              <p role="status">
                {text(`debtFile.summary.${side}`, {
                  rows: count(preview.counts.rows),
                  toSave: count(preview.counts.toSave),
                  parties: count(preview.counts.parties),
                  empty: count(preview.counts.empty),
                  invalid: count(preview.counts.invalid),
                  amount: money(preview.counts.amount, preview.currency),
                })}
              </p>
              <LeftOut headerRow={preview.headerRow} totals={preview.totals} remembered={preview.remembered} />
              {(preview.counts.invalid > 0 || preview.counts.toSave === 0) && (
                <Banner role="alert">{text(preview.counts.invalid > 0 ? 'openingFile.blocked' : 'debtFile.nothing')}</Banner>
              )}
              <MissingParties side={side} file={file} preview={preview} busy={busy} onLoaded={() => setAttempt((n) => n + 1)} />
              {filled && <Banner>{filled}</Banner>}
              {preview.documentsNotKept && <Banner>{text('debtFile.documentsNotKept')}</Banner>}
              {!!preview.suppliers?.length && <SupplierTotals suppliers={preview.suppliers} currency={preview.currency} />}
              <FileRows key={current.key} side={side} preview={preview} noOtherBlock={noOtherBlock} />
            </>
          )}
        </>
      )}
    </section>
  )
}

const NOT_FOUND = ['payments.customer_not_found', 'payments.supplier_not_found']

/** How many customers or suppliers of the file the program does not have: one on several rows is counted once. */
const missingParties = (preview: DebtPreview) =>
  new Set(
    preview.rows.flatMap((row) =>
      row.errors
        .filter((error) => NOT_FOUND.includes(error.code))
        .map((error) => foldCase((row.name || error.typed || String(row.row)).trim())),
    ),
  ).size

/** Names the program does not have, and the load that adds them; after it the chosen debts are checked again. */
function MissingParties({
  side,
  file,
  preview,
  busy,
  onLoaded,
}: {
  side: DebtSide
  file: Chosen
  preview: DebtPreview
  busy: boolean
  onLoaded: () => void
}) {
  const { user } = useAuth()
  const { text, reason } = useDebtFileText(side)
  const [definition, setDefinition] = useState<EntityDefinition | null>(null)
  const [opening, setOpening] = useState(false)
  const [failure, setFailure] = useState<Said | null>(null)
  const missing = missingParties(preview)
  if (missing === 0) return null

  async function open() {
    setFailure(null)
    setOpening(true)
    try {
      setDefinition(await getDefinition(side))
    } catch (cause) {
      setFailure(withTrace(reason(cause), cause))
    }
    setOpening(false)
  }

  return (
    <>
      <p>
        {text(`debtFile.missing.${side}`, { count: missing })}{' '}
        {can(user, recordWritePermission(side)) && (
          <button type="button" className="link-button" disabled={busy || opening} onClick={() => void open()}>
            {text(`debtFile.loadParties.${side}`)}
          </button>
        )}
      </p>
      {failure && (
        <p role="alert" className="error">
          <ProblemText said={failure} />
        </p>
      )}
      {definition && (
        <RecordImport
          entity={side}
          definition={definition}
          back="debtFile.backToDebts"
          debtFile={file}
          onClose={(wrote) => {
            setDefinition(null)
            if (wrote) onLoaded()
          }}
        />
      )}
    </>
  )
}

/** What each supplier gets: the figures to compare with the old records. */
function SupplierTotals({ suppliers, currency }: { suppliers: NonNullable<DebtPreview['suppliers']>; currency: string }) {
  const { text } = useDebtFileText('supplier')
  const format = useDisplayFormat()
  return (
    <div className="journal">
      <h3>{text('debtFile.suppliers')}</h3>
      <table className="journal-table" data-cards aria-label={text('debtFile.suppliers')}>
        <thead>
          <tr>
            <th>{text('form.field.supplier')}</th>
            <th className="amount">{text('debtFile.rowsAdded')}</th>
            <th className="amount">{text('opening.debt.debt')}</th>
          </tr>
        </thead>
        <tbody>
          {suppliers.map((supplier) => (
            <tr key={supplier.supplierId}>
              <td data-card="title">{supplier.supplierName}</td>
              <td className="amount" data-label={text('debtFile.rowsAdded')}>
                {formatQuantity(String(supplier.rows), format)}
              </td>
              <td className="amount" data-card="amount" data-label={text('opening.debt.debt')}>
                {formatMoney(supplier.amount, currency, format)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** Every row of the file and what will happen to it. A file holds 2,000 rows, so it is drawn again only when it changes. */
const FileRows = memo(function FileRows({
  side,
  preview,
  noOtherBlock,
}: {
  side: DebtSide
  preview: DebtPreview
  noOtherBlock?: boolean
}) {
  const { text, rowError } = useDebtFileText(side, noOtherBlock)
  const format = useDisplayFormat()
  const { rows, currency } = preview
  const customer = side === 'customer'
  const invalid = rows.filter((row) => row.outcome === 'invalid')
  const [only, setOnly] = useState(invalid.length > 0)
  const shown = only && invalid.length > 0 ? invalid : rows
  const date = (value: string | null | undefined) => (value ? formatDate(value, format) : '—')

  return (
    <div className="journal">
      <h3>{text('openingFile.rows')}</h3>
      {invalid.length > 0 && invalid.length < rows.length && (
        <label className="check">
          <input type="checkbox" checked={only} onChange={(event) => setOnly(event.target.checked)} />
          {text('openingFile.onlyBad')}
        </label>
      )}
      <table className="journal-table" data-cards aria-label={text('openingFile.rows')}>
        <thead>
          <tr>
            <th className="amount">{text('openingFile.head.row')}</th>
            <th>{text(customer ? 'form.field.customer' : 'form.field.supplier')}</th>
            <th>{text('openingFile.head.result')}</th>
            {customer && <th>{text('opening.debt.number')}</th>}
            {customer && <th>{text('opening.debt.documentDate')}</th>}
            {customer && <th>{text('opening.debt.dueDate')}</th>}
            <th className="amount">{text('opening.debt.debt')}</th>
          </tr>
        </thead>
        <tbody>
          {shown.map((row) => (
            <tr key={row.row}>
              <td className="amount" data-card="aside">
                {row.row}
              </td>
              <td data-card="title">{row.customerName ?? row.supplierName ?? row.name ?? '—'}</td>
              <td data-label={text('openingFile.head.result')}>
                {row.outcome === 'invalid' ? (
                  <>
                    <strong>{text('openingFile.outcome.invalid')}</strong>
                    {row.errors.map((error, index) => (
                      <div key={index}>{rowError(error, row, preview)}</div>
                    ))}
                  </>
                ) : (
                  text(row.outcome === 'empty' ? 'debtFile.outcome.empty' : 'openingFile.outcome.new')
                )}
              </td>
              {customer && <td data-label={text('opening.debt.number')}>{row.number || '—'}</td>}
              {customer && <td data-label={text('opening.debt.documentDate')}>{date(row.documentDate)}</td>}
              {customer && <td data-label={text('opening.debt.dueDate')}>{date(row.dueDate)}</td>}
              <td className="amount" data-card="amount" data-label={text('opening.debt.debt')}>
                {/* The server answers 0 for an amount it could not take; that is not what the file says. */}
                {Number(row.amount) === 0 && row.errors.some((error) => error.field === 'amount') ? '—' : formatMoney(row.amount, currency, format)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
})
