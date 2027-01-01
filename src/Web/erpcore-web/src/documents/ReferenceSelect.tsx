import { useCallback, useEffect, useMemo, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { useArticleCheck } from '../catalog/useArticleCheck'
import { MetadataForm } from '../components/MetadataForm'
import type { SelectionRow } from '../components/SelectionDialog'
import { groupPath, listGroups } from '../groups/api'
import { message } from '../i18n/locale'
import { createRecord, listRecords, ProblemError } from '../metadata/api'
import { activeFields, displayField, pick } from '../metadata/fields'
import { getDefinitionCached } from '../metadata/references'
import type { EntityDefinition, FieldDefinition, FieldErrors, RecordPage, RecordView } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { canAddRecord, definitionToAdd } from '../metadata/writePermission'
import { countryDefault, useCompanyCountry } from '../parties/companyCountry'
import { LookupField, type LookupInputProps } from './LookupField'
import type { PriceAt } from './priceColumn'
import type { StockAt } from './stockColumn'

const MAX_COLUMNS = 4

/** A partner is told apart by name and tax ID; it has no code, and its balance is not a field (ERPCO-270). */
const PARTNER_COLUMNS = ['name', 'taxId']
const COLUMNS: Record<string, string[]> = { customer: PARTNER_COLUMNS, supplier: PARTNER_COLUMNS }

/** On a document line a product is chosen by its code, article and unit too (GH #821); the list under the field has less room. */
const LINE_COLUMNS = ['code', 'article', 'name', 'unit']
const LINE_QUICK_COLUMNS = ['code', 'name', 'unit']

/**
 * The fields of those names, in the order named: Studio may move or hide any of them, and the list under the field draws
 * its columns by position, so a hidden one keeps its place as `undefined`.
 */
function namedFields(definition: EntityDefinition, names: string[]): (FieldDefinition | undefined)[] {
  const fields = activeFields(definition)
  return names.map((name) => fields.find((field) => field.name === name))
}

/** The key columns of the selection window: text and choices, so no number or money formatting is involved. */
function columnsOf(definition: EntityDefinition, forLine: boolean): FieldDefinition[] {
  if (forLine) return namedFields(definition, LINE_COLUMNS).filter((field) => field !== undefined)
  const only = COLUMNS[definition.name]
  return activeFields(definition)
    .filter((field) => (only ? only.includes(field.name) : field.type === 'string' || field.type === 'enum'))
    .slice(0, MAX_COLUMNS)
}

function rowOf(definition: EntityDefinition, record: RecordView, locale: string, forLine: boolean): SelectionRow {
  const cell = (field: FieldDefinition): string => {
    const value = record.data[field.name]
    if (typeof value !== 'string') return ''
    const option = field.options?.find((candidate) => candidate.value === value)
    return option ? pick(option.label, locale) : value
  }
  // A record names itself by its `name` where it has one (a product's first text field is its code).
  const name = record.data.name
  const first = displayField(definition)
  const label = typeof name === 'string' && name !== '' ? name : first ? cell(first) : ''
  const columns = columnsOf(definition, forLine)
  const row = { id: record.id, label: label || '—', cells: columns.map(cell) }
  if (!forLine) {
    // Two customers with one name are told apart by the phone, beside the name (ERPCO-1026).
    const phone = definition.name === 'customer' ? activeFields(definition).find((field) => field.name === 'phone') : undefined
    const text = phone ? cell(phone) : ''
    return text ? { ...row, note: { at: columns.findIndex((field) => field.name === 'name'), text } } : row
  }
  const unit = record.data.unit
  const quick = namedFields(definition, LINE_QUICK_COLUMNS).map((field) => (field ? cell(field) : ''))
  // A product with no name is labelled by its code: the code is not said a second time beside it (GH #990).
  const code = quick[0] && quick[0] !== row.label ? quick[0] : undefined
  const unitAt = columns.findIndex((field) => field.name === 'unit')
  const service = record.data.kind === 'service'
  return { ...row, quick, unitCode: typeof unit === 'string' ? unit : undefined, code, service, unitAt }
}

/** The row of a record that is known by name only. */
const pinnedRow = (definition: EntityDefinition, { id, name }: { id: string; name: string }): SelectionRow => ({
  id,
  label: name,
  cells: columnsOf(definition, false).map((field) => (field.name === 'name' ? name : '')),
})

/** The one value of one field that a picker's records must have: the list offers no other, and a new record can only be of it. */
export type Only = { field: string; value: string }

/** The definition with that field's choices cut down to the one the picker accepts. */
function narrowed(definition: EntityDefinition, only: Only): EntityDefinition {
  return {
    ...definition,
    fields: definition.fields.map((field) =>
      field.name === only.field ? { ...field, options: field.options?.filter((option) => option.value === only.value) } : field,
    ),
  }
}

/** The largest page the record list serves. */
const PAGE_MAX = 100

/**
 * The first `limit` records that match the search and have the value `only` names. The server is asked for them. A company may
 * have made that field not filterable; then the pages are read without the filter and the other records dropped here.
 */
async function listOnly(entity: string, only: Only, q: string, limit: number, within: unknown[]): Promise<RecordView[]> {
  try {
    const where = [{ field: only.field, op: 'eq', value: only.value }, ...within]
    return (await listRecords(entity, { q, limit, where })).items
  } catch (cause) {
    if (!(cause instanceof ProblemError && cause.code === 'metadata.filter_not_allowed')) throw cause
  }

  const found: RecordView[] = []
  let cursor: string | null = null
  do {
    const page: RecordPage = await listRecords(entity, { q, limit: PAGE_MAX, cursor, where: within })
    found.push(...page.items.filter((record) => record.data[only.field] === only.value))
    cursor = page.nextCursor
  } while (cursor && found.length < limit)
  return found.slice(0, limit)
}

/**
 * What a picker does with a few known records: `pinned` comes first, also on a first page that does not reach it, and `hidden` are
 * not offered.
 */
export type Pinned = { pinned?: { id: string; name: string }; hidden: ReadonlySet<string> }

/** A reference to a record of a metadata entity, such as the customer or the product of a document. */
export function ReferenceSelect({
  entity,
  ariaLabel,
  value,
  label,
  disabled,
  only,
  creatable = true,
  forLine = false,
  stockAt,
  priceAt,
  arrange,
  onChange,
  inputProps,
  onQueryChange,
  freeText,
  onlyWindow,
  opener,
}: {
  entity: string
  ariaLabel: string
  value: string
  label: string
  disabled?: boolean
  /** Keep the object stable (a constant): a new one on each render restarts the search. */
  only?: Only
  /** A filter only picks: its selection window offers no new record. */
  creatable?: boolean
  /** The product of a document line: the lists also show code, article and unit, and a choice carries the unit. */
  forLine?: boolean
  /** With `forLine`: whose stock the product is chosen from. A user who may read stock gets the "Show stock" tick. */
  stockAt?: StockAt
  /** With `forLine`, on a sale: the price the customer pays. A user who may write sales documents gets the column. */
  priceAt?: PriceAt
  /** Keep it stable too, for the same reason as `only`. */
  arrange?: Pinned
  onChange: (id: string, label: string, row?: SelectionRow, left?: boolean) => void
  inputProps?: LookupInputProps
  /** For a field that also keeps the text typed in it: what the box holds while no record is chosen. */
  onQueryChange?: (query: string) => void
  /** The typed text is itself the value: nothing is chosen for the user. */
  freeText?: boolean
  /** See `LookupField`: the selection window alone, for a button elsewhere. */
  onlyWindow?: () => void
  /** One button that opens the selection window, in place of the field. */
  opener?: { text: string; className: string }
}) {
  const { user } = useAuth()
  const intl = useIntl()
  const { locale } = intl
  const tenantId = user?.tenantId ?? ''
  const [target, setTarget] = useState<EntityDefinition | null>(null)

  useEffect(() => {
    let cancelled = false
    getDefinitionCached(tenantId, entity).then(
      // An answer without fields is no definition: the field still searches, the window just has no columns.
      (definition) => !cancelled && Array.isArray(definition.fields) && setTarget(definition),
      () => undefined,
    )
    return () => {
      cancelled = true
    }
  }, [entity, tenantId])

  const search = useCallback(
    async (query: string, limit: number, group?: string) => {
      const definition = await getDefinitionCached(tenantId, entity)
      // The server reads the group with its subgroups.
      const within = group ? [{ field: 'group', op: 'eq', value: group }] : []
      // Room for the hidden ones, so the page is still full without them.
      const asked = arrange ? Math.min(limit + arrange.hidden.size, PAGE_MAX) : limit
      const records = only
        ? await listOnly(definition.name, only, query, asked, within)
        : (await listRecords(definition.name, { q: query, limit: asked, where: within })).items
      const rows = records.map((record) => rowOf(definition, record, locale, forLine))
      if (!arrange) return rows
      const kept = rows.filter((row) => !arrange.hidden.has(row.id))
      const { pinned } = arrange
      if (!pinned) return kept.slice(0, limit)
      const found = kept.find((row) => row.id === pinned.id)
      // A search or a group that does not find it does not get it.
      const first = found ?? (query === '' && !group ? pinnedRow(definition, pinned) : undefined)
      return (first ? [first, ...kept.filter((row) => row.id !== pinned.id)] : kept).slice(0, limit)
    },
    [entity, tenantId, locale, only, forLine, arrange],
  )

  const loadGroups = useMemo(() => {
    const path = groupPath(entity)
    return path ? () => listGroups(path) : undefined
  }, [entity])

  return (
    <LookupField
      ariaLabel={ariaLabel}
      value={value}
      label={label}
      disabled={disabled}
      onChange={onChange}
      inputProps={inputProps}
      onQueryChange={onQueryChange}
      freeText={freeText}
      onlyWindow={onlyWindow}
      opener={opener}
      coversPhone={forLine}
      // A line is a product's: the window's title names the field, not the line.
      titleName={forLine ? intl.formatMessage(message('form.line.product')) : undefined}
      offersNew={entity === 'supplier'}
      stock={
        stockAt && user && can(user, 'inventory.read')
          ? { ...stockAt, userId: user.userId, own: isLimited(user) ? (user.warehouseIds ?? []) : null }
          : undefined
      }
      price={priceAt && can(user, 'sales.write') ? priceAt : undefined}
      columns={target ? columnsOf(target, forLine).map((field) => pick(field.label, locale)) : []}
      quickHead={target && forLine ? namedFields(target, LINE_QUICK_COLUMNS).map((field) => (field ? pick(field.label, locale) : '')) : undefined}
      search={search}
      loadGroups={loadGroups}
      createForm={
        target && creatable && canAddRecord(user, entity)
          ? (onCreated, query) => (
              <CreateRecord
                definition={definitionToAdd(only ? narrowed(target, only) : target, user)}
                preset={{
                  ...(only && { [only.field]: only.value }),
                  // A customer or supplier looked for and not found is made under the name that was typed (ERPCO-965, ERPCO-1039).
                  ...((entity === 'customer' || entity === 'supplier') && query.trim() ? { name: query.trim() } : {}),
                }}
                onCreated={(record) => onCreated(rowOf(target, record, locale, forLine))}
              />
            )
          : undefined
      }
    />
  )
}

/** The catalog's own form inside the selection window. */
function CreateRecord({
  definition,
  preset,
  onCreated,
}: {
  definition: EntityDefinition
  preset?: Record<string, unknown>
  onCreated: (record: RecordView) => void
}) {
  const { locale } = useIntl()
  const refusal = useRecordRefusal()
  const [busy, setBusy] = useState(false)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [failure, setFailure] = useState<string | null>(null)
  const country = useCompanyCountry(definition.name, true)
  // A product made from inside a document is warned about its article as on its card; here the others are only named.
  const articles = useArticleCheck({ active: definition.name === 'product', stored: '', refused: '/article' in errors })

  async function submit(data: Record<string, unknown>) {
    setBusy(true)
    setErrors({})
    setFailure(null)
    try {
      onCreated(await createRecord(definition.name, data))
    } catch (cause) {
      const fields = cause instanceof ProblemError ? refusal.fields(cause) : {}
      setErrors(fields)
      if (Object.keys(fields).length === 0) setFailure(refusal.text(cause))
      setBusy(false)
    }
  }

  return (
    <div {...articles.watch}>
      {articles.dialog}
      {failure && (
        <p role="alert" className="error">
          {failure}
        </p>
      )}
      {/* A record created while filling a document is one to use: the box starts ticked. */}
      {country !== null && (
        <MetadataForm
          definition={definition}
          initial={{ isActive: true, ...countryDefault(definition, country), ...preset }}
          fieldErrors={errors}
          busy={busy || articles.checking}
          locale={locale}
          notes={{ article: articles.note }}
          onSubmit={(data) => void articles.beforeSave(data.article, () => void submit(data))}
        />
      )}
    </div>
  )
}
