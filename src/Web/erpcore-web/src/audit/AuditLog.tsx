import { Fragment, useEffect, useId, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { moveRow } from '../components/arrowKeys'
import { LoadError } from '../components/states'
import { saveBlob } from '../download'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { startOfDay } from '../i18n/zone'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { PeriodPopover } from '../journal/JournalFilters'
import { ALL_TIME, type PeriodChoice, type PeriodRange } from '../journal/period'
import { useGrowingList } from '../journal/useJournal'
import { useReason } from '../i18n/useProblemTitle'
import { exportAuditEntries, listAuditEntries, listMembers, type AuditEntry, type AuditFilter, type Member } from './api'
import { fieldName, recordTypeLabels, recordTypeName, storedRecordType } from './names'
import { usePeriodRange } from '../today'

/**
 * The actions the company's log records; another one still shows in the list, under its own name. Failed sign-ins and lockouts know no
 * company, so they go to the global log, which this screen does not read.
 */
const ACTIONS: ReadonlyArray<[string, MessageKey]> = [
  ['Created', 'audit.action.created'],
  ['Updated', 'audit.action.updated'],
  ['Deleted', 'audit.action.deleted'],
  ['export', 'audit.action.export'],
  ['login', 'audit.action.login'],
  ['logout', 'audit.action.logout'],
  ['company_switch', 'audit.action.companySwitch'],
  ['token_refresh', 'audit.action.tokenRefresh'],
  ['refresh_denied', 'audit.action.refreshDenied'],
  ['sent', 'audit.action.invitationSent'],
  ['accepted', 'audit.action.invitationAccepted'],
  ['revoked', 'audit.action.revoked'],
  ['profile_updated', 'audit.action.profileUpdated'],
  ['logo_updated', 'audit.action.logoUpdated'],
  ['format_updated', 'audit.action.formatUpdated'],
  ['format_cleared', 'audit.action.formatCleared'],
  ['term_updated', 'audit.action.termUpdated'],
  ['timezone_updated', 'audit.action.timeZoneUpdated'],
  ['closed_updated', 'audit.action.closedUpdated'],
  ['lifetime_updated', 'audit.action.lifetimeUpdated'],
  ['legal_updated', 'audit.action.legalUpdated'],
  ['Erased', 'audit.action.erased'],
  ['revoked_all', 'audit.action.allSessionsRevoked'],
  ['worker_created', 'audit.action.workerCreated'],
  ['password_given', 'audit.action.passwordGiven'],
  ['password_chosen', 'audit.action.passwordChosen'],
  ['below_floor', 'audit.action.belowFloor'],
  ['order.transfer', 'audit.action.orderTransfer'],
  ['order.partsale', 'audit.action.orderPartSale'],
  ['advance.take', 'audit.action.advanceTake'],
  ['advance.giveback', 'audit.action.advanceGiveBack'],
  ['advance.undo', 'audit.action.advanceUndo'],
  ['advance.apply', 'audit.action.advanceApply'],
  ['advance.unapply', 'audit.action.advanceUnapply'],
]

/**
 * Two kinds of record store `revoked`: a withdrawn invitation and a member's ended sessions. A row says which; the filter asks
 * the server for both.
 */
const REVOKED: Partial<Record<string, MessageKey>> = {
  'identity.invitation': 'audit.action.invitationRevoked',
  'identity.session': 'audit.action.sessionsRevoked',
}

const FORMATS = [
  ['csv', 'CSV'],
  ['xlsx', 'XLSX'],
] as const

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** What the server stores in place of a personal value (`AuditCapture`). */
const PERSONAL = '[personal]'

type Fields = { entityType: string; entityId: string; userId: string; action: string }

const NO_FIELDS: Fields = { entityType: '', entityId: '', userId: '', action: '' }

/**
 * The days are cut at midnight on the company's clock, the one the list prints its times on. The server's `to` is excluded, so
 * the last chosen day ends where the next one starts.
 */
function toFilter(fields: Fields, range: PeriodRange, zone: string | undefined): AuditFilter {
  return {
    ...fields,
    from: range.from ? startOfDay(range.from, 0, zone) : null,
    to: range.to ? startOfDay(range.to, 1, zone) : null,
  }
}

/**
 * The audit log (item 6): who did what and when, one row each, opening to each changed field's old and new value. The web session carries no
 * permission list, so a user without `audit.entries.read` learns it from the server's 403 and gets only that answer.
 */
export function AuditLog() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useReason('audit.forbidden')
  const [period, setPeriod] = useState<PeriodChoice>(ALL_TIME)
  // What is typed, and what the list was asked for: the list and the export change only on "apply".
  const [typed, setTyped] = useState<Fields>(NO_FIELDS)
  const [applied, setApplied] = useState<Fields>(NO_FIELDS)
  const [userInvalid, setUserInvalid] = useState(false)
  const [members, setMembers] = useState<Member[] | null>(null)
  const [forbidden, setForbidden] = useState(false)
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState<{ text: string; busy: boolean; cause: unknown } | null>(null)
  const [open, setOpen] = useState<ReadonlySet<string>>(new Set())
  // The row the arrow keys are on.
  const [current, setCurrent] = useState<string | null>(null)
  const typesId = useId()

  const range = usePeriodRange(period)
  const backwards = range.from !== null && range.to !== null && range.from > range.to
  const filter = toFilter(applied, range, format.timeZone)
  const filtered = Object.values(filter).some(Boolean)

  const journal = useGrowingList<AuditEntry>(
    // A backwards period is never sent: the key stays apart from every real request and the loader answers nothing.
    backwards ? 'backwards' : JSON.stringify(filter),
    async (cursor, signal) => {
      if (backwards) return { rows: [], next: null }
      try {
        return await listAuditEntries(filter, cursor, signal)
      } catch (cause) {
        if (cause instanceof ForbiddenError) setForbidden(true)
        throw cause
      }
    },
    'audit.forbidden',
  )

  useEffect(() => {
    const abort = new AbortController()
    // Without the list a user is named by id and picked by typing it, so a refusal here is no error.
    listMembers(abort.signal).then(
      (list) => !abort.signal.aborted && setMembers(list),
      () => {},
    )
    return () => abort.abort()
  }, [])

  function apply(event: FormEvent) {
    event.preventDefault()
    const next = {
      entityType: storedRecordType(intl, typed.entityType.trim()),
      entityId: typed.entityId.trim(),
      userId: typed.userId.trim(),
      action: typed.action,
    }
    const invalid = next.userId !== '' && !GUID.test(next.userId)
    setUserInvalid(invalid)
    if (invalid) return
    setExportError(null)
    setApplied(next)
  }

  function clear() {
    setTyped(NO_FIELDS)
    setApplied(NO_FIELDS)
    setPeriod(ALL_TIME)
    setUserInvalid(false)
    setExportError(null)
  }

  /** Every entry about one record, whatever else was being filtered. */
  function showHistory(entry: AuditEntry) {
    const next = { ...NO_FIELDS, entityType: entry.entityType, entityId: entry.entityId }
    setTyped({ ...next, entityType: recordTypeName(intl, entry.entityType) })
    setApplied(next)
    setPeriod(ALL_TIME)
    setUserInvalid(false)
    setExportError(null)
  }

  function expand(id: string, expanded: boolean) {
    setOpen((now) => {
      const next = new Set(now)
      if (expanded) next.add(id)
      else next.delete(id)
      return next
    })
  }

  function onRowKey(event: KeyboardEvent<HTMLTableRowElement>, id: string) {
    // A key on the row's own button is the button's; one with Alt, Ctrl or Cmd is the browser's.
    if (event.target !== event.currentTarget || event.altKey || event.ctrlKey || event.metaKey || moveRow(event)) return
    if (event.key === 'ArrowRight') expand(id, true)
    else if (event.key === 'ArrowLeft') expand(id, false)
    else if (event.key === 'Enter') expand(id, !open.has(id))
    else return
    event.preventDefault()
  }

  async function download(extension: 'csv' | 'xlsx') {
    setExporting(true)
    setExportError(null)
    try {
      saveBlob(await exportAuditEntries(filter, extension), `audit-entries.${extension}`)
    } catch (cause) {
      // Waiting behind another large report is not a failed export (ERPCO-746).
      const busy = cause instanceof ProblemError && cause.code === 'app.report_busy'
      const text = busy ? reason(cause) : intl.formatMessage(message('audit.exportFailed'), { reason: reason(cause) })
      setExportError({ text, busy, cause })
    } finally {
      setExporting(false)
    }
  }

  const heading = (
    <div className="journal-heading">
      <h2>{intl.formatMessage(message('nav.item.audit'))}</h2>
      <p className="muted">{intl.formatMessage(message('audit.subtitle'))}</p>
    </div>
  )

  if (forbidden) {
    return (
      <section className="records journal audit">
        {heading}
        <p role="alert" className="error">
          {intl.formatMessage(message('audit.forbidden'))}
        </p>
      </section>
    )
  }

  const userName = (id: string | null) =>
    id === null ? intl.formatMessage(message('audit.system')) : (members?.find((m) => m.userId === id)?.email ?? id)
  const actionName = ({ action, entityType }: { action: string; entityType: string }) => {
    const key = (action === 'revoked' ? REVOKED[entityType] : undefined) ?? ACTIONS.find(([value]) => value === action)?.[1]
    return key ? intl.formatMessage(message(key)) : action
  }
  const shownValue = (stored: string | null) =>
    stored === null
      ? intl.formatMessage(message('sales.missing'))
      : stored === PERSONAL
        ? intl.formatMessage(message('audit.change.personal'))
        : stored
  const focusable = journal.rows.some((entry) => entry.id === current) ? current : journal.rows[0]?.id
  const set = (name: keyof Fields) => (event: { target: { value: string } }) =>
    setTyped({ ...typed, [name]: event.target.value })

  return (
    <section className="records journal audit" aria-busy={journal.loading}>
      {heading}
      <div className="admin-card">
        <form className="audit-filters" onSubmit={apply}>
          <label>
            {intl.formatMessage(message('audit.filter.entityType'))}
            <input type="text" maxLength={200} list={typesId} value={typed.entityType} onChange={set('entityType')} />
          </label>
          <label>
            {intl.formatMessage(message('audit.filter.entityId'))}
            <input type="text" maxLength={400} value={typed.entityId} onChange={set('entityId')} />
          </label>
          <label>
            {intl.formatMessage(message('audit.filter.user'))}
            {members ? (
              <select value={typed.userId} onChange={set('userId')}>
                <option value="">{intl.formatMessage(message('audit.filter.all'))}</option>
                {members.map((member) => (
                  <option key={member.userId} value={member.userId}>
                    {member.email}
                  </option>
                ))}
              </select>
            ) : (
              <input type="text" value={typed.userId} onChange={set('userId')} />
            )}
          </label>
          <label>
            {intl.formatMessage(message('audit.filter.action'))}
            <select value={typed.action} onChange={set('action')}>
              <option value="">{intl.formatMessage(message('audit.filter.all'))}</option>
              {ACTIONS.map(([value, key]) => (
                <option key={value} value={value}>
                  {intl.formatMessage(message(key))}
                </option>
              ))}
            </select>
          </label>
          <datalist id={typesId}>
            {recordTypeLabels(intl).map((label) => (
              <option key={label} value={label} />
            ))}
          </datalist>
          <span className="audit-filter-actions">
            <button type="submit" className="journal-button">
              {intl.formatMessage(message('audit.filter.apply'))}
              <kbd aria-hidden="true">Enter</kbd>
            </button>
            <button type="button" className="journal-button" onClick={clear}>
              {intl.formatMessage(message('journal.filter.clear'))}
            </button>
          </span>
        </form>

        {/* At the start of its row, so its panel opens towards the end. */}
        <div className="journal-filters">
          <PeriodPopover value={period} onChange={setPeriod} />
          <span className="journal-toolbar-end">
            {FORMATS.map(([extension, name]) => (
              <button
                key={extension}
                type="button"
                className="journal-button"
                disabled={exporting || backwards}
                onClick={() => void download(extension)}
              >
                {name}
              </button>
            ))}
          </span>
        </div>
      </div>

      {userInvalid && (
        <p role="alert" className="error">
          {intl.formatMessage(message('audit.filter.userInvalid'))}
        </p>
      )}
      {backwards && (
        <p role="alert" className="error">
          {intl.formatMessage(message('audit.periodOrder'))}
        </p>
      )}
      {exportError &&
        (exportError.busy ? (
          <LoadError text={exportError.text} cause={exportError.cause} />
        ) : (
          <p role="alert" className="error">
            {exportError.text}
          </p>
        ))}
      {journal.error && (
        <p role="alert" className="error">
          <span>{journal.error}</span>
          <button type="button" className="inline-action" onClick={journal.reload}>
            {intl.formatMessage(message('journal.retry'))}
          </button>
        </p>
      )}

      {journal.rows.length > 0 && (
        <table className="journal-table audit-table">
          <thead>
            <tr>
              <th>
                <span className="visually-hidden">{intl.formatMessage(message('audit.column.details'))}</span>
              </th>
              <th>{intl.formatMessage(message('audit.column.time'))}</th>
              <th>{intl.formatMessage(message('audit.filter.user'))}</th>
              <th>{intl.formatMessage(message('audit.filter.action'))}</th>
              <th>{intl.formatMessage(message('audit.filter.entityType'))}</th>
              <th>{intl.formatMessage(message('audit.column.record'))}</th>
              <th>{intl.formatMessage(message('audit.column.fields'))}</th>
            </tr>
          </thead>
          <tbody>
            {journal.rows.map((entry, index) => {
              const expanded = open.has(entry.id)
              const time = formatDateTime(entry.occurredAt, format)
              return (
                <Fragment key={entry.id}>
                  <tr
                    className={['audit-entry', index % 2 ? 'alt' : '', expanded ? 'open' : ''].filter(Boolean).join(' ')}
                    data-row
                    tabIndex={entry.id === focusable ? 0 : -1}
                    onFocus={() => setCurrent(entry.id)}
                    onClick={() => expand(entry.id, !expanded)}
                    onKeyDown={(event) => onRowKey(event, entry.id)}
                  >
                    <td className="state-cell">
                      <button
                        type="button"
                        className="audit-toggle"
                        aria-expanded={expanded}
                        aria-label={intl.formatMessage(message('audit.details.of'), { time })}
                      >
                        <span aria-hidden="true">{expanded ? '▾' : '▸'}</span>
                      </button>
                    </td>
                    <td className="date">{time}</td>
                    <td data-label={intl.formatMessage(message('audit.filter.user'))}>{userName(entry.userId)}</td>
                    <td data-label={intl.formatMessage(message('audit.filter.action'))}>{actionName(entry)}</td>
                    <td data-label={intl.formatMessage(message('audit.filter.entityType'))}>{recordTypeName(intl, entry.entityType)}</td>
                    <td
                      className="audit-record-id"
                      data-label={intl.formatMessage(message('audit.column.record'))}
                      title={entry.entityId || undefined}
                    >
                      {entry.entityId || shownValue(null)}
                    </td>
                    <td
                      className="audit-fields"
                      data-label={intl.formatMessage(message('audit.column.fields'))}
                      title={entry.changes.map((change) => fieldName(intl, change.field)).join(', ') || undefined}
                    >
                      {entry.changes.map((change) => fieldName(intl, change.field)).join(', ') || shownValue(null)}
                    </td>
                  </tr>
                  {expanded && (
                    <tr className="audit-detail">
                      <td colSpan={7}>
                        {entry.changes.length > 0 && (
                          <table className="audit-changes">
                            <thead>
                              <tr>
                                <th>{intl.formatMessage(message('audit.change.field'))}</th>
                                <th>{intl.formatMessage(message('audit.change.old'))}</th>
                                <th>{intl.formatMessage(message('audit.change.new'))}</th>
                              </tr>
                            </thead>
                            <tbody>
                              {entry.changes.map((change) => (
                                <tr key={change.field}>
                                  <td>{fieldName(intl, change.field)}</td>
                                  <td>{shownValue(change.old)}</td>
                                  <td>{shownValue(change.new)}</td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        )}
                        {entry.entityId && (
                          <p className="audit-record">
                            <span>{intl.formatMessage(message('audit.details.recordId'), { id: entry.entityId })}</span>
                            <button type="button" className="journal-number" onClick={() => showHistory(entry)}>
                              {intl.formatMessage(message('audit.details.history'))}
                            </button>
                          </p>
                        )}
                      </td>
                    </tr>
                  )}
                </Fragment>
              )
            })}
          </tbody>
        </table>
      )}

      {journal.loading && (
        <p className="muted" role="status">
          {intl.formatMessage(message('sales.list.loading'))}
        </p>
      )}
      {!journal.loading && !journal.error && !backwards && journal.rows.length === 0 && (
        <p className="muted">{intl.formatMessage(message(filtered ? 'audit.emptyFiltered' : 'audit.empty'))}</p>
      )}
      <div className="audit-foot">
        {journal.hasMore && (
          <button type="button" className="journal-button" disabled={journal.loading} onClick={journal.loadMore}>
            {intl.formatMessage(message('sales.list.more'))}
          </button>
        )}
        {journal.rows.length > 0 && (
          <span className="muted">{intl.formatMessage(message('audit.shown'), { count: journal.rows.length })}</span>
        )}
        <span className="muted audit-note">{intl.formatMessage(message('audit.note'))}</span>
      </div>
    </section>
  )
}
