import { useEffect, useRef, useState } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../../auth/apiFetch'
import { useAuth } from '../../auth/AuthProvider'
import { can } from '../../auth/session'
import { SessionError } from '../../auth/sessionHold'
import { Close, FileIcon, UploadIcon, WarningIcon } from '../../components/icons'
import { useWindowState } from '../../components/windowContext'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { formatPercent, formatQuantity } from '../../i18n/format'
import { message, type MessageKey } from '../../i18n/locale'
import { referenceOf } from '../../i18n/useProblemTitle'
import type { HeaderProblem } from '../../import/api'
import { ColumnMatch, useColumnMatchText } from '../../import/ColumnMatch'
import { LeftOut, leftOutCount } from '../../import/LeftOut'
import { choiceOf, newMatch, type Match } from '../../import/match'
import { addDecimals } from '../../journal/decimal'
import { ProblemError } from '../../metadata/api'
import { useRecordRefusal } from '../../metadata/useRecordRefusal'
import { heavyReadRefusal } from '../../reporting/heavyRead'
import { useVatPayerToday } from '../../sales/useVatPayerToday'
import { useCompanyDate } from '../../today'
import { useUnsavedChanges } from '../../unsaved'
import { defaultVatRate, useVatRates } from '../vatRateField'
import {
  countPriceParts,
  downloadPriceTemplate,
  loadPriceFile,
  lookPriceFile,
  PriceFileRefusal,
  type PriceFileDraft,
  type PriceFileParts,
  type PriceFileRow,
  type PriceFileRowError,
  type PriceFileSize,
} from './priceFileApi'

/** The server's bound on the body; a larger file is not sent. */
const MAX_BYTES = 2 * 1024 * 1024

const TYPES: Record<string, string> = {
  csv: 'text/csv',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
}

/* What the server says about a file is found by the `code`, never by its English sentence. */
const ROW_ERRORS: Record<string, MessageKey> = {
  'catalog.price_file.code_required': 'priceSetting.file.row.codeRequired',
  'catalog.price_file.price_invalid': 'priceSetting.file.row.priceInvalid',
  'catalog.price_file.price_ambiguous': 'priceSetting.file.row.priceAmbiguous',
  'catalog.price_file.product_unknown': 'priceSetting.file.row.productUnknown',
  'catalog.price_file.product_marked': 'priceSetting.file.row.productMarked',
  'metadata.import_cell_not_text': 'import.row.notText',
  'metadata.import_code_two_ways': 'import.row.codeTwoWays',
  'metadata.import_cell_without_header': 'import.row.noHeader',
  'metadata.import_cell_formula': 'import.row.formula',
  'metadata.import_cell_error': 'import.row.cellError',
  'metadata.import_cell_characters': 'import.row.characters',
}

const REFUSALS: Record<string, MessageKey> = {
  'metadata.import_type_unsupported': 'import.refusal.type',
  'metadata.import_file_unreadable': 'import.refusal.type',
  'metadata.import_active_content': 'import.refusal.type',
  'metadata.import_not_utf8': 'import.refusal.notUtf8',
  'metadata.import_file_empty': 'import.refusal.empty',
  'metadata.limit_exceeded': 'import.refusal.tooLarge',
  'metadata.import_busy': 'import.refusal.busy',
  'metadata.import_running': 'priceSetting.file.refusal.running',
  'catalog.price_file.no_prices': 'priceSetting.file.refusal.noPrices',
}

const BOUNDS: Record<string, MessageKey> = {
  rows: 'priceSetting.file.refusal.rows',
  columns: 'import.refusal.columns',
  cell: 'import.refusal.cell',
}

const HEADERS: Record<string, MessageKey> = {
  unknown: 'priceSetting.file.header.unknown',
  repeated: 'import.header.repeated',
  missing: 'priceSetting.file.header.missing',
  ambiguous: 'priceSetting.file.header.ambiguous',
}

/** The columns that say which product a row is; every other field is a price. */
const NAMING = ['', '-', 'Kod', 'Ad']

/** Whether nothing was saved: the server answered so, or the session stopped the load. Anything else may have made the draft. */
const nothingSaved = (cause: unknown) =>
  cause instanceof ForbiddenError || cause instanceof SessionError || (cause instanceof ProblemError && cause.status < 500)

type Chosen = { name: string; bytes: ArrayBuffer; type: string }

/**
 * A file of new prices (ERPCO-642). Loading writes no price: it makes one draft document, which opens for checking. A file with
 * anything wrong saves nothing, and its bad rows are listed.
 */
export function PriceFileLoad({ onClose, onLoaded }: { onClose: (unsure: boolean) => void; onLoaded: (id: string) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { shown } = useWindowState()
  const refusal = useRecordRefusal()
  const { user } = useAuth()
  // The template is the price list itself, so it takes the download's two rights.
  const mayDownload = can(user, 'catalog.read') && can(user, 'reporting.export')
  // A shelf price typed into the file would have VAT added a second time, so a payer is told before choosing it.
  const payer = useVatPayerToday()
  const rates = useVatRates(payer === true)
  const { today } = useCompanyDate()
  const [templateFailure, setTemplateFailure] = useState<{ cause: unknown } | null>(null)
  // Null until it is read, or when it cannot be: the one template is offered then.
  const [parts, setParts] = useState<PriceFileParts | null>(null)
  const [counted, setCounted] = useState(0)
  const [file, setFile] = useState<Chosen | null>(null)
  const [fault, setFault] = useState<MessageKey | null>(null)
  const [loading, setLoading] = useState(false)
  const [failed, setFailed] = useState<{ cause: unknown } | null>(null)
  // No answer: the draft may have been made, and a second load would make a second one. Only closing the dialog ends this.
  const [unsure, setUnsure] = useState(false)
  // Which column is which, asked once the server does not know the headers.
  const [match, setMatch] = useState<Match | null>(null)
  // The draft is made, and rows were left out or columns read as before: that is said before the draft opens.
  const [made, setMade] = useState<PriceFileDraft | null>(null)
  const matchText = useColumnMatchText()
  const picks = useRef(0)
  const sending = useRef(false)
  const picker = useRef<HTMLInputElement>(null)

  useUnsavedChanges(loading)

  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const number = (value: number) => formatQuantity(String(value), format)

  async function choose(picked: File) {
    if (unsure) return
    const id = ++picks.current
    setFile(null)
    setFailed(null)
    setFault(null)
    setMatch(null)
    const type = TYPES[picked.name.split('.').pop()!.toLowerCase()]
    if (!type) return setFault('import.refusal.type')
    if (picked.size > MAX_BYTES) return setFault('import.refusal.tooLarge')
    try {
      const bytes = await picked.arrayBuffer()
      if (picks.current === id) setFile({ name: picked.name, type, bytes })
    } catch {
      if (picks.current === id) setFault('import.refusal.type')
    }
  }

  useEffect(() => {
    if (!mayDownload) return
    const abort = new AbortController()
    countPriceParts(abort.signal).then(
      (read) => !abort.signal.aborted && setParts(read),
      () => {},
    )
    return () => abort.abort()
  }, [mayDownload, counted])

  async function template(part?: number) {
    setTemplateFailure(null)
    try {
      await downloadPriceTemplate(part)
    } catch (cause) {
      setTemplateFailure({ cause })
      // The products became fewer: the buttons were made from an old count.
      if (cause instanceof ProblemError && cause.code === 'catalog.price_file.part') setCounted((times) => times + 1)
    }
  }

  async function load(chosen: Chosen) {
    if (sending.current) return
    sending.current = true
    setFailed(null)
    setLoading(true)
    try {
      const draft = await loadPriceFile(chosen, match ? choiceOf(match) : undefined)
      if (leftOutCount(draft) > 0 || draft.remembered) setMade(draft)
      else onLoaded(draft.id)
    } catch (cause) {
      // Unknown headers are matched on screen; where the columns cannot be read, the refusal names them.
      const found =
        !match && cause instanceof PriceFileRefusal && cause.code === 'metadata.import_header_invalid'
          ? await lookPriceFile(chosen, intl.locale.split('-')[0]).then(newMatch).catch(() => null)
          : null
      if (found) setMatch(found)
      else {
        setFailed({ cause })
        if (!nothingSaved(cause)) setUnsure(true)
      }
    } finally {
      sending.current = false
      setLoading(false)
    }
  }

  /** The columns before the load: ones remembered wrongly would otherwise load every time without a question. */
  async function openColumns(chosen: Chosen) {
    if (sending.current) return
    const id = picks.current
    setFailed(null)
    try {
      const found = newMatch(await lookPriceFile(chosen, intl.locale.split('-')[0]))
      if (picks.current === id && !sending.current) setMatch((latest) => latest ?? found)
    } catch (cause) {
      if (picks.current === id && !sending.current) setFailed({ cause })
    }
  }

  function headerProblem({ column, header, field, problem }: HeaderProblem): string {
    const name = header || field || text('import.columnNumber', { number: column ?? '' })
    return text(Object.hasOwn(HEADERS, problem) ? HEADERS[problem] : 'priceSetting.file.header.unknown', { name })
  }

  /** A file over one document: how large it is, and how to split it. */
  function tooLarge(size: PriceFileSize): string[] {
    const lists = number(size.listsPerFile)
    return [
      text('priceSetting.file.size', {
        prices: number(size.prices),
        rows: number(size.rows),
        lists: number(size.lists),
        maxPrices: number(size.maxPrices),
        maxLists: number(size.maxLists),
      }),
      size.rowsPerFile
        ? text('priceSetting.file.split', { rows: number(size.rowsPerFile), lists })
        : text('priceSetting.file.splitColumns', { lists }),
    ]
  }

  /** Why the file was refused as a whole; one line for each thing wrong. */
  function refused(cause: unknown): string[] {
    // The session check's own sentence is English and for nobody to read.
    if (cause instanceof SessionError) return [text('problem.generic')]
    if (cause instanceof PriceFileRefusal) {
      if (cause.code === 'metadata.import_header_invalid' && cause.columns.length > 0) return cause.columns.map(headerProblem)
      if (cause.code === 'metadata.import_rows_invalid') {
        const all = text('priceSetting.file.rowsRefused', { invalid: number(cause.invalid) })
        const shownRows = cause.rows.length
        return [
          all,
          ...(shownRows < cause.invalid ? [text('priceSetting.file.rowsShown', { shown: number(shownRows) })] : []),
          ...(cause.size ? tooLarge(cause.size) : []),
        ]
      }
      if (cause.code === 'catalog.price_file.too_large' && cause.size) return tooLarge(cause.size)
      if (cause.code === 'metadata.import_limit_exceeded') {
        const bound = cause.bound
        return bound && Object.hasOwn(BOUNDS, bound.name)
          ? [text(BOUNDS[bound.name], { max: number(bound.max) })]
          : [text('import.refusal.unpacked')]
      }
      if (cause.code && Object.hasOwn(REFUSALS, cause.code)) return [text(REFUSALS[cause.code])]
    }
    return [refusal.text(cause)]
  }

  /** The template is the "today's prices" file, so a refused download reads as that link's does. */
  function templateRefused(cause: unknown): string {
    if (cause instanceof ProblemError && cause.status === 413) return text('export.tooLarge')
    // Only the download answers this, and it is no PriceFileRefusal.
    if (cause instanceof ProblemError && cause.code === 'catalog.price_file.part') return text('priceSetting.file.refusal.part')
    const heavy = heavyReadRefusal(cause)
    return heavy ? text(heavy) : refused(cause).join(' ')
  }

  /** A code this bundle has no words for keeps the server's sentence and the code. What the cell holds follows. */
  function rowError(error: PriceFileRowError, own: number): string {
    const said = rowFault(error, own)
    // A number that is a code as it stands may be that one too. What is meant by a price is in its sentence, and is no code.
    const codes =
      error.code === 'catalog.price_file.price_ambiguous'
        ? []
        : [...(error.code === 'metadata.import_code_two_ways' && error.typed ? [error.typed] : []), ...(error.meant ?? [])]
    return [
      said,
      ...(error.typed ? [text('import.row.typed', { value: error.typed })] : []),
      ...(codes.length ? [text('import.row.lostZeros', { codes: codes.join(', ') })] : []),
    ].join(' ')
  }

  function rowFault(error: PriceFileRowError, own: number): string {
    if (error.code === 'metadata.import_duplicate_row') {
      const others = (error.rows ?? []).filter((row) => row !== own)
      return text('priceSetting.file.row.duplicate', { rows: (others.length > 0 ? others : (error.rows ?? [])).join(', ') })
    }
    if (error.code === 'catalog.price_file.price_ambiguous') {
      const [whole = '', fraction = ''] = error.meant ?? []
      return text(ROW_ERRORS[error.code], { whole, fraction: formatQuantity(fraction, format) })
    }
    return Object.hasOwn(ROW_ERRORS, error.code) ? text(ROW_ERRORS[error.code]) : `${error.message} (${error.code})`
  }

  const close = () => {
    // A draft that was made is in the list, opened or not.
    if (!loading) onClose(unsure || made !== null)
  }

  // In a window that is not on screen the dialog waits (GH #477).
  if (!shown) return null

  const standard = Array.isArray(rates) ? rates.find((rate) => rate.code === defaultVatRate(rates, today)) : undefined
  const percent = standard && Number(standard.percent) > 0 ? String(standard.percent) : null

  const unmatched = match
    ? [
        ...matchText.problems(match),
        ...(Object.values(match.matching.columns).every((field) => NAMING.includes(field))
          ? [text('columnMatch.problem.noPrice')]
          : []),
      ]
    : []

  const rows: PriceFileRow[] = failed?.cause instanceof PriceFileRefusal ? failed.cause.rows : []
  const lines = fault
    ? [text(fault)]
    : !failed
      ? []
      : unsure
        ? [text('priceSetting.file.unknown') + referenceOf(failed.cause)]
        : failed.cause instanceof SessionError && failed.cause.told
          ? []
          : refused(failed.cause)

  return (
    <ModalOverlay
      className="modal-overlay"
      isOpen
      isKeyboardDismissDisabled={loading}
      onOpenChange={(open) => !open && close()}
    >
      <Modal className={rows.length > 0 || match ? 'modal selection import wide' : 'modal selection import'}>
        <Dialog className="modal-dialog selection-dialog">
          <div className="selection-window" onChange={(event) => event.stopPropagation()}>
            <div className="selection-title">
              <Heading slot="title">{text('priceSetting.file.title')}</Heading>
              {!loading && (
                <Button className="selection-close" aria-label={text('select.close')} onPress={close}>
                  <Close />
                </Button>
              )}
            </div>

            <div className="import-body">
              {made ? (
                <div role="status">
                  <p>{text('priceSetting.file.made')}</p>
                  <LeftOut headerRow={made.headerRow} totals={made.totals} remembered={made.remembered} />
                </div>
              ) : (
                <>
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
                  <p>{text('priceSetting.file.intro')}</p>
                  {payer === true && (
                    <p>
                      {text('priceSetting.file.vat')}
                      {percent &&
                        ` ${text('priceSetting.file.vatExample', {
                          rate: formatPercent(percent, format),
                          gross: number(Number(addDecimals(['100', percent]))),
                        })}`}
                    </p>
                  )}
                  {mayDownload && (
                    <>
                      {parts && parts.files > 1 ? (
                        <>
                          <p>
                            {text('priceSetting.file.parts', {
                              count: number(parts.products),
                              rows: number(parts.rowsPerFile),
                              files: number(parts.files),
                            })}
                          </p>
                          <p className="opening-templates">
                            {Array.from({ length: parts.files }, (_, index) => index + 1).map((part) => (
                              <Button
                                key={part}
                                className="journal-button"
                                isDisabled={loading}
                                onPress={() => void template(part)}
                              >
                                {text('priceSetting.file.part', { part: number(part), files: number(parts.files) })}
                              </Button>
                            ))}
                          </p>
                        </>
                      ) : (
                        <p className="import-link">
                          <Button className="link-button" isDisabled={loading} onPress={() => void template()}>
                            {text('import.template')}
                          </Button>
                        </p>
                      )}
                      <p className="muted import-hint">{text('priceSetting.file.templateHint')}</p>
                      {templateFailure && (
                        <p role="alert" className="error">
                          {templateRefused(templateFailure.cause)}
                        </p>
                      )}
                    </>
                  )}
                  {lines.length > 0 && (
                    <div role="alert" className="state-error import-problem">
                      <WarningIcon />
                      <div>
                        {lines.map((line) => (
                          <div key={line}>{line}</div>
                        ))}
                      </div>
                    </div>
                  )}
                  <p className="import-step">
                    <Button className="journal-button import-pick" isDisabled={loading || unsure} onPress={() => picker.current?.click()}>
                      <UploadIcon />
                      {text('import.choose')}
                    </Button>
                    {file && (
                      <span className="import-picked">
                        <FileIcon />
                        <strong>{file.name}</strong>
                      </span>
                    )}
                    {file && !match && !loading && !unsure && (
                      <Button className="link-button" onPress={() => void openColumns(file)}>
                        {text('columnMatch.change')}
                      </Button>
                    )}
                  </p>
                  <p className="muted import-hint">{text('priceSetting.file.limit')}</p>
                  {loading && (
                    <p role="status" className="import-busy">
                      {text('import.loading')}
                    </p>
                  )}
                  {match && file && (
                    <ColumnMatch
                      match={match}
                      onChange={(change) => setMatch((latest) => latest && change(latest))}
                      relook={(choice) => lookPriceFile(file, intl.locale.split('-')[0], choice)}
                      problems={unmatched}
                      disabled={loading || unsure}
                    />
                  )}
                  {rows.length > 0 && (
                    <div className="import-rows">
                      <table aria-label={text('import.rows')}>
                        <thead>
                          <tr>
                            <th>{text('import.column.row')}</th>
                            <th>{text('journal.column.product')}</th>
                            <th>{text('import.column.reason')}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {rows.map((row) => (
                            <tr key={row.row} className="import-invalid">
                              <td className="import-number" data-label={text('import.column.row')}>
                                {row.row}
                              </td>
                              <td data-label={text('journal.column.product')}>
                                {[row.productCode, row.productName].filter(Boolean).join(' · ')}
                              </td>
                              <td className="import-reasons">
                                {row.errors.map((error, index) => (
                                  <div key={index}>
                                    {error.column ? (
                                      <b>{`${error.header || text('import.columnNumber', { number: error.column })}: `}</b>
                                    ) : null}
                                    {rowError(error, row.row)}
                                  </div>
                                ))}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </>
              )}
            </div>

            <div className="selection-foot">
              <div className="selection-answers">
                <Button className="journal-button" isDisabled={loading} onPress={close}>
                  {text(unsure || made ? 'form.close' : 'journal.confirm.cancel')}
                </Button>
                {made ? (
                  <Button className="journal-button primary" autoFocus onPress={() => onLoaded(made.id)}>
                    {text('priceSetting.file.open')}
                  </Button>
                ) : (
                  <Button
                    className="journal-button primary"
                    isDisabled={loading || !file || unsure || unmatched.length > 0}
                    onPress={() => file && void load(file)}
                  >
                    {text('import.load')}
                  </Button>
                )}
              </div>
            </div>
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
