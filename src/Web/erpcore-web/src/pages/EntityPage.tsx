import { useCallback, useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useVatRates, withoutVatRate, withVatRateNames } from '../catalog/vatRateField'
import { useDocuments } from '../components/documentWindows'
import { UploadIcon } from '../components/icons'
import { ListExportLinks } from '../components/ListExportLinks'
import { RecordList } from '../components/RecordList'
import { usePhone } from '../components/usePhone'
import { useShownAgain } from '../components/windowContext'
import type { CardType } from '../components/windows'
import { groupPath } from '../groups/api'
import { GroupPanel } from '../groups/GroupPanel'
import { useGroups } from '../groups/useGroups'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { RecordImport } from '../import/RecordImport'
import { JournalToolbar, type JournalActions } from '../journal/JournalToolbar'
import { MarkConfirm } from '../journal/MarkConfirm'
import { getDefinition, setProductDeletionMark } from '../metadata/api'
import type { EntityDefinition } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { canAddRecord, recordWritePermission } from '../metadata/writePermission'
import { recordExport } from '../reporting/api'
import { useVatPayerToday } from '../sales/useVatPayerToday'

/** A catalog's list is headed as its menu item is ("Customers"); the entity's label names one record. */
const LIST_HEADINGS = { customer: 'nav.item.customers', supplier: 'nav.item.suppliers', product: 'nav.item.products' } as const

/** What was refused; it is worded when it is shown. `during` is the sentence a refused action puts around the reason. */
type Refused = { cause: unknown; during?: MessageKey }

/** One entity's records. A record opens, is created and is copied in a card window of its own (decision 175). */
export function EntityPage({ entity }: { entity: string }) {
  const intl = useIntl()
  const documents = useDocuments()
  // The menu leads here for the entities that have cards only.
  const card = entity as CardType
  // Without the right the server asks for, nothing that writes is offered; the host still checks every call (GH #943, GH #894).
  const { user } = useAuth()
  const canWrite = can(user, recordWritePermission(entity))
  // A narrower right adds a record without changing any.
  const canAdd = canAddRecord(user, entity)
  const refusal = useRecordRefusal()
  const [definition, setDefinition] = useState<EntityDefinition | null>(null)
  const [loadError, setLoadError] = useState<Refused | null>(null)
  const [banner, setBanner] = useState<Refused | null>(null)
  const [selection, setSelection] = useState<{ id: string; marked: boolean; name: string } | null>(null)
  // The product the deletion question is about.
  const [marking, setMarking] = useState<{ id: string; name: string } | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)
  const [showMarked, setShowMarked] = useState(true)
  // The window that loads records from a file, open or not.
  const [importing, setImporting] = useState(false)
  // The lists a file can fill, for who may write them.
  const imported = canWrite && (entity === 'product' || entity === 'customer' || entity === 'supplier') ? entity : null
  const [browsed, setBrowsed] = useState<string | null>(null)
  const treePath = groupPath(entity)
  const tree = useGroups(treePath)
  const displayFormat = useDisplayFormat()
  // The product list names each VAT rate (GH #914).
  const vatRates = useVatRates(entity === 'product')
  const payer = useVatPayerToday(entity === 'product')
  const phone = usePhone()
  // A group deleted here or elsewhere leaves the list on All.
  const group = tree.groups.some((candidate) => candidate.id === browsed) ? browsed : null

  // The app's language (the switch in the top bar), not the browser's: labels from definitions follow the rest of the screen.
  const locale = intl.locale.split('-')[0]
  const selectedId = selection?.id ?? null
  // The list says the selected row again whenever it reads it: the same row keeps the same state.
  const select = useCallback(
    (id: string | null, marked = false, name = '') =>
      setSelection((now) => {
        if (id === null) return null
        return now?.id === id && now.marked === marked && now.name === name ? now : { id, marked, name }
      }),
    [],
  )

  // A card saved in its own window may have moved a record to another group.
  useShownAgain(tree.reload)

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

  const open = (id: string) => documents.open({ type: card, id })
  const startNew = () => documents.open({ type: card, id: null, group: group ?? undefined })
  /** Kopyala: a new card with the selected record's values. */
  const copy = (id: string) => documents.open({ type: card, id: null, copyOf: id })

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

  const worded = ({ cause, during }: Refused) =>
    during ? intl.formatMessage(message(during), { reason: refusal.text(cause) }) : refusal.text(cause)

  if (loadError) {
    return (
      <p role="alert" className="error">
        {intl.formatMessage(message('record.definitionFailed'), { name: entity, reason: worded(loadError) })}
      </p>
    )
  }

  if (!definition) return <p>{intl.formatMessage(message('record.loading'))}</p>

  const selectFirst = intl.formatMessage(message('journal.reason.select'))
  const actions: JournalActions = {
    create: canAdd ? { kind: 'live', onClick: startNew } : undefined,
    copy: !canAdd ? undefined : selectedId ? { kind: 'live', onClick: () => copy(selectedId) } : { kind: 'off', reason: selectFirst },
    open: selectedId ? { kind: 'live', onClick: () => open(selectedId) } : { kind: 'off', reason: selectFirst },
    // Only a product carries the deletion mark.
    markDeleted:
      entity !== 'product' || !canWrite
        ? undefined
        : selection
          ? {
              kind: 'live',
              label: selection.marked ? 'journal.action.unmarkDeleted' : undefined,
              onClick: () => {
                // A card holding typed values is shown instead: marking would make them stale.
                if (documents.holdsBack(card, selection.id, selection.name)) return
                if (selection.marked) void setMark(selection.id, false)
                else setMarking(selection)
              },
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
  const listed =
    entity !== 'product'
      ? definition
      : payer === false
        ? withoutVatRate(definition)
        : Array.isArray(vatRates)
          ? withVatRateNames(definition, vatRates, displayFormat)
          : definition

  return (
    <>
      {banner && (
        <p role="alert" className="error">
          {worded(banner)}
        </p>
      )}
      <RecordList
        definition={listed}
        heading={Object.hasOwn(LIST_HEADINGS, entity) ? intl.formatMessage(message(LIST_HEADINGS[entity as keyof typeof LIST_HEADINGS])) : undefined}
        // The product list opens with the cursor in its search; not on a phone, where the keyboard would cover the list.
        focusSearch={entity === 'product' && !phone}
        locale={locale}
        toolbar={toolbar}
        selectedId={selectedId}
        onSelect={select}
        refreshKey={refreshKey}
        showMarked={showMarked}
        group={group}
        onOpen={open}
        onCreate={canAdd ? startNew : undefined}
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
