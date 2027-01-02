import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { ForbiddenError, wasNotSent } from '../auth/apiFetch'
import { SessionError } from '../auth/sessionHold'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useScreenLink } from '../components/screenLinks'
import { Close, FileIcon, UploadIcon, WarningIcon } from '../components/icons'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { referenceOf } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { EntityDefinition } from '../metadata/types'
import { useUnsavedChanges } from '../unsaved'
import {
  downloadImportTemplate,
  ImportRefusal,
  lookImportFile,
  sendImportFile,
  type ImportEntity,
  type ImportReport,
  type ImportUpload,
} from './api'
import { ColumnMatch, useColumnMatchText } from './ColumnMatch'
import { ImportTable } from './ImportTable'
import { LeftOut, leftOutCount } from './LeftOut'
import { choiceOf, newMatch, rowsOf, type Match } from './match'
import { useImportText } from './text'

/** The server's bound on the body; a larger file is not sent. */
const MAX_BYTES = 2 * 1024 * 1024

const TYPES: Record<string, string> = {
  csv: 'text/csv',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
}

/** `match` is what the person said about the columns; a file without it is read by its headers. */
type Chosen = ImportUpload & { name: string; match?: Match }

/** A word of the file that is none of its field's choices. */
const hasUnknownWord = (report: ImportReport) =>
  report.rows.some((row) => row.errors.some((error) => error.typed && error.allowed?.length))

/** How many rows of the file were read: those of one party are answered as one. */
const rowsRead = (report: ImportReport) => report.rows.reduce((sum, row) => sum + 1 + (row.repeats ?? 0), 0)

type Step =
  | { at: 'choose'; name?: string; refusal?: unknown; fault?: MessageKey }
  | { at: 'checking'; name: string }
  /** Which column is which; `refusal` is why the last check with it was refused. */
  | { at: 'match'; file: Chosen & { match: Match }; refusal?: unknown }
  /** `failure` is a load that was refused before anything was written; `refused` marks rows the load itself found bad. */
  | { at: 'preview' | 'loading'; file: Chosen; report: ImportReport; refused?: boolean; failure?: unknown }
  | { at: 'done'; name: string; report: ImportReport }
  | { at: 'stopped'; file: Chosen; cause: unknown }

/** Whether nothing was written: the server answered so, or the session stopped the load. Anything else may have left rows. */
const nothingWritten = (cause: unknown) =>
  wasNotSent(cause) ||
  cause instanceof ForbiddenError ||
  cause instanceof SessionError ||
  (cause instanceof ProblemError && cause.status < 500)

/** A file of cards carries no debts: the page that takes them, as a link for a member who has it (decision 225). */
function DebtsElsewhere() {
  const intl = useIntl()
  const go = useScreenLink()('cash.openingMoney')
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const page = `${text('nav.section.cash')} > ${text('nav.item.openingMoney')}`
  const link = go ? (
    <Button className="link-button" onPress={go}>
      {page}
    </Button>
  ) : (
    page
  )
  return (
    <p>
      {text('import.debtsElsewhere')} {link}
    </p>
  )
}

/** What is wrong with the file or the load, in red with its mark. */
function Problem({ children }: { children: ReactNode }) {
  return (
    <div role="alert" className="state-error import-problem">
      <WarningIcon />
      <div>{children}</div>
    </div>
  )
}

/**
 * Products, customers or suppliers from a file. A chosen file is checked at once and nothing is written; "Load" creates the new
 * rows, and is off while any row is bad. Records that exist are never changed, but a customer can become a supplier too.
 */
export function RecordImport({
  entity,
  definition,
  back = 'import.back',
  debtFile,
  onClose,
}: {
  entity: ImportEntity
  definition: EntityDefinition
  /** Where the button after a load leads. */
  back?: MessageKey
  /** The file of debts this was opened from: it is checked at once, and rows of one party are one card (decision 226). */
  debtFile?: ImportUpload & { name: string }
  /** `wrote` says the list may have new records. */
  onClose: (wrote: boolean) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { shown: onScreen } = useWindowState()
  const { refused } = useImportText(entity, definition)
  const [step, setStep] = useState<Step>(debtFile ? { at: 'checking', name: debtFile.name } : { at: 'choose' })
  const [asking, setAsking] = useState(false)
  const [templateFailure, setTemplateFailure] = useState<unknown>(null)
  const wrote = useRef(false)
  const checking = useRef<AbortController | null>(null)
  const picker = useRef<HTMLInputElement>(null)
  const loading = step.at === 'loading'
  const repeats = debtFile !== undefined
  const matchText = useColumnMatchText()
  const language = intl.locale.split('-')[0]

  // Closing the app or the company while rows are being written would hide how far it came.
  useUnsavedChanges(loading)

  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const number = (value: number) => formatQuantity(String(value), format)

  /** What the columns would be; nothing when that cannot be read, and what was said before stands. */
  const look = (file: Chosen, signal?: AbortSignal) =>
    lookImportFile(entity, file, language, undefined, signal)
      .then(newMatch)
      .catch(() => null)

  async function check(file: Chosen) {
    setStep({ at: 'checking', name: file.name })
    await read(file)
  }

  async function read(file: Chosen) {
    checking.current?.abort()
    const abort = new AbortController()
    checking.current = abort
    const { match } = file
    try {
      const report = await sendImportFile(entity, file, false, abort.signal, match && choiceOf(match), repeats)
      // Words nothing explains are asked once; after that the rows say which are left.
      if (!match && hasUnknownWord(report)) {
        const found = await look(file, abort.signal)
        if (abort.signal.aborted) return
        if (found?.look.words.some((word) => !word.value)) {
          setStep({ at: 'match', file: { ...file, match: found } })
          return
        }
      }
      if (!abort.signal.aborted) setStep({ at: 'preview', file, report })
    } catch (cause) {
      if (abort.signal.aborted) return
      if (match) {
        setStep({ at: 'match', file: { ...file, match }, refusal: cause })
        return
      }
      if (cause instanceof ImportRefusal && cause.code === 'metadata.import_header_invalid') {
        const found = await look(file, abort.signal)
        if (abort.signal.aborted) return
        if (found) {
          setStep({ at: 'match', file: { ...file, match: found } })
          return
        }
      }
      setStep({ at: 'choose', name: file.name, refusal: cause })
    }
  }

  useEffect(() => {
    // Only the file goes on: what was said about its columns was said of debts.
    if (debtFile) void read({ name: debtFile.name, type: debtFile.type, bytes: debtFile.bytes })
    return () => checking.current?.abort()
    // The file it was opened with is checked once.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  /** From the checked file back to its columns. */
  async function changeColumns(file: Chosen, report: ImportReport) {
    checking.current?.abort()
    const abort = new AbortController()
    checking.current = abort
    if (file.match) {
      setStep({ at: 'match', file: { ...file, match: file.match } })
      return
    }
    setStep({ at: 'checking', name: file.name })
    try {
      const found = newMatch(await lookImportFile(entity, file, language, undefined, abort.signal))
      if (!abort.signal.aborted) setStep({ at: 'match', file: { ...file, match: found } })
    } catch (cause) {
      if (!abort.signal.aborted) setStep({ at: 'preview', file, report, failure: cause })
    }
  }

  async function choose(picked: File) {
    const type = TYPES[picked.name.split('.').pop()!.toLowerCase()]
    const fault = !type ? 'import.refusal.type' : picked.size > MAX_BYTES ? 'import.refusal.tooLarge' : null
    if (fault) {
      checking.current?.abort()
      setStep({ at: 'choose', name: picked.name, fault })
      return
    }

    let bytes: ArrayBuffer
    try {
      bytes = await picked.arrayBuffer()
    } catch {
      setStep({ at: 'choose', name: picked.name, fault: 'import.refusal.type' })
      return
    }
    await check({ name: picked.name, type, bytes })
  }

  async function load(file: Chosen, report: ImportReport) {
    setAsking(false)
    setStep({ at: 'loading', file, report })
    try {
      const done = await sendImportFile(entity, file, true, undefined, file.match && choiceOf(file.match), repeats)
      wrote.current = true
      setStep({ at: 'done', name: file.name, report: done })
    } catch (cause) {
      if (cause instanceof ImportRefusal && cause.code === 'metadata.import_rows_invalid' && cause.report) {
        const { headerRow, totals, remembered } = report
        setStep({ at: 'preview', file, report: { ...cause.report, headerRow, totals, remembered }, refused: true })
      } else if (nothingWritten(cause)) {
        // A session that is gone says so itself.
        const failure = cause instanceof SessionError && cause.told ? undefined : cause
        setStep({ at: 'preview', file, report, failure })
      } else {
        wrote.current = true
        setStep({ at: 'stopped', file, cause })
      }
    }
  }

  async function template() {
    setTemplateFailure(null)
    try {
      await downloadImportTemplate(entity, intl.locale.split('-')[0])
    } catch (cause) {
      setTemplateFailure(cause)
    }
  }

  const close = () => {
    if (!loading) onClose(wrote.current)
  }

  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  const table = step.at === 'preview' || step.at === 'loading' ? step.report : null
  const bad = table?.counts.invalid ?? 0
  const joining = table?.counts.role ?? 0
  // What a load writes: new cards, and cards that get a role.
  const fresh = (table?.counts.new ?? 0) + joining
  // Rows that will be loaded and have something to look at first.
  const warned = table?.rows.filter((row) => row.outcome === 'new' && row.warnings?.length).length ?? 0
  const off: MessageKey | null = !table
    ? null
    : bad > 0
      ? 'import.off.bad'
      : table.rows.length === 0
        ? 'import.off.noRows'
        : fresh === 0
          ? 'import.off.nothingNew'
          : null
  const refusedRows = step.at === 'preview' && step.refused
  const unmatched = step.at === 'match' ? matchText.problems(step.file.match) : []
  // Opened from the debt file, the person is on the debts' own page already.
  const debtsElsewhere = entity !== 'product' && back !== 'debtFile.backToDebts' && <DebtsElsewhere />
  const changeMatch = (change: (match: Match) => Match) =>
    setStep((now) => (now.at === 'match' ? { ...now, file: { ...now.file, match: change(now.file.match) } } : now))

  const another = (
    <Button className="link-button import-another" isDisabled={loading} onPress={() => picker.current?.click()}>
      {text('import.another')}
    </Button>
  )
  const fileLine = (name: string, rows?: number) => (
    <p className="import-file">
      <FileIcon />
      <strong>{name}</strong>
      {rows !== undefined && <span className="muted">{text('import.rowCount', { count: number(rows) })}</span>}
      {(step.at === 'preview' || step.at === 'loading' || step.at === 'match') && another}
      {step.at === 'preview' && (
        <Button className="link-button" onPress={() => void changeColumns(step.file, step.report)}>
          {text('columnMatch.change')}
        </Button>
      )}
    </p>
  )

  return (
    <>
      <ModalOverlay
        className="modal-overlay"
        isOpen
        isKeyboardDismissDisabled={loading}
        onOpenChange={(open) => !open && close()}
      >
        <Modal
          className={table || step.at === 'done' || step.at === 'match' ? 'modal selection import wide' : 'modal selection import'}
        >
          <Dialog className="modal-dialog selection-dialog">
            <div className="selection-window" onChange={(event) => event.stopPropagation()}>
              <div className="selection-title">
                <Heading slot="title">{text(`import.title.${entity}`)}</Heading>
                {!loading && (
                  <Button className="selection-close" aria-label={text('select.close')} onPress={close}>
                    <Close />
                  </Button>
                )}
              </div>

              <div className="import-body">
                {/* The browser words its own file button in its own language, so the input is hidden behind one of ours. */}
                <input
                  ref={picker}
                  className="visually-hidden"
                  type="file"
                  accept=".xlsx,.csv"
                  tabIndex={-1}
                  aria-label={text('import.choose')}
                  onChange={(event) => {
                    const picked = event.target.files?.[0]
                    // Cleared, so the same file can be chosen again once it is corrected.
                    event.target.value = ''
                    if (picked) void choose(picked)
                  }}
                />

                {step.at === 'choose' && (
                  <>
                    <p>{text('import.intro')}</p>
                    <h3>{text('import.step.template')}</h3>
                    <p className="import-link">
                      <Button className="link-button" onPress={() => void template()}>
                        {text('import.template')}
                      </Button>
                    </p>
                    <p className="muted import-hint">{text('import.templateHint')}</p>
                    {templateFailure !== null && (
                      <p role="alert" className="error">
                        {refused(templateFailure).join(' ')}
                      </p>
                    )}
                    <h3>{text('import.step.file')}</h3>
                    {(step.fault || step.refusal !== undefined) && (
                      <Problem>
                        {(step.fault ? [text(step.fault)] : refused(step.refusal)).map((line) => (
                          <div key={line}>{line}</div>
                        ))}
                      </Problem>
                    )}
                    <p className="import-step">
                      <Button className="journal-button import-pick" onPress={() => picker.current?.click()}>
                        <UploadIcon />
                        {text('import.choose')}
                      </Button>
                      {step.name !== undefined && (
                        <span className="import-picked">
                          <FileIcon />
                          <strong>{step.name}</strong>
                        </span>
                      )}
                    </p>
                    <p className="muted import-hint">{text('import.limit')}</p>
                    <p className="muted import-note">{text(`import.unchanged.${entity}`)}</p>
                  </>
                )}

                {step.at === 'checking' && (
                  <p role="status" className="import-busy">
                    {text('import.checking')}
                  </p>
                )}

                {step.at === 'match' && (
                  <>
                    {fileLine(step.file.name, rowsOf(step.file.match))}
                    {step.refusal !== undefined && (
                      <Problem>
                        {refused(step.refusal).map((line) => (
                          <div key={line}>{line}</div>
                        ))}
                      </Problem>
                    )}
                    <ColumnMatch
                      match={step.file.match}
                      onChange={changeMatch}
                      relook={(choice) => lookImportFile(entity, step.file, language, choice)}
                      problems={unmatched}
                    >
                      {debtsElsewhere}
                    </ColumnMatch>
                  </>
                )}

                {(step.at === 'preview' || step.at === 'loading') && (
                  <>
                    {fileLine(step.file.name, rowsRead(step.report))}
                    {step.at === 'loading' && (
                      <p role="status" className="import-busy">
                        {text('import.loading')}
                      </p>
                    )}
                    {step.at === 'preview' && step.failure !== undefined && <Problem>{refused(step.failure).join(' ')}</Problem>}
                    <ImportTable entity={entity} definition={definition} report={step.report} loaded={false}>
                      <LeftOut headerRow={step.report.headerRow} totals={step.report.totals} remembered={step.report.remembered} />
                      {bad > 0 && <Problem>{text(refusedRows ? 'import.banner.refused' : 'import.banner.bad')}</Problem>}
                      {warned > 0 && (
                        <p role="status" className="import-warned">
                          <WarningIcon />
                          {text(entity === 'product' ? 'import.banner.warned' : 'import.banner.warnedParty', { count: number(warned) })}
                        </p>
                      )}
                    </ImportTable>
                  </>
                )}

                {step.at === 'done' && (
                  <>
                    <h3>{text('import.done')}</h3>
                    {fileLine(step.name, rowsRead(step.report))}
                    <ImportTable entity={entity} definition={definition} report={step.report} loaded>
                      {debtsElsewhere}
                      <LeftOut headerRow={step.report.headerRow} totals={step.report.totals} remembered={step.report.remembered} />
                    </ImportTable>
                  </>
                )}

                {step.at === 'stopped' && (
                  <>
                    {fileLine(step.file.name)}
                    <Problem>{text('import.banner.stopped') + referenceOf(step.cause)}</Problem>
                  </>
                )}
              </div>

              <div className="selection-foot">
                {/* A button that is off says why. */}
                {off && step.at === 'preview' && <p className="import-off">{text(off)}</p>}
                <div className="selection-answers">
                  {step.at === 'done' ? (
                    <Button className="journal-button primary" autoFocus onPress={close}>
                      {text(back)}
                    </Button>
                  ) : step.at === 'stopped' ? (
                    <>
                      <Button className="journal-button" onPress={close}>
                        {text('form.close')}
                      </Button>
                      <Button className="journal-button primary" onPress={() => void check(step.file)}>
                        {text('import.checkAgain')}
                      </Button>
                    </>
                  ) : (
                    <>
                      <Button className="journal-button" isDisabled={loading} onPress={close}>
                        {text('journal.confirm.cancel')}
                      </Button>
                      {step.at === 'match' && (
                        <Button
                          className="journal-button primary"
                          isDisabled={unmatched.length > 0}
                          onPress={() => void check(step.file)}
                        >
                          {text('columnMatch.check', { count: rowsOf(step.file.match) })}
                        </Button>
                      )}
                      {table && (
                        <Button
                          className="journal-button primary"
                          isDisabled={loading || off !== null}
                          onPress={() => setAsking(true)}
                        >
                          {off ? text('import.load') : text('import.loadCount', { count: number(fresh) })}
                        </Button>
                      )}
                    </>
                  )}
                </div>
              </div>
            </div>
          </Dialog>
        </Modal>
      </ModalOverlay>
      {asking && step.at === 'preview' && (
        <ConfirmDialog
          title={intl.formatMessage(message(`import.confirm.${entity}`), { count: fresh })}
          details={[
            [text('import.detail.file'), step.file.name],
            [text('import.detail.create'), number(fresh - joining)],
            [text('import.detail.role'), joining > 0 ? number(joining) : null],
            [text('import.detail.skip'), number(step.report.counts.existing ?? 0)],
            [text('import.detail.leftOut'), leftOutCount(step.report) > 0 ? number(leftOutCount(step.report)) : null],
            [text(entity === 'product' ? 'import.detail.warned' : 'import.detail.warnedParty'), warned > 0 ? number(warned) : null],
          ]}
          message={text(joining > 0 ? 'import.confirm.onlyRole' : 'import.confirm.unchanged')}
          confirmLabel={text('journal.confirm.yes')}
          cancelLabel={text('journal.confirm.no')}
          // A load cannot be undone, so Enter does not say yes.
          onConfirm={() => void load(step.file, step.report)}
          onCancel={() => setAsking(false)}
        />
      )}
    </>
  )
}
