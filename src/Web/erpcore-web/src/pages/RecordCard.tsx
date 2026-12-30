import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ProductActions } from '../catalog/ProductActions'
import { ProductPrices } from '../catalog/ProductPrices'
import { SellingMissing, SellingQuestion } from '../catalog/SellingDialogs'
import { writeSelling, type SellingLeft, type SellingPlan } from '../catalog/sellingStart'
import { useArticleCheck } from '../catalog/useArticleCheck'
import { useSellingStart } from '../catalog/useSellingStart'
import { defaultVatRate, useVatRates, withVatRateField } from '../catalog/vatRateField'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { WarningIcon } from '../components/icons'
import { LeaveDialog } from '../components/LeaveDialog'
import { MetadataForm } from '../components/MetadataForm'
import { useShownAgain } from '../components/windowContext'
import { clearGroup, groupPath } from '../groups/api'
import { withGroupField } from '../groups/form'
import { useGroups } from '../groups/useGroups'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { ProblemError, createRecord, getDefinition, getRecord, updateRecord } from '../metadata/api'
import { activeFields, pick } from '../metadata/fields'
import type { EntityDefinition, FieldErrors, RecordView } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { canAddRecord, definitionToAdd, recordWritePermission } from '../metadata/writePermission'
import { CardSeries } from '../series/CardSeries'
import { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday } from '../today'
import { useUnsavedChanges, useWindowUnsaved } from '../unsaved'
import { countryDefault, useCompanyCountry } from '../parties/companyCountry'
import { PartnerCard } from './PartnerCard'

/** The product card's first two columns (UI redesign v1) for a definition without a form layout: names and codes, what it is. */
const CARD_COLUMNS = [
  ['name', 'article', 'code'],
  ['kind', 'unit', 'vatRate', 'isActive'],
]

/** A new product's: what its selling block depends on stands over it, and what can wait under it (ERPCO-936). */
const START_COLUMNS = [
  ['name', 'kind', 'unit'],
  ['article', 'code', 'vatRate', 'isActive'],
]

/** What most new products are: goods counted in pieces (the unit's UN/ECE code). Only what the form offers. */
function startValues(definition: EntityDefinition): Record<string, string> {
  const offers = (name: string, value: string) => activeFields(definition).some((field) => field.name === name && field.options?.some((option) => option.value === value))
  return { ...(offers('kind', 'goods') ? { kind: 'goods' } : {}), ...(offers('unit', 'C62') ? { unit: 'C62' } : {}) }
}

function cardLayout(definition: EntityDefinition, standard = CARD_COLUMNS): EntityDefinition {
  // A company's own layout (set_form_layout, ADR-0008) wins; the group and what it does not place make one more column.
  const columns = definition.form?.layout ?? standard.map((fields) => ({ fields }))
  const placed = new Set(columns.flatMap((column) => column.fields))
  const rest = ['group', ...definition.fields.map((field) => field.name).filter((name) => name !== 'group')].filter((name) => !placed.has(name))
  return { ...definition, form: { layout: [...columns, { fields: rest }] } }
}

/**
 * What is left to write once a price was added by hand. Only one in the waiting price's own list that is in force on its date
 * takes its place; a price in another list, or from a later date, leaves it waiting.
 */
function afterPrice(left: SellingLeft | null, listId: string, validFrom: string): SellingLeft | null {
  if (!left?.plan.price || left.plan.price.list.id !== listId || validFrom > left.plan.today) return left
  return left.plan.stock ? { ...left, plan: { ...left.plan, price: undefined }, priceSaved: true } : null
}

type View = { kind: 'opening' } | { kind: 'new'; initial: Record<string, unknown> } | { kind: 'edit'; record: RecordView }

/**
 * The card of one record, in a window of its own beside the list it was opened from (decision 175). A new record is empty, in the
 * list's group, or has the values of the record it copies.
 */
export function RecordCard({
  entity,
  id,
  copyOf,
  group,
  openItem,
  onClose,
  onCopy: openCopy,
}: {
  entity: string
  /** The stored record the window was opened on; null for a new one. */
  id: string | null
  copyOf?: string
  group?: string
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
  /** Closes the window; the card has asked about unsaved work already. */
  onClose: () => void
  /** Opens a new record's window with this record's values. */
  onCopy: (id: string) => void
}) {
  const intl = useIntl()
  const unsavedHere = useWindowUnsaved()
  // Without the right the server asks for, nothing that writes is offered; the host still checks every call (GH #943, GH #894).
  const { user } = useAuth()
  const canWrite = can(user, recordWritePermission(entity))
  const canAdd = canAddRecord(user, entity)
  const refusal = useRecordRefusal()
  const [definition, setDefinition] = useState<EntityDefinition | null>(null)
  const [loadError, setLoadError] = useState<{ cause: unknown; of: 'definition' | 'record' } | null>(null)
  // Counts the loads again of a card whose first load failed.
  const [attempt, setAttempt] = useState(0)
  const [view, setView] = useState<View>(
    // A new record is active: the server ignores the flag on create, so the box must not show otherwise.
    id || copyOf ? { kind: 'opening' } : { kind: 'new', initial: { ...(group ? { group } : {}), isActive: true } },
  )
  const [banner, setBanner] = useState<{ cause: unknown } | null>(null)
  const [stale, setStale] = useState(false)
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({})
  const [busy, setBusy] = useState(false)
  // Reload and Close both drop what was typed, so each asks first while there is any.
  const [asking, setAsking] = useState<'reload' | 'close' | null>(null)
  // Whether anything was typed since the last save, how many saves this card has seen (the form starts again after each), and
  // the field to return to.
  const [typed, setTyped] = useState(false)
  const [saves, setSaves] = useState(0)
  const refocus = useRef<string | null>(null)
  const treePath = groupPath(entity)
  const tree = useGroups(treePath)
  const displayFormat = useDisplayFormat()
  // The product's VAT rate is a choice over the company's rates (GH #771), not a free text box.
  const vatRates = useVatRates(entity === 'product')
  // Which rates are in force depends on the company's date; `null` until the server has answered or failed to.
  const [calendar, setCalendar] = useState<string | null>(null)
  useCompanyToday(setCalendar, entity === 'product')
  const today = calendar ?? ''
  const country = useCompanyCountry(entity, view.kind === 'new')

  // The app's language (the switch in the top bar), not the browser's: labels from definitions follow the rest of the screen.
  const locale = intl.locale.split('-')[0]
  const storedName = view.kind === 'edit' && typeof view.record.data.name === 'string' ? view.record.data.name : ''
  useDocumentName(view.kind === 'edit' ? view.record.id : id, { party: storedName || undefined, posted: true })
  const documentWindow = useDocumentWindow()
  const isNewProduct = entity === 'product' && view.kind === 'new' && canWrite
  // A new product starts as goods in pieces; a copy keeps what it was copied with.
  const presets = isNewProduct && !copyOf && definition ? startValues(definition) : {}
  const selling = useSellingStart(isNewProduct && definition !== null && today !== '', { ...presets, ...(view.kind === 'new' ? view.initial : {}) })
  // The question before a save that records stock, and what a save has left undone after the product itself.
  const [question, setQuestion] = useState<{ data: Record<string, unknown>; then?: string; plan: SellingPlan } | null>(null)
  const [left, setLeft] = useState<SellingLeft | null>(null)
  const [allSaved, setAllSaved] = useState(false)
  // Counts the prices written from here, for the list under the card to read them again.
  const [priced, setPriced] = useState(0)
  const keys = useRef(new ActionKeys())
  // Figures typed and not in the books yet are lost with the card. While they are being written the form itself still counts as unsaved.
  useUnsavedChanges(left !== null)
  const articles = useArticleCheck({
    active: entity === 'product',
    except: view.kind === 'edit' ? view.record.id : undefined,
    stored: view.kind === 'edit' && typeof view.record.data.article === 'string' ? view.record.data.article : '',
    refused: '/article' in fieldErrors,
    onOpen: documentWindow ? (product) => documentWindow.open({ type: 'product', id: product }) : undefined,
  })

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
        setLoadError({ cause, of: 'definition' })
      })
    return () => controller.abort()
  }, [entity, attempt])

  useEffect(() => {
    const source = id ?? copyOf
    if (!source) return
    const controller = new AbortController()
    getRecord(entity, source, controller.signal).then(
      (record) => {
        if (controller.signal.aborted) return
        // A copy takes the values with the code left empty (a code is unique); a product's article starts empty too (decision 188).
        const own = entity === 'product' ? { code: '', article: '' } : { code: '' }
        setView(id ? { kind: 'edit', record } : { kind: 'new', initial: { ...record.data, ...own, isActive: true } })
      },
      (cause: unknown) => !controller.signal.aborted && setLoadError({ cause, of: 'record' }),
    )
    return () => controller.abort()
  }, [entity, id, copyOf, attempt])

  // Decision 122: a card with nothing typed in it reads its record again when shown; one with typed values keeps them, and
  // the server's version check refuses to save them over a newer record.
  useShownAgain(() => {
    tree.reload()
    // A card that never loaded has nothing to keep: being shown again is its second try.
    if (loadError) {
      setLoadError(null)
      setAttempt((now) => now + 1)
      return
    }
    if (view.kind !== 'edit' || busy || unsavedHere()) return
    const shown = view.record
    getRecord(entity, shown.id).then(
      (stored) => {
        if (unsavedHere()) return
        if (stored.version !== shown.version) {
          setBanner(null)
          setStale(false)
        }
        setView((now) => (now.kind === 'edit' && now.record === shown ? { kind: 'edit', record: stored } : now))
      },
      // What is on screen stays; saving it is still checked.
      () => {},
    )
  })

  const storedGroup = view.kind === 'edit' ? view.record.data.group : view.kind === 'new' ? view.initial?.group : undefined
  // Only a tree that holds the record's own group is offered: a select without it would read as "No group".
  const groupOffered = tree.groups.length > 0 && (!storedGroup || tree.groups.some((candidate) => candidate.id === storedGroup))

  /** Writes what the plan holds for a saved product; true when nothing is left of it. */
  async function writePlan(productId: string, plan: SellingPlan): Promise<boolean> {
    const still = await writeSelling(productId, plan, keys.current)
    setLeft(still)
    if (plan.price && !still?.plan.price) setPriced((count) => count + 1)
    return still === null
  }

  async function writeLeft(productId: string) {
    if (!left) return
    setBusy(true)
    try {
      setAllSaved(await writePlan(productId, left.plan))
    } finally {
      setBusy(false)
    }
  }

  async function save(data: Record<string, unknown>, then?: string, plan: SellingPlan | null = left?.plan ?? null) {
    if (view.kind === 'opening') return

    setBusy(true)
    setBanner(null)
    setStale(false)
    setFieldErrors({})
    setAllSaved(false)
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
      // The product is stored from here on: whatever fails now, the card goes on as that product's, so no later press makes another.
      const complete = plan === null || (await writePlan(saved.id, plan))
      if (complete && plan?.stock) setAllSaved(true)
      if (complete && then !== 'stay') {
        onClose()
        return
      }
      // The card stays open on what is stored now; a failed second read leaves the saved answer.
      const stored = await getRecord(entity, saved.id).catch(() => saved)
      refocus.current = document.activeElement?.id || null
      setView({ kind: 'edit', record: stored })
      setSaves((count) => count + 1)
    } catch (cause) {
      const fields = cause instanceof ProblemError ? refusal.fields(cause) : {}
      setFieldErrors(fields)
      // A refusal of fields on screen is said by the form, in its box and under each field (GH #822); the card's banner says
      // every other one, and one that points at a field the card does not show.
      const pointers = Object.keys(fields)
      const onScreen = (pointer: string) => definition !== null && activeFields(definition).some((field) => `/${field.name}` === pointer || pointer.startsWith(`/${field.name}/`))
      if (pointers.length === 0 || !pointers.every(onScreen)) setBanner({ cause })
      if (cause instanceof ProblemError) setStale(cause.code === 'metadata.record_stale')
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

  const worded = (cause: unknown) => refusal.text(cause)

  if (loadError) {
    return (
      <section className="records journal">
        <p role="alert" className="error">
          {loadError.of === 'definition'
            ? intl.formatMessage(message('record.definitionFailed'), { name: entity, reason: worded(loadError.cause) })
            : worded(loadError.cause)}
        </p>
        <ProductActions busy={false} readOnly onClose={onClose} />
      </section>
    )
  }

  if (!definition || view.kind === 'opening' || country === null) return <p>{intl.formatMessage(message('record.loading'))}</p>

  const leave = () => (unsavedHere() ? setAsking('close') : onClose())
  const notices = (
    <>
        {banner && (
          <p role="alert" className="error">
            {worded(banner.cause)}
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
        {asking === 'close' && <LeaveDialog onLeave={onClose} onStay={() => setAsking(null)} />}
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
  const storedRate = view.kind === 'edit' ? view.record.data.vatRate : view.initial.vatRate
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
  const newInitial =
    view.kind === 'new'
      ? { ...presets, ...(ratesOffered ? { vatRate: defaultVatRate(vatRates, today) } : {}), ...countryDefault(definition, country), ...view.initial }
      : undefined
  const form = {
    initial: view.kind === 'edit' ? view.record.data : newInitial,
    fieldErrors,
    onSubmit: (data: Record<string, unknown>, then?: string) =>
      void articles.beforeSave(data.article, () => {
        const plan = isNewProduct ? selling.plan(today) : undefined
        if (plan?.stock) setQuestion({ data, then, plan })
        else void save(data, then, plan)
      }),
    busy: busy || articles.checking,
    locale,
  }

  // The product card draws its VAT choice from the rates, so it waits for them: the form reads its start values once.
  if (entity === 'product' && (vatRates === null || calendar === null)) return null

  if (entity === 'product') {
    const record = view.kind === 'edit' ? view.record : null
    const name = record && typeof record.data.name === 'string' ? record.data.name : ''
    const textOf = (value: unknown) => (typeof value === 'string' ? value : '')
    const drawn = !record && selling.offered ? cardLayout(shownDefinition, START_COLUMNS) : cardLayout(shownDefinition)
    // Under the unit; a company that took the unit off the form still has the kind, which every product needs.
    const under = activeFields(drawn).some((field) => field.name === 'unit') ? 'unit' : 'kind'
    return (
      <section className="records journal product-card" {...articles.watch}>
        <div className="journal-heading">
          {/* A new card is headed as its window's tab is: the whole phrase is translated, not built around the entity's label. */}
          <h2>{name || (record ? intl.formatMessage(message('record.title.edit'), { name: pick(definition.label, locale) }) : intl.formatMessage(message('nav.document.new.product')))}</h2>
          {(!record || typed) && <span className="tag">{intl.formatMessage(message('form.unsaved'))}</span>}
          {record?.markedForDeletion && <span className="tag">{intl.formatMessage(message('product.marked'))}</span>}
          <span className="muted">{intl.formatMessage(message('product.catalog'))}</span>
        </div>
        {notices}
        {articles.dialog}
        {question && (
          <SellingQuestion
            product={textOf(question.data.name)}
            unit={textOf(question.data.unit) || null}
            currency={selling.currency}
            plan={question.plan}
            onYes={() => {
              setQuestion(null)
              void save(question.data, question.then, question.plan)
            }}
            onNo={() => setQuestion(null)}
          />
        )}
        {record && left && (
          <SellingMissing
            product={name}
            unit={textOf(record.data.unit) || null}
            left={left}
            busy={busy}
            onAgain={() => void writeLeft(record.id)}
            onOpenStock={openItem && (() => openItem('warehouse', 'warehouse.opening'))}
          />
        )}
        {allSaved && (
          <p role="status" className="muted">
            {intl.formatMessage(message('form.saved'))}
          </p>
        )}
        <CardSeries key={`series:${record?.id ?? 'new'}`} record={record} unsaved={unsavedHere} onMarked={reload}>
          {(mark, series) => (
            <>
              <MetadataForm
                key={record ? `${record.id}:${record.version}:${saves}` : 'new'}
                definition={drawn}
                {...form}
                className={!record && selling.offered && !shownDefinition.form?.layout ? 'card-form starts-selling' : 'card-form'}
                radios={['kind']}
                readOnly={!canWrite}
                onChanged={(event) => {
                  setTyped(true)
                  setAllSaved(false)
                  if (!record) selling.follow(event)
                }}
                after={record ? undefined : { field: under, node: selling.node }}
                checks={record ? undefined : selling.checks}
                extra={{ beside: 'kind', node: mark }}
                notes={{ article: articles.note }}
                actions={
                  <ProductActions
                    busy={form.busy}
                    readOnly={!canWrite}
                    onCopy={record && canWrite ? () => openCopy(record.id) : undefined}
                    onClose={leave}
                  />
                }
              />
              {series}
            </>
          )}
        </CardSeries>
        {record ? (
          <ProductPrices
            key={`${record.id}:${priced}`}
            productId={record.id}
            openItem={openItem}
            // A price added by hand stands: the one still waiting would be written over it.
            onAdded={(listId, validFrom) => setLeft((now) => afterPrice(now, listId, validFrom))}
          />
        ) : selling.pricedHere ? null : (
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
        definition={record ? shownDefinition : definitionToAdd(shownDefinition, user)}
        record={record}
        readOnly={record ? !canWrite : !canAdd}
        addsOnly={canAdd && !canWrite}
        formKey={record ? `${record.id}:${record.version}:${saves}` : 'new'}
        form={form}
        notices={notices}
        typed={typed}
        onTyped={() => setTyped(true)}
        onCopy={record && canAdd ? () => openCopy(record.id) : undefined}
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
