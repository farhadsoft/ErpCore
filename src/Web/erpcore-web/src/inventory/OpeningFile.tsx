import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { ProblemText } from '../components/ProblemText'
import { Banner } from '../components/states'
import { usePhone } from '../components/usePhone'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { pinnedBar } from '../components/pinnedBar'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatQuantity } from '../i18n/format'
import { ColumnMatch, useColumnMatchText } from '../import/ColumnMatch'
import { LeftOut, leftOutCount } from '../import/LeftOut'
import { choiceOf, isBound, newMatch, NOT_LOADED, rowsOf, type FileChoice, type Match } from '../import/match'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { seriesKey } from '../series/series'
import { getInventorySettings } from '../settings/api'
import { useCompanyDate } from '../today'
import { useUnsavedChanges } from '../unsaved'
import {
  downloadOpeningTemplate,
  FileRefusal,
  isSeriesWithoutName,
  loadOpeningFile,
  lookOpeningFile,
  previewOpeningFile,
  type FilledTemplate,
  type OpeningLoad,
  type OpeningPreview,
  type OpeningRow,
  type OpeningUpload,
} from './openingFileApi'
import { EarlierFiles, FileRows, LoadedDocuments, NotInFile, WarehouseTotals, type LoadedFile } from './OpeningFileTables'
import { useOpeningFileText } from './openingFileText'
import { OpeningTemplate } from './OpeningTemplate'
import { OpeningWarehouse } from './OpeningWarehouse'
import { useWarehouseList } from './useWarehouses'
import { withTrace } from './withTrace'
import { useVatWords } from '../sales/useVatWords'

/** The first day the server takes for opening stock. */
const FIRST_AS_OF = '2000-01-01'

/** The server's bound on the body; a larger file is not sent. */
const MAX_BYTES = 2 * 1024 * 1024

const TYPES: Record<string, string> = {
  csv: 'text/csv',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
}

/** The same day a month before; where that month is shorter, its last day. */
function monthBefore(day: string): string {
  const [year, month, date] = day.split('-').map(Number)
  const last = new Date(Date.UTC(year, month - 1, 0)).getUTCDate()
  return new Date(Date.UTC(year, month - 2, Math.min(date, last))).toISOString().slice(0, 10)
}

/** How many new series are named before the rest are only counted: a shop's first file may bring hundreds. */
const NAMED_SERIES = 20
const ASKED_SERIES = 5
/** And how long their joined text may be, in the banner and in the question before loading. */
const NAMED_LENGTH = 400
const ASKED_LENGTH = 60

/** The series the load would create, each once a product, by the server's key: it takes "L-1" and "l-1" for one. */
function newSeriesOf(rows: OpeningRow[]) {
  const found = new Map<string, { series: string; product: string }>()
  for (const row of rows) {
    if (!row.newCharacteristic || !row.characteristic) continue
    const key = `${row.productCode}\n${seriesKey(row.characteristic)}`
    if (!found.has(key)) found.set(key, { series: row.characteristic, product: row.productCode ?? '' })
  }
  return [...found.values()]
}

/** Each name once, as first written: several products may get the same series. */
function namesOf(created: { series: string }[]) {
  const names = new Map<string, string>()
  for (const { series } of created) {
    const key = seriesKey(series)
    if (!names.has(key)) names.set(key, series)
  }
  return [...names.values()]
}

/** A listed name is read for its spelling, so no line ends at its hyphen: "L-" over "2509" reads as two names. */
const whole = (name: string) => name.replaceAll('-', '\u2011')

/**
 * The first names of a list, then how many more there are: at most `most`, while their joined text is at most `length`
 * characters, and at least `least` however long it is. Empty when no name is short enough.
 */
function firstOf(names: string[], most: number, length: number, least = 0) {
  let shown = 0
  while (shown < Math.min(names.length, most) && (shown < least || names.slice(0, shown + 1).join(', ').length <= length)) shown++
  if (shown === 0) return ''
  const list = names.slice(0, shown).map(whole).join(', ')
  return names.length > shown ? `${list}, …\u00a0+${names.length - shown}` : list
}

/**
 * Whether the company keeps series, for the words of the page. The switch is read by a member who may see the settings; for
 * the others the checked file says it, once it names a series or is asked for one.
 */
function useKeptBySeries(rows: OpeningRow[] | undefined) {
  const { user } = useAuth()
  const may = can(user, 'inventory.settings.manage')
  const [switched, setSwitched] = useState<boolean>()
  useEffect(() => {
    if (!may) return
    const abort = new AbortController()
    getInventorySettings(abort.signal).then(
      (settings) => !abort.signal.aborted && setSwitched(settings.useCharacteristics === true),
      // Unread, the file says it, as for a member who may not read the settings.
      () => {},
    )
    return () => abort.abort()
  }, [may])
  if (switched !== undefined) return switched
  const says = (row: OpeningRow, code: string) => row.errors.some((error) => error.code === code)
  // One row refused as switched off answers for the whole file, whatever the other rows write.
  if (rows?.some((row) => says(row, 'inventory.opening_row_characteristic_off'))) return false
  return !!rows?.some((row) => !!row.characteristic || says(row, 'inventory.opening_row_characteristic_required'))
}

/** `id` is new for every choice, so the same file chosen again is checked again and loaded under its own key. */
type Chosen = OpeningUpload & { id: number; name: string }

/**
 * Opening stock from a file (ERPCO-511). A chosen file is checked at once and nothing is written; "Load" writes every new row
 * or none of them.
 */
export function OpeningFile({ onClose, onOpen }: { onClose: () => void; onOpen: (id: string) => void }) {
  const [round, setRound] = useState(0)
  // Kept across rounds: a large shop loads several files, and needs to see what is in already (ERPCO-1101).
  const [earlier, setEarlier] = useState<LoadedFile[]>([])
  // A new round starts from nothing, the date too: the next file may be another shop's, with another first day.
  // The last date is offered as a button, never written into the box (GH #1196).
  return (
    <FileLoad
      key={round}
      earlier={earlier}
      onLoaded={(file) => setEarlier((files) => [...files, file])}
      onClose={onClose}
      onOpen={onOpen}
      onAnother={() => setRound((n) => n + 1)}
    />
  )
}

function FileLoad({
  earlier,
  onLoaded,
  onClose,
  onOpen,
  onAnother,
}: {
  earlier: LoadedFile[]
  onLoaded: (file: LoadedFile) => void
  onClose: () => void
  onOpen: (id: string) => void
  onAnother: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const { reason, headerProblem } = useOpeningFileText()
  const { today } = useCompanyDate()
  // Never filled in by itself: the file means the start of this day, and a wrong one books goods twice.
  const [asOf, setTypedDate] = useState('')
  const late = today !== '' && asOf > today
  const early = asOf !== '' && asOf < FIRST_AS_OF
  const dated = asOf !== '' && !late && !early

  const [file, setFile] = useState<Chosen | null>(null)
  const [fileFault, setFileFault] = useState<MessageKey | null>(null)
  const picks = useRef(0)
  const [attempt, setAttempt] = useState(0)
  const key = file && dated ? `${file.id}|${asOf}|${attempt}` : null
  const [checked, setChecked] = useState<{ key: string; preview?: OpeningPreview; failed?: unknown } | null>(null)
  const current = checked !== null && checked.key === key ? checked : null
  // Which column is which (ERPCO-960): asked when the headers are not known, and kept for this file.
  const [matched, setMatched] = useState<{ fileId: number; match: Match; warehouseId: string; open: boolean } | null>(null)
  const [said, setSaid] = useState<{ fileId: number; choice: FileChoice } | null>(null)
  const matching = matched !== null && matched.fileId === file?.id ? matched : null
  const matchOpen = matching?.open === true
  const choice = said !== null && said.fileId === file?.id ? said.choice : undefined
  const matchText = useColumnMatchText()
  // While the columns are being matched, what was checked before is not what would be loaded.
  const preview = matchOpen ? undefined : current?.preview
  const bySeries = useKeptBySeries(preview?.rows)
  const created = preview ? newSeriesOf(preview.rows) : []
  const withoutName = preview ? preview.rows.filter(isSeriesWithoutName) : []
  // Long names would push the question's buttons off a phone, so it may name none and give the count alone.
  const askedNames = firstOf(namesOf(created), ASKED_SERIES, ASKED_LENGTH)

  const [keys] = useState(() => new ActionKeys())
  const sending = useRef(false)
  const [confirming, setConfirming] = useState(false)
  const [busy, setBusy] = useState(false)
  // A load that got no answer: the file may be in stock or not.
  const [unknown, setUnknown] = useState(false)
  const [failure, setFailure] = useState<Said | null>(null)
  const [result, setResult] = useState<OpeningLoad | null>(null)
  const [templateFailure, setTemplateFailure] = useState<Said | null>(null)
  const [leaving, setLeaving] = useState(false)
  // The check the person ticked "I counted again" on: another file, date or check asks again.
  const [countedOn, setCountedOn] = useState<string | null>(null)
  const form = useRef<HTMLElement>(null)
  const employee = useEmployeeChoice(result === null)
  const [listed, setListed] = useState(0)
  const warehouses = useWarehouseList(listed)
  useUnsavedChanges(busy || unknown)

  /** The columns of the file, shown for matching. */
  async function openColumns(chosen: Chosen, signal?: AbortSignal) {
    const look = await lookOpeningFile(chosen, intl.locale.split('-')[0], signal)
    if (!signal?.aborted) setMatched({ fileId: chosen.id, match: newMatch(look), warehouseId: '', open: true })
  }

  useEffect(() => {
    if (!key || !file) return
    const abort = new AbortController()
    previewOpeningFile(file, asOf, abort.signal, choice).then(
      (answer) => !abort.signal.aborted && setChecked({ key, preview: answer }),
      (failed: unknown) => {
        if (abort.signal.aborted) return
        setChecked({ key, failed })
        if (!(failed instanceof FileRefusal) || failed.code !== 'metadata.import_header_invalid') return
        if (matching) setMatched((latest) => latest && { ...latest, open: true })
        // Where the columns cannot be read either, the check's own refusal stays on screen.
        else openColumns(file, abort.signal).catch(() => {})
      },
    )
    return () => abort.abort()
    // The key names the file, the date and the try.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  const words = useVatWords()
  const text = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(words(id)), values)
  const count = (value: number) => formatQuantity(String(value), format)

  /** From a checked file back to its columns. */
  function changeColumns() {
    if (!file) return
    setFailure(null)
    if (!matching) {
      openColumns(file).catch((cause: unknown) => {
        if (picks.current === file.id) setFailure(withTrace(reason(cause), cause))
      })
      return
    }
    // The warehouses may be others by now.
    setListed((n) => n + 1)
    setMatched({ ...matching, open: true })
  }

  // A file without a warehouse column is about one warehouse, said here.
  const active = (warehouses ?? []).filter((warehouse) => warehouse.isActive)
  const needsWarehouse = matching !== null && !isBound(matching.match, 'warehouse')
  // One said earlier and switched off since is not said any more: the list could not show it.
  const warehouseId = active.some((warehouse) => warehouse.id === matching?.warehouseId)
    ? matching!.warehouseId
    : active.length === 1
      ? active[0].id
      : ''
  const unmatched = matching
    ? [
        ...matchText.problems(matching.match, ['warehouse']),
        ...(needsWarehouse && !warehouseId ? [text('columnMatch.problem.warehouse')] : []),
      ]
    : []

  function checkColumns() {
    if (!file || !matching) return
    changed()
    setSaid({ fileId: file.id, choice: { ...choiceOf(matching.match), ...(needsWarehouse && { warehouseId }) } })
    setMatched({ ...matching, warehouseId, open: false })
    setAttempt((n) => n + 1)
  }

  // The file writes one warehouse the program does not know, and the company has one: it is offered (ERPCO-994). With two
  // written, taking one for both would put the stock of two places together, so nothing is offered.
  const written = new Set(preview?.rows.flatMap((row) => row.warehouseCode ?? []))
  const offered =
    active.length === 1 &&
    written.size === 1 &&
    preview?.rows.some((row) => row.errors.some((error) => error.code === 'inventory.opening_row_warehouse'))
      ? active[0]
      : null

  /** The one warehouse for every row: the file's warehouse column is not loaded. */
  async function takeWarehouse(id: string) {
    if (!file) return
    setFailure(null)
    try {
      const match = matching?.match ?? newMatch(await lookOpeningFile(file, intl.locale.split('-')[0]))
      if (picks.current !== file.id) return
      const columns = Object.fromEntries(
        Object.entries(match.matching.columns).map(([column, field]) => [column, field === 'warehouse' ? NOT_LOADED : field]),
      )
      const next = { ...match, matching: { ...match.matching, columns } }
      changed()
      setSaid({ fileId: file.id, choice: { ...choiceOf(next), warehouseId: id } })
      setMatched({ fileId: file.id, match: next, warehouseId: id, open: false })
      setAttempt((n) => n + 1)
    } catch (cause) {
      if (picks.current === file.id) setFailure(withTrace(reason(cause), cause))
    }
  }

  /** What was said about the last file or date is not true of the next one. */
  function changed() {
    setFailure(null)
    setUnknown(false)
    setCountedOn(null)
  }

  async function choose(picked: File) {
    const id = ++picks.current
    changed()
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

  async function template(filled?: FilledTemplate) {
    setTemplateFailure(null)
    try {
      await downloadOpeningTemplate(intl.locale, filled)
    } catch (cause) {
      setTemplateFailure(withTrace(reason(cause), cause))
      // The warehouse was switched off, or the goods became fewer: what the buttons were made from is old.
      setListed((n) => n + 1)
    }
  }

  async function load() {
    if (sending.current || !file) return
    sending.current = true
    setConfirming(false)
    setFailure(null)
    setBusy(true)
    const { employeeId } = employee
    try {
      // Other columns or another warehouse are another load, with its own key.
      const action = `${file.id}|${asOf}|${employeeId ?? ''}|${JSON.stringify(choice ?? null)}`
      const answer = await keys.run(action, (idempotencyKey) => loadOpeningFile(file, asOf, employeeId, idempotencyKey, choice))
      setResult(answer)
      if (answer.documents.length > 0) onLoaded({ name: file.name, load: answer })
      setUnknown(false)
    } catch (cause) {
      if (!employee.refused(cause)) {
        const answered =
          cause instanceof ForbiddenError ||
          (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
        setUnknown(!answered)
        // A row went bad after the check: check again, so the table says which.
        if (cause instanceof ProblemError && cause.code === 'metadata.import_rows_invalid') setAttempt((n) => n + 1)
        const said = inSentence(reason(cause), (words) =>
          text(answered ? 'openingFile.loadError' : 'openingFile.unknownOutcome', { reason: words }),
        )
        setFailure(withTrace(said, cause))
      }
    }
    sending.current = false
    setBusy(false)
  }

  // Rows added to a product that has opening stock there already: the same paper with a later date would book sold goods again.
  const reopened = preview ? preview.rows.filter((row) => row.priorOpening).length : 0
  const countedAgain = key !== null && countedOn === key
  // A first load of a product with movements on or after the date: they stay on top of what the file adds.
  const movedRows = preview
    ? preview.rows.filter((row) => row.outcome === 'new' && !row.priorOpening && /[1-9]/.test(row.movedSince ?? '')).length
    : 0

  const offReason = !asOf
    ? text('openingFile.off.noDate')
    : !file
      ? text('openingFile.off.noFile')
      : matchOpen
        ? text('columnMatch.off')
      : !preview
        ? text('openingFile.off.unchecked')
        : preview.counts.invalid > 0
          ? text('openingFile.blocked')
          : preview.counts.new === 0
            ? text('openingFile.nothing')
            : reopened > 0 && !countedAgain
              ? text('openingFile.off.countAgain')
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

  const totalOf = (amounts: (string | undefined)[]) =>
    amounts.every((amount) => amount !== undefined) ? addDecimals(amounts as string[]) : null
  const total = preview ? totalOf(preview.warehouses.map((warehouse) => warehouse.totalCost)) : null

  // The server takes any day from FIRST_AS_OF, so a year typed wrong passes: the question says the date is old.
  const oldDate = today !== '' && asOf < monthBefore(today)

  const lastDate = earlier.at(-1)?.load.asOf

  const title = text('openingFile.title')
  const loaded = !!result && result.documents.length > 0
  const columns = current?.failed instanceof FileRefusal ? current.failed.columns : []
  const checkFailure =
    current && current.failed !== undefined
      ? withTrace(
          inSentence(reason(current.failed), (words) => text('openingFile.checkFailed', { reason: words })),
          current.failed,
        )
      : null

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        status={{ state: loaded ? 'posted' : 'draft', text: text(loaded ? 'sales.status.posted' : 'sales.status.draft') }}
        unsaved={busy || unknown}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {result ? (
          <button type="button" className="journal-button primary" onClick={onAnother}>
            {text('openingFile.another')}
          </button>
        ) : (
          <span className="document-primary" ref={pinnedBar}>
            {phone && <EmployeeBar choice={employee} />}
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

      {!result && <EmployeeDialogs choice={employee} />}
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
      {confirming && file && preview && (
        <ConfirmDialog
          className="opening-confirm"
          title={text('openingFile.confirm.title')}
          details={[
            [text('journal.column.date'), formatDate(asOf, format)],
            [text('openingFile.confirm.file'), file.name],
            [text('employee.label'), employee.name],
          ]}
          totals={[
            [text('openingFile.confirm.rows'), count(preview.counts.new)],
            ...(leftOutCount(preview) > 0
              ? [[text('import.detail.leftOut'), count(leftOutCount(preview))] as [string, string]]
              : []),
            ...(created.length > 0
              ? [
                  [
                    text('openingFile.confirm.newSeries'),
                    askedNames ? `${count(created.length)} (${askedNames})` : count(created.length),
                  ] as [string, string],
                ]
              : []),
            [text('journal.column.totalCost'), total === null ? null : formatMoney(total, preview.currency, format)],
          ]}
          message={[
            oldDate && text('openingFile.confirm.oldDate'),
            movedRows > 0 && text('openingFile.confirm.movedSince', { count: count(movedRows) }),
            text('openingFile.confirm.message'),
          ]
            .filter(Boolean)
            .join(' ')}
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
          <p role="status">{text(loaded ? 'openingFile.done' : 'openingFile.doneNone')}</p>
          {(result.counts.existing > 0 || result.counts.empty > 0 || result.counts.notBooked > 0) && (
            <p className="muted">
              {text('openingFile.skipped', {
                existing: count(result.counts.existing),
                empty: count(result.counts.empty),
                notBooked: count(result.counts.notBooked),
              })}
            </p>
          )}
          {(result.counts.notBooked > 0 || (preview?.notInFileCount ?? 0) > 0) && <p>{text('openingFile.stillToCount')}</p>}
          {loaded && (
            <>
              <Banner>{text('openingFile.checkTotals')}</Banner>
              <LoadedDocuments documents={result.documents} currency={result.currency} onOpen={onOpen} />
              {result.totalCost !== undefined && (
                <p>
                  {text('journal.column.totalCost')}: <strong>{formatMoney(result.totalCost, result.currency, format)}</strong>
                </p>
              )}
            </>
          )}
        </>
      ) : (
        <>
          {earlier.length > 0 && <EarlierFiles files={earlier} open={!file} />}
          <OpeningWarehouse
            warehouses={warehouses}
            disabled={busy}
            onSent={() => {
              setListed((n) => n + 1)
              // Rows refused for the missing warehouse are checked again.
              setAttempt((n) => n + 1)
            }}
          />
          {/* Read before the upload; folded once a file is chosen, so the check stands near the button (ERPCO-1101). */}
          <details className="opening-help" open={!file}>
            <summary>{text('openingFile.help')}</summary>
            <p className="muted">{text(bySeries ? 'openingFile.intro.series' : 'openingFile.intro')}</p>
            {/* Said before the upload: a row without a cost is refused, and a shop may not have the figure at hand. */}
            <p>{text('openingFile.costHint')}</p>
            <p className="muted">{text('openingFile.limit')}</p>
            <OpeningTemplate
              warehouses={warehouses}
              attempt={listed}
              bySeries={bySeries}
              onDownload={(filled) => void template(filled)}
            />
            {templateFailure && (
              <p role="alert" className="error">
                <ProblemText said={templateFailure} />
              </p>
            )}
          </details>

          {/* Locked while the load is out, so what is on screen stays what was sent. */}
          <fieldset className="form-body" disabled={busy}>
            <div className="document-fields">
              <label>
                {text('journal.column.date')}
                <input
                  type="date"
                  aria-label={text('journal.column.date')}
                  aria-invalid={late || early || undefined}
                  min={FIRST_AS_OF}
                  max={today || undefined}
                  value={asOf}
                  onChange={(event) => {
                    changed()
                    setTypedDate(event.target.value)
                  }}
                />
                {late && <small className="field-note">{text('refusal.inventory.opening_date_future')}</small>}
                {early && <small className="field-note">{text('openingStock.fault.dateEarly')}</small>}
              </label>
              {!phone && <EmployeeSelect choice={employee} />}
            </div>
            {lastDate && !asOf && (
              <p>
                <button
                  type="button"
                  className="journal-button"
                  onClick={() => {
                    changed()
                    setTypedDate(lastDate)
                  }}
                >
                  {text('openingFile.date.last', { date: formatDate(lastDate, format) })}
                </button>
              </p>
            )}
            <p className="muted">{text('openingFile.date.hint')}</p>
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
              {file && <span className="muted">{text('openingFile.chosen', { name: file.name })}</span>}
            </p>
          </fieldset>

          {fileFault && (
            <p role="alert" className="error">
              {text(fileFault)}
            </p>
          )}
          {file && !asOf && (
            <p role="status" className="muted">
              {text('openingFile.off.noDate')}
            </p>
          )}
          {key && !current && (
            <p role="status" className="muted">
              {text('openingFile.checking')}
            </p>
          )}
          {matchOpen && matching && file && (
            <ColumnMatch
              match={matching.match}
              relook={(choice) => lookOpeningFile(file, intl.locale.split('-')[0], undefined, choice)}
              onChange={(change) => setMatched((latest) => (latest?.fileId === matching.fileId ? { ...latest, match: change(latest.match) } : latest))}
              problems={unmatched}
              disabled={busy}
            >
              {needsWarehouse && (
                <label className="column-warehouse">
                  {text('columnMatch.warehouse')}
                  <select
                    aria-label={text('columnMatch.warehouse')}
                    aria-invalid={!warehouseId || undefined}
                    value={warehouseId}
                    onChange={(event) => setMatched({ ...matching, warehouseId: event.target.value })}
                  >
                    {!warehouseId && <option value="">{text('columnMatch.choose')}</option>}
                    {active.map((warehouse) => (
                      <option key={warehouse.id} value={warehouse.id}>
                        {`${warehouse.code} ${warehouse.name}`}
                      </option>
                    ))}
                  </select>
                </label>
              )}
            </ColumnMatch>
          )}
          {matchOpen && (
            <p>
              <button type="button" className="journal-button primary" disabled={busy || unmatched.length > 0} onClick={checkColumns}>
                {text('columnMatch.check', { count: rowsOf(matching!.match) })}
              </button>
            </p>
          )}
          {/* The first refusal is what the table answers; one that comes after the matching is said. */}
          {checkFailure && !(matchOpen && !choice && columns.length > 0) && (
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
              <button type="button" className="journal-button" onClick={() => setAttempt((n) => n + 1)}>
                {text('journal.retry')}
              </button>
            </div>
          )}
          {/* Also after a refused check: what it refused may be something chosen with the columns. */}
          {!matchOpen && current && (preview || matching) && (
            <p>
              <button type="button" className="link-button" disabled={busy} onClick={changeColumns}>
                {text('columnMatch.change')}
              </button>
            </p>
          )}
          {preview && current && (
            <>
              <p role="status">
                {text('openingFile.summary', {
                  total: count(preview.counts.total),
                  new: count(preview.counts.new),
                  existing: count(preview.counts.existing),
                  empty: count(preview.counts.empty),
                  notBooked: count(preview.counts.notBooked),
                  invalid: count(preview.counts.invalid),
                })}
              </p>
              <LeftOut headerRow={preview.headerRow} totals={preview.totals} remembered={preview.remembered} />
              {preview.counts.rounded > 0 && <p className="muted">{text('openingFile.rounded', { count: count(preview.counts.rounded) })}</p>}
              {(preview.counts.invalid > 0 || preview.counts.new === 0) && (
                <Banner role="alert">{text(preview.counts.invalid > 0 ? 'openingFile.blocked' : 'openingFile.nothing')}</Banner>
              )}
              {offered && (
                <p>
                  {text('openingFile.warehouse.offer', { warehouse: `${offered.code} ${offered.name}` })}{' '}
                  <button type="button" className="journal-button" disabled={busy} onClick={() => void takeWarehouse(offered.id)}>
                    {text('openingFile.warehouse.use', { warehouse: offered.code })}
                  </button>
                </p>
              )}
              {preview.warehouses.length > 0 && <WarehouseTotals warehouses={preview.warehouses} currency={preview.currency} />}
              {created.length > 0 && (
                <Banner>
                  <span className="series-names">
                    {text('openingFile.newSeries', {
                      list: firstOf(
                        created.map(({ series, product }) => `${series} (${product})`),
                        NAMED_SERIES,
                        NAMED_LENGTH,
                        1,
                      ),
                    })}
                  </span>
                </Banner>
              )}
              {withoutName.length > 0 && (
                <Banner>
                  {text('openingFile.seriesWithoutName', {
                    count: count(withoutName.length),
                    series: withoutName[0].characteristic!,
                    rows: firstOf(withoutName.map((row) => String(row.row)), NAMED_SERIES, NAMED_LENGTH, 1),
                  })}
                </Banner>
              )}
              {reopened > 0 && preview.counts.invalid === 0 && (
                <>
                  <Banner>{text('openingFile.countAgain.note', { count: count(reopened) })}</Banner>
                  <label className="check">
                    <input
                      type="checkbox"
                      checked={countedAgain}
                      disabled={busy}
                      onChange={(event) => setCountedOn(event.target.checked ? key : null)}
                    />
                    {text('openingFile.countAgain.tick')}
                  </label>
                </>
              )}
              <FileRows key={current.key} rows={preview.rows} currency={preview.currency} />
              {preview.notInFileCount > 0 && (
                <NotInFile products={preview.notInFile} count={preview.notInFileCount} rows={preview.rows} />
              )}
            </>
          )}
        </>
      )}
    </section>
  )
}
