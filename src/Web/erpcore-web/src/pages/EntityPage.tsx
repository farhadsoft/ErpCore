import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ProductActions } from '../catalog/ProductActions'
import { ProductPrices } from '../catalog/ProductPrices'
import { CardSeries } from '../series/CardSeries'
import { defaultVatRate, useVatRates, withVatRateField, withVatRateNames } from '../catalog/vatRateField'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { UploadIcon, WarningIcon } from '../components/icons'
import { LeaveDialog } from '../components/LeaveDialog'
import { ListExportLinks } from '../components/ListExportLinks'
import { MetadataForm } from '../components/MetadataForm'
import { RecordList } from '../components/RecordList'
import { clearGroup, groupPath } from '../groups/api'
import { withGroupField } from '../groups/form'
import { GroupPanel } from '../groups/GroupPanel'
import { useGroups } from '../groups/useGroups'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { RecordImport } from '../import/RecordImport'
import { JournalToolbar, type JournalActions } from '../journal/JournalToolbar'
import { MarkConfirm } from '../journal/MarkConfirm'
import { ProblemError, createRecord, getDefinition, getRecord, setProductDeletionMark, updateRecord } from '../metadata/api'
import { pick } from '../metadata/fields'
import type { EntityDefinition, FieldErrors, RecordView } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { recordWritePermission } from '../metadata/writePermission'
import { notifyNavigation } from '../pwa'
import { recordExport } from '../reporting/api'
import { PartnerCard } from './PartnerCard'
import { useWindowUnsaved } from '../unsaved'
import { useCompanyToday } from '../today'

/** The product card's first two columns (UI redesign v1) for a definition without a form layout: names and codes, what it is. */
const CARD_COLUMNS = [
  ['name', 'article', 'code'],
  ['kind', 'unit', 'vatRate', 'isActive'],
]

function cardLayout(definition: EntityDefinition): EntityDefinition {
  // A company's own layout (set_form_layout, ADR-0008) wins; the group and what it does not place make one more column.
  const columns = definition.form?.layout ?? CARD_COLUMNS.map((fields) => ({ fields }))
  const placed = new Set(columns.flatMap((column) => column.fields))
  const rest = ['group', ...definition.fields.map((field) => field.name).filter((name) => name !== 'group')].filter((name) => !placed.has(name))
  return { ...definition, form: { layout: [...columns, { fields: rest }] } }
}

type View = { kind: 'list' } | { kind: 'opening' } | { kind: 'new'; initial?: Record<string, unknown> } | { kind: 'edit'; record: RecordView }

/** What was refused; it is worded when it is shown. `during` is the sentence a refused action puts around the reason. */
type Refused = { cause: unknown; during?: MessageKey }

/**
 * One entity end to end: its records, a form to create and edit one, and the banner that explains a refused save.
 * `initialRecordId` opens one record's form first (a search hit).
 */
export function EntityPage({ entity, initialRecordId }: { entity: string; initialRecordId?: string }) {
  const intl = useIntl()
  const unsavedHere = useWindowUnsaved()
  // Without the right the server asks for, nothing that writes is offered; the host still checks every call (GH #943, GH #894).
  const canWrite = can(useAuth().user, recordWritePermission(entity))
  const refusal = useRecordRefusal()
  const [definition, setDefinition] = useState<EntityDefinition | null>(null)
  const [loadError, setLoadError] = useState<Refused | null>(null)
  const [view, setView] = useState<View>(initialRecordId ? { kind: 'opening' } : { kind: 'list' })
  const [banner, setBanner] = useState<Refused | null>(null)
  const [stale, setStale] = useState(false)
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({})
  const [busy, setBusy] = useState(false)
  // Reload and Back both drop what was typed, so each asks first while there is any.
  const [asking, setAsking] = useState<'reload' | 'back' | 'copy' | null>(null)
  // The product card: whether anything was typed since the last save, how many saves this card has seen (the form starts again
  // after each), and the field to return to.
  const [typed, setTyped] = useState(false)
  const [saves, setSaves] = useState(0)
  const refocus = useRef<string | null>(null)
  const [selection, setSelection] = useState<{ id: string; marked: boolean; name: string } | null>(null)
  // The product the deletion question is about.
  const [marking, setMarking] = useState<{ id: string; name: string } | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)
  const [showMarked, setShowMarked] = useState(true)
  // The window that loads records from a file, open or not.
  const [importing, setImporting] = useState(false)
  // The lists a file can fill, for who may write them.
  const imported = canWrite && (entity === 'product' || entity === 'customer') ? entity : null
  const [browsed, setBrowsed] = useState<string | null>(null)
  const treePath = groupPath(entity)
  const tree = useGroups(treePath)
  const displayFormat = useDisplayFormat()
  // The product's VAT rate is a choice over the company's rates (GH #771), not a free text box.
  const vatRates = useVatRates(entity === 'product')
  // Which rates are in force depends on the company's date; `null` until the server has answered or failed to.
  const [calendar, setCalendar] = useState<string | null>(null)
  useCompanyToday(setCalendar, entity === 'product')
  const today = calendar ?? ''
  // A group deleted here or elsewhere leaves the list on All.
  const group = tree.groups.some((candidate) => candidate.id === browsed) ? browsed : null

  // The app's language (the switch in the top bar), not the browser's: labels from definitions follow the rest of the screen.
  const locale = intl.locale.split('-')[0]
  const selectedId = selection?.id ?? null
  const select = (id: string | null, marked = false, name = '') =>
    setSelection(id === null ? null : { id, marked, name })

  // List → record → list is the app's most common navigation, and the shell never sees it: report it here, so a reload that was
  // waiting for a navigation runs now. The app keeps no URL state, so the reloaded tab returns to the default view.
  useEffect(() => {
    notifyNavigation()
  }, [view.kind])

  useEffect(() => {
    if (!refocus.current) return
    document.getElementById(refocus.current)?.focus()
    refocus.current = null
  }, [saves])

  useEffect(() => {
    const controller = new AbortController()
    getDefinition(entity, controller.signal)
      .then(setDefinition)
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return
        setLoadError({ cause })
      })
    return () => controller.abort()
  }, [entity])

  useEffect(() => {
    if (!initialRecordId) return
    const controller = new AbortController()
    getRecord(entity, initialRecordId, controller.signal).then(
      (record) => !controller.signal.aborted && setView({ kind: 'edit', record }),
      (cause: unknown) => {
        if (controller.signal.aborted) return
        setBanner({ cause })
        setView({ kind: 'list' })
      },
    )
    return () => controller.abort()
  }, [entity, initialRecordId])

  async function open(id: string) {
    setTyped(false)
    select(null)
    setBanner(null)
    setFieldErrors({})
    try {
      setView({ kind: 'edit', record: await getRecord(entity, id) })
    } catch (cause) {
      setBanner({ cause })
    }
  }

  function startNew(initial?: Record<string, unknown>) {
    setTyped(false)
    select(null)
    setBanner(null)
    setFieldErrors({})
    // A new record is active: the server ignores the flag on create, so the box must not show otherwise.
    setView({ kind: 'new', initial: { ...initial, isActive: true } })
  }

  /** Kopyala: the selected record's values in a new form, with the code left empty (a code is unique). */
  async function copy(id: string) {
    setBanner(null)
    try {
      const record = await getRecord(entity, id)
      startNew({ ...record.data, code: '' })
    } catch (cause) {
      setBanner({ cause })
    }
  }

  /** Silinməyə işarələ (products): the record's own mark, set or removed; `isActive` stays as it is. */
  async function setMark(id: string, marked: boolean) {
    setBanner(null)
    try {
      await setProductDeletionMark(id, marked)
      select(null)
      setRefreshKey((key) => key + 1)
    } catch (cause) {
      setBanner({ cause, during: marked ? 'journal.markDeleted.failed' : 'journal.unmarkDeleted.failed' })
    }
  }

  const storedGroup = view.kind === 'edit' ? view.record.data.group : view.kind === 'new' ? view.initial?.group : undefined
  // Only a tree that holds the record's own group is offered: a select without it would read as "No group".
  const groupOffered = tree.groups.length > 0 && (!storedGroup || tree.groups.some((candidate) => candidate.id === storedGroup))

  async function save(data: Record<string, unknown>, then?: string) {
    if (view.kind === 'list' || view.kind === 'opening') return

    setBusy(true)
    setBanner(null)
    setStale(false)
    setFieldErrors({})
    try {
      let saved: RecordView
      if (view.kind === 'new') {
        saved = await createRecord(entity, data)
      } else {
        saved = await updateRecord(entity, view.record.id, view.record.version, data)
        // "No group" chosen for a record that had one: the record form keeps a group it does not send, so it is taken out
        // apart. A form without the group choice (the tree was not read) leaves the group alone.
        if (treePath && view.record.data.group && !data.group && groupOffered) {
          try {
            await clearGroup(entity, view.record.id)
          } catch (cause) {
            // The rest is saved: show what is stored now, so saving again is not refused as stale.
            setView({ kind: 'edit', record: saved })
            throw cause
          }
        }
      }

      tree.reload()
      setTyped(false)
      if (then !== 'stay') {
        setView({ kind: 'list' })
        return
      }
      // The card stays open on what is stored now; a failed second read leaves the saved answer.
      const stored = await getRecord(entity, saved.id).catch(() => saved)
      refocus.current = document.activeElement?.id || null
      setView({ kind: 'edit', record: stored })
      setSaves((count) => count + 1)
    } catch (cause) {
      setBanner({ cause })
      if (cause instanceof ProblemError) {
        setFieldErrors(refusal.fields(cause))
        setStale(cause.code === 'metadata.record_stale')
      }
    } finally {
      setBusy(false)
    }
  }

  async function reload() {
    if (view.kind !== 'edit') return
    setBanner(null)
    setStale(false)
    setFieldErrors({})
    try {
      setTyped(false)
      setView({ kind: 'edit', record: await getRecord(entity, view.record.id) })
    } catch (cause) {
      setBanner({ cause })
    }
  }

  function back() {
    setAsking(null)
    setBanner(null)
    setStale(false)
    setFieldErrors({})
    setView({ kind: 'list' })
  }

  const worded = ({ cause, during }: Refused) =>
    during ? intl.formatMessage(message(during), { reason: refusal.text(cause) }) : refusal.text(cause)

  if (loadError) {
    return (
      <p role="alert" className="error">
        {intl.formatMessage(message('record.definitionFailed'), { name: entity, reason: worded(loadError) })}
      </p>
    )
  }

  if (!definition || view.kind === 'opening') return <p>{intl.formatMessage(message('record.loading'))}</p>

  if (view.kind === 'list') {
    const selectFirst = intl.formatMessage(message('journal.reason.select'))
    const actions: JournalActions = {
      create: canWrite ? { kind: 'live', onClick: () => startNew(group ? { group } : undefined) } : undefined,
      copy: !canWrite ? undefined : selectedId ? { kind: 'live', onClick: () => void copy(selectedId) } : { kind: 'off', reason: selectFirst },
      open: selectedId ? { kind: 'live', onClick: () => void open(selectedId) } : { kind: 'off', reason: selectFirst },
      // Only a product carries the deletion mark.
      markDeleted:
        entity !== 'product' || !canWrite
          ? undefined
          : selection
            ? {
                kind: 'live',
                label: selection.marked ? 'journal.action.unmarkDeleted' : undefined,
                onClick: () => (selection.marked ? void setMark(selection.id, false) : setMarking(selection)),
              }
            : { kind: 'off', reason: selectFirst },
    }
    const toolbar = (sort: string | null, { q, where }: { q?: string; where?: unknown[] }) => (
      <>
        <JournalToolbar
          actions={actions}
          selected={selection?.name}
          exports={
            <>
              {imported && (
                <button type="button" className="journal-button" onClick={() => setImporting(true)}>
                  <UploadIcon />
                  {intl.formatMessage(message('import.button'))}
                </button>
              )}
              <ListExportLinks list={recordExport(entity)} filters={{ sort, q, where: where && JSON.stringify(where), hideMarked: showMarked ? undefined : 'true' }} />
            </>
          }
        />
        {entity === 'product' && (
          <label className="journal-toggle">
            <input type="checkbox" checked={showMarked} onChange={(event) => {
              // A row that may be hidden now must not stay the target of the buttons.
              select(null)
              setShowMarked(event.target.checked)
            }}
          />
            <span>{intl.formatMessage(message('journal.showMarked'))}</span>
          </label>
        )}
      </>
    )
    return (
      <>
        {banner && (
          <p role="alert" className="error">
            {worded(banner)}
          </p>
        )}
        <RecordList
          definition={entity === 'product' && Array.isArray(vatRates) ? withVatRateNames(definition, vatRates, displayFormat) : definition}
          locale={locale}
          toolbar={toolbar}
          selectedId={selectedId}
          onSelect={select}
          refreshKey={refreshKey}
          showMarked={showMarked}
          group={group}
          onOpen={open}
          onCreate={canWrite ? () => startNew(group ? { group } : undefined) : undefined}
          aside={
            treePath && (
              <GroupPanel
                path={treePath}
                groups={tree.groups}
                loadError={tree.error}
                selected={group}
                onSelect={(id) => {
                  // A row the group does not hold must not stay the target of the buttons.
                  select(null)
                  setBrowsed(id)
                }}
                onChanged={tree.reload}
              />
            )
          }
        />
        {imported && importing && (
          <RecordImport
            entity={imported}
            definition={definition}
            onClose={(wrote) => {
              setImporting(false)
              if (!wrote) return
              tree.reload()
              select(null)
              setRefreshKey((key) => key + 1)
            }}
          />
        )}
        {marking && (
          <MarkConfirm
            record
            details={[[intl.formatMessage(message('confirm.detail.record')), marking.name]]}
            onCancel={() => setMarking(null)}
            onConfirm={() => {
              setMarking(null)
              void setMark(marking.id, true)
            }}
          />
        )}
      </>
    )
  }

  const leave = () => (unsavedHere() ? setAsking('back') : back())
  const notices = (
    <>
        {banner && (
          <p role="alert" className="error">
            {worded(banner)}
          </p>
        )}
        {stale && (
          <div className="card-banner">
            <WarningIcon />
            <span>{intl.formatMessage(message('record.stale'))}</span>
            <button type="button" className="journal-button" onClick={() => (unsavedHere() ? setAsking('reload') : void reload())}>
              {intl.formatMessage(message('record.reload'))}
            </button>
          </div>
        )}
        {asking === 'back' && <LeaveDialog onLeave={back} onStay={() => setAsking(null)} />}
        {asking === 'copy' && view.kind === 'edit' && (
          <LeaveDialog
            onLeave={() => {
              setAsking(null)
              void copy(view.record.id)
            }}
            onStay={() => setAsking(null)}
          />
        )}
        {asking === 'reload' && (
          <ConfirmDialog
            title={intl.formatMessage(message('record.reload.confirm'))}
            confirmLabel={intl.formatMessage(message('record.reload'))}
            cancelLabel={intl.formatMessage(message('form.leave.no'))}
            onConfirm={() => {
              setAsking(null)
              void reload()
            }}
            onCancel={() => setAsking(null)}
          />
        )}
    </>
  )
  const withGroup = groupOffered ? withGroupField(definition, tree.groups, intl.formatMessage(message('groups.none'))) : definition
  const ratesOffered = entity === 'product' && Array.isArray(vatRates) && today !== ''
  const storedRate = view.kind === 'edit' ? view.record.data.vatRate : view.kind === 'new' ? view.initial?.vatRate : undefined
  const shownDefinition = ratesOffered
    ? withVatRateField(
        withGroup,
        vatRates,
        typeof storedRate === 'string' && storedRate !== '' ? storedRate : undefined,
        displayFormat,
        intl.formatMessage(message('product.vatRate.notInForce')),
        today,
      )
    : withGroup
  // A new product starts on the company's standard rate; a copy keeps the rate it was copied with.
  const newInitial = view.kind === 'new' ? { ...(ratesOffered ? { vatRate: defaultVatRate(vatRates, today) } : {}), ...view.initial } : undefined
  const form = {
    initial: view.kind === 'edit' ? view.record.data : newInitial,
    fieldErrors,
    onSubmit: save,
    busy,
    locale,
  }

  // The product card draws its VAT choice from the rates, so it waits for them: the form reads its start values once.
  if (entity === 'product' && (vatRates === null || calendar === null)) return null

  if (entity === 'product') {
    const record = view.kind === 'edit' ? view.record : null
    const name = record && typeof record.data.name === 'string' ? record.data.name : ''
    return (
      <section className="records journal product-card">
        <div className="journal-heading">
          <h2>{name || intl.formatMessage(message(record ? 'record.title.edit' : 'record.title.new'), { name: pick(definition.label, locale) })}</h2>
          {(!record || typed) && <span className="tag">{intl.formatMessage(message('form.unsaved'))}</span>}
          {record?.markedForDeletion && <span className="tag">{intl.formatMessage(message('product.marked'))}</span>}
          <span className="muted">{intl.formatMessage(message('product.catalog'))}</span>
        </div>
        {notices}
        <CardSeries key={`series:${record?.id ?? 'new'}`} record={record} unsaved={unsavedHere} onMarked={reload}>
          {(mark, series) => (
            <>
              <MetadataForm
                key={record ? `${record.id}:${record.version}:${saves}` : 'new'}
                definition={cardLayout(shownDefinition)}
                {...form}
                className="card-form"
                radios={['kind']}
                readOnly={!canWrite}
                onChanged={() => setTyped(true)}
                extra={{ beside: 'kind', node: mark }}
                actions={
                  <ProductActions
                    busy={busy}
                    readOnly={!canWrite}
                    onCopy={record && canWrite ? () => (unsavedHere() ? setAsking('copy') : void copy(record.id)) : undefined}
                    onClose={leave}
                  />
                }
              />
              {series}
            </>
          )}
        </CardSeries>
        {record ? (
          <ProductPrices key={record.id} productId={record.id} />
        ) : (
          <p className="muted">{intl.formatMessage(message('product.price.saveFirst'))}</p>
        )}
      </section>
    )
  }

  if (entity === 'customer' || entity === 'supplier') {
    const record = view.kind === 'edit' ? view.record : null
    return (
      <PartnerCard
        role={entity}
        definition={shownDefinition}
        record={record}
        readOnly={!canWrite}
        formKey={record ? `${record.id}:${record.version}:${saves}` : 'new'}
        form={form}
        notices={notices}
        typed={typed}
        onTyped={() => setTyped(true)}
        onCopy={record && canWrite ? () => (unsavedHere() ? setAsking('copy') : void copy(record.id)) : undefined}
        onClose={leave}
        onRoleAdded={() => void reload()}
      />
    )
  }

  return (
    <section>
      <div className="toolbar">
        <h2>
          {intl.formatMessage(message(view.kind === 'new' ? 'record.title.new' : 'record.title.edit'), { name: pick(definition.label, locale) })}
        </h2>
        <button type="button" onClick={leave}>
          {intl.formatMessage(message('record.back'))}
        </button>
      </div>
      {notices}
      <MetadataForm
        key={view.kind === 'edit' ? `${view.record.id}:${view.record.version}` : 'new'}
        definition={shownDefinition}
        {...form}
        readOnly={!canWrite}
      />
    </section>
  )
}
