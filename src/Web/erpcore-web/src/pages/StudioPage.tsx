import { type RefObject, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import {
  type OverlayView,
  type OverlayVersions,
  applyOverlay,
  getOverlay,
  getVersions,
  previewOverlay,
  rollbackOverlay,
} from '../studio/api'
import {
  addField,
  archiveCustomField,
  changeOptions,
  enumOptions,
  fieldName,
  hideBaseField,
  hideCustomField,
  markPersonal,
  optionDrafts,
  relabelBaseField,
  relabelCustomField,
  reorder,
  type OptionDraft,
  type OptionProblem,
  type PatchOperation,
} from '../studio/patch'
import { OptionsEditor } from '../studio/OptionsEditor'
import { ReferenceTarget } from '../studio/ReferenceTarget'
import { studioRefusal } from '../studio/refusal'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { referenceOf, useReason } from '../i18n/useProblemTitle'
import { isSaveKey, useShellKey } from '../components/shellKeys'
import { getDefinition, ProblemError } from '../metadata/api'
import { pick } from '../metadata/fields'
import type { EntityDefinition, FieldDefinition, FieldOption, FieldType, LocalizedText } from '../metadata/types'
import { AskAiPanel, type AiAnswer, type Previewed } from '../studio/AskAiPanel'
import { useUnsavedChanges } from '../unsaved'
import { useAuth } from '../auth/AuthProvider'
import { isLimited } from '../auth/session'

const FIELD_TYPES: FieldType[] = ['string', 'text', 'number', 'money', 'date', 'boolean', 'enum', 'reference']

/** The overlay schema's own limits (`entity-overlay.schema.json`), said here before the server refuses them in schema terms. */
const MAX_NAME = 50
const MAX_PRECISION = 18

const NO_OPTIONS: OptionDraft[] = [{ value: '', label: '' }]

/** The Studio's own words, in the user's language. */
function useText() {
  const intl = useIntl()
  return (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
}

type Text = ReturnType<typeof useText>

const typeName = (text: Text, type: FieldType) => text(`studio.type.${type}`)

const optionProblem = (text: Text) => (problem: OptionProblem) =>
  problem.kind === 'noValue'
    ? text('studio.options.noValue', { label: problem.label })
    : problem.kind === 'twice'
      ? text('studio.options.twice', { value: problem.value })
      : text('studio.options.none')

interface Change {
  operation: MessageKey
  field: string
  before: string
  after: string
}

/** What the previewed definition would change, field by field, for the preview card. */
function changesOf(stored: FieldDefinition[], effective: FieldDefinition[], locale: string, text: Text): Change[] {
  const before = new Map(stored.map((field, index) => [field.name, { field, index }]))
  const yes = (value: boolean | undefined) => text(value === true ? 'studio.yes' : 'studio.no')
  const options = (field: FieldDefinition) => (field.options ?? []).map((option) => pick(option.label, locale)).join(', ')
  const changes: Change[] = []
  effective.forEach((next, index) => {
    const was = before.get(next.name)
    const field = next.name
    if (!was) {
      const named = `${field} — ${pick(next.label, locale)}`
      changes.push({ operation: 'studio.change.added', field: named, before: '—', after: typeName(text, next.type) })
      return
    }

    const add = (operation: MessageKey, from: string, to: string) => {
      if (from !== to) changes.push({ operation, field, before: from, after: to })
    }
    add('studio.column.label', pick(was.field.label, locale), pick(next.label, locale))
    add('studio.column.hidden', yes(was.field.hidden), yes(next.hidden))
    add('studio.column.archived', yes(was.field.archived), yes(next.archived))
    add('studio.column.personal', yes(was.field.personal), yes(next.personal))
    add('studio.options', options(was.field), options(next))
    add('studio.column.order', String(was.index + 1), String(index + 1))
  })
  return changes
}

interface Pending {
  patch: PatchOperation[]
  effective: EntityDefinition
  /** The overlay version the preview was made from, and the one Apply sends. */
  baseVersion: number
  /** Set when the assistant proposed this change; it goes with the preview. */
  ai?: AiAnswer
  /** Set when the add-field form proposed this change: its draft as previewed, spent on apply if the form still holds it. */
  adds?: string
  /** Set when the options editor proposed this change, likewise: the field, and the editor as previewed. */
  chosen?: { name: string; draft: string }
}

/** The options editor of one existing enum field. */
interface Choosing {
  name: string
  /** The options the editor started from, to notice that they changed underneath it. */
  opened: string
  rows: OptionDraft[]
}

interface Props {
  entity: string
  /** The top bar's assistant button brought the user here: its panel takes the focus. */
  focusAssistant?: boolean
  onAssistantFocused?: () => void
}

/**
 * The Studio's field editor: it reads the active overlay and proposes every change as a patch the server previews, then applies
 * with the version it read. Nothing here writes a definition directly — preview, apply, history and rollback are the only calls.
 */
export function StudioPage({ entity, focusAssistant, onAssistantFocused }: Props) {
  const limited = isLimited(useAuth().user)
  const text = useText()
  const reasonOf = useReason()
  const locale = useIntl().locale.split('-')[0]
  const format = useDisplayFormat()

  const [definition, setDefinition] = useState<EntityDefinition | null>(null)
  const [overlay, setOverlay] = useState<OverlayView | null>(null)
  const [versions, setVersions] = useState<OverlayVersions | null>(null)
  const [loadError, setLoadError] = useState<{ cause: unknown } | null>(null)
  const [generation, setGeneration] = useState(0)
  const [pending, setPending] = useState<Pending | null>(null)
  const [banner, setBanner] = useState<string | null>(null)
  const [stale, setStale] = useState(false)
  const [busy, setBusy] = useState(false)
  const [editing, setEditing] = useState<string | null>(null)
  const [draftLabel, setDraftLabel] = useState('')
  const [choosing, setChoosing] = useState<Choosing | null>(null)
  // Counts the drafts of the form below that were applied; each one starts the form again, empty.
  const [added, setAdded] = useState(0)
  // What the add-field form holds right now.
  const addDraft = useRef('')
  // Previews, applies and rollbacks started. The newest wins: a preview, or the assistant's answer, that comes back after a
  // newer one has started is dropped.
  const changes = useRef(0)

  // A previewed patch that is not applied, or a label or options draft still open: a reload would lose it.
  useUnsavedChanges(pending !== null || editing !== null || choosing !== null)

  useEffect(() => {
    const controller = new AbortController()
    Promise.all([
      getDefinition(entity, controller.signal),
      getOverlay(entity, controller.signal),
      getVersions(entity, controller.signal),
    ])
      .then(([nextDefinition, nextOverlay, nextVersions]) => {
        if (controller.signal.aborted) return
        setDefinition(nextDefinition)
        setOverlay(nextOverlay)
        setVersions(nextVersions)
        setLoadError(null)
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return
        setLoadError({ cause })
      })
    return () => controller.abort()
  }, [entity, generation])

  /** Why a change was refused: in the Studio's words where the server says which field it was, else as anywhere in the app. */
  function refusalOf(cause: ProblemError, change: PatchOperation[] | 'rollback'): string {
    const said = studioRefusal(cause, change, definition?.fields ?? [], overlay?.overlay.customFields ?? [], locale)
    if (!said) return reasonOf(cause)
    const types = said.types && { type: typeName(text, said.types.type), earlier: typeName(text, said.types.earlier) }
    return text(said.id, { ...said.values, ...types }) + referenceOf(cause)
  }

  function report(cause: unknown, change: PatchOperation[] | 'rollback' = []) {
    if (cause instanceof ProblemError) {
      if (cause.code === 'metadata.overlay_stale') {
        setBanner(null)
        setStale(true)
        setPending(null)
        return
      }

      setBanner(refusalOf(cause, change))
      setStale(false)
      return
    }

    setBanner(reasonOf(cause))
    setStale(false)
  }

  async function preview(
    patch: PatchOperation[],
    origin: Partial<Pick<Pending, 'baseVersion' | 'ai' | 'adds' | 'chosen'>> = {},
  ): Promise<Previewed> {
    if (!overlay) return 'refused'
    const baseVersion = origin.baseVersion ?? overlay.version
    const mine = ++changes.current
    setBusy(true)
    setBanner(null)
    setStale(false)
    try {
      const result = await previewOverlay(entity, baseVersion, patch)
      if (mine !== changes.current) return 'superseded'
      setPending({ ...origin, patch, effective: result.effective, baseVersion })
      return 'shown'
    } catch (cause) {
      if (mine !== changes.current) return 'superseded'
      report(cause, patch)
      return cause instanceof ProblemError && cause.code === 'metadata.overlay_stale' ? 'stale' : 'refused'
    } finally {
      // The newer change is still loading; it ends the busy state itself.
      if (mine === changes.current) setBusy(false)
    }
  }

  async function apply() {
    if (!pending) return
    changes.current += 1
    setBusy(true)
    setBanner(null)
    setStale(false)
    try {
      await applyOverlay(entity, pending.baseVersion, pending.patch)
      setPending(null)
      // Read after the request: what was typed since the preview, or while applying, is new work and stays.
      if (pending.adds === addDraft.current) setAdded((value) => value + 1)
      setChoosing((current) => (pending.chosen?.draft === JSON.stringify(current) ? null : current))
      setGeneration((value) => value + 1)
    } catch (cause) {
      report(cause, pending.patch)
    } finally {
      setBusy(false)
    }
  }

  // The version is read first: a failed read stays in the assistant's panel instead of replacing the page with a load error.
  async function reload(): Promise<number> {
    const { version } = await getOverlay(entity)
    setBanner(null)
    setStale(false)
    setGeneration((value) => value + 1)
    return version
  }

  async function rollback(toVersion: number) {
    if (!versions) return
    changes.current += 1
    setBusy(true)
    setBanner(null)
    setStale(false)
    try {
      await rollbackOverlay(entity, versions.activeVersion, toVersion)
      setPending(null)
      setGeneration((value) => value + 1)
    } catch (cause) {
      report(cause, 'rollback')
    } finally {
      setBusy(false)
    }
  }

  // Back to what is stored: the waiting change to this very property is withdrawn, not previewed as a change to nothing.
  function change<T>(patch: PatchOperation[], next: T, stored: T) {
    if (next === stored && pending?.patch.length === 1 && pending.patch[0].path === patch[0].path) {
      setPending(null)
      return
    }

    void preview(patch)
  }

  function saveLabel(field: FieldDefinition, custom: number | undefined, shown: string) {
    const typed = draftLabel.trim()
    setEditing(null)
    if (typed === '' || typed === shown) return

    const label: LocalizedText = { en: typed }
    change(custom === undefined ? relabelBaseField(field.name, label) : relabelCustomField(custom, label), typed, pick(field.label, locale))
  }

  useShellKey((event) => {
    if (!isSaveKey(event) || !pending) return false
    if (!event.repeat && !busy) void apply()
    return true
  })

  if (loadError) {
    return (
      <p role="alert" className="error">
        {reasonOf(loadError.cause)}
      </p>
    )
  }

  if (!definition || !overlay || !versions) return <p>{text('studio.loading')}</p>

  const custom = new Map((overlay.overlay.customFields ?? []).map((field, index) => [field.name, index]))
  const names = definition.fields.map((field) => field.name)
  const storedOptions = (name: string) => overlay.overlay.customFields?.[custom.get(name) ?? -1]?.options ?? []
  const effective = new Map((pending?.effective.fields ?? []).map((field) => [field.name, field]))
  const changed = pending ? changesOf(definition.fields, pending.effective.fields, locale, text) : []
  const touched = new Set(changed.map((entry) => entry.field))

  return (
    <section className="studio">
      <div className="studio-head">
        <h2>{text('studio.title', { entity: pick(definition.label, locale) })}</h2>
        <span className="muted">{text('studio.subtitle')}</span>
        <span className="studio-badge">{text('studio.version', { version: overlay.version })}</span>
      </div>

      <div className="journal-toolbar list-toolbar">
        {pending ? (
          <>
            <button
              type="button"
              className="journal-button primary"
              aria-keyshortcuts="Control+S"
              onClick={() => void apply()}
              disabled={busy}
            >
              {text('studio.apply')}
              <kbd aria-hidden="true">Ctrl+S</kbd>
            </button>
            <button type="button" className="journal-button" onClick={() => setPending(null)} disabled={busy}>
              {text('studio.discard')}
            </button>
            <span className="studio-unapplied">{text('studio.notApplied', { count: pending.patch.length })}</span>
          </>
        ) : (
          <span className="muted">{text('studio.nothingToApply')}</span>
        )}
      </div>

      {(banner || stale) && (
        <p role="alert" className="error">
          {stale ? text('studio.stale') : banner}
          {stale && (
            <>
              {' '}
              <button type="button" className="journal-button" onClick={() => setGeneration((value) => value + 1)}>
                {text('studio.reload')}
              </button>
            </>
          )}
        </p>
      )}

      <div className="studio-columns">
        <div className="studio-main">
          <div className="studio-scroll">
            <table className="studio-table studio-fields">
              <thead>
                <tr>
                  <th scope="col">{text('studio.column.order')}</th>
                  <th scope="col">{text('studio.column.label')}</th>
                  <th scope="col">{text('studio.column.code')}</th>
                  <th scope="col">{text('studio.column.type')}</th>
                  <th scope="col">{text('studio.column.required')}</th>
                  <th scope="col">{text('studio.column.hidden')}</th>
                  <th scope="col">{text('studio.column.archived')}</th>
                  <th scope="col">{text('studio.column.personal')}</th>
                  <th scope="col">{text('studio.column.note')}</th>
                </tr>
              </thead>
              <tbody>
                {definition.fields.map((field, index) => {
                  const indexInOverlay = custom.get(field.name)
                  const next = effective.get(field.name) ?? field
                  const label = pick(next.label, locale)
                  const hidden = next.hidden === true
                  const archived = next.archived === true
                  const personal = next.personal === true
                  return (
                    <tr
                      key={field.name}
                      className={[next.archived ? 'archived' : '', touched.has(field.name) ? 'changed' : ''].join(' ').trim() || undefined}
                    >
                      <td className="studio-order">
                        <button
                          type="button"
                          className="journal-button"
                          aria-label={text('studio.moveUp', { field: field.name })}
                          disabled={index === 0}
                          onClick={() => void preview(reorder(move(names, index, -1)))}
                        >
                          ↑
                        </button>
                        <button
                          type="button"
                          className="journal-button"
                          aria-label={text('studio.moveDown', { field: field.name })}
                          disabled={index === names.length - 1}
                          onClick={() => void preview(reorder(move(names, index, 1)))}
                        >
                          ↓
                        </button>
                      </td>
                      <td className="studio-name">
                        <input
                          type="text"
                          className="studio-label"
                          aria-label={text('studio.labelOf', { field: field.name })}
                          value={editing === field.name ? draftLabel : label}
                          onChange={(event) => {
                            setDraftLabel(event.target.value)
                            setEditing(event.target.value === label ? null : field.name)
                          }}
                          onKeyDown={(event) => {
                            if (event.key === 'Enter' && editing === field.name) saveLabel(field, indexInOverlay, label)
                            if (event.key === 'Escape') setEditing(null)
                          }}
                          onBlur={() => {
                            if (editing === field.name) saveLabel(field, indexInOverlay, label)
                          }}
                        />
                      </td>
                      <td className="studio-code">
                        <code>{field.name}</code>
                      </td>
                      <td className="studio-type">
                        {typeName(text, field.type)}
                        {indexInOverlay !== undefined && field.type === 'enum' && (
                          <button
                            type="button"
                            className="studio-link"
                            aria-label={text('studio.editOptionsOf', { field: field.name })}
                            onClick={() => {
                              if (choosing?.name === field.name) return
                              const stored = storedOptions(field.name)
                              setChoosing({
                                name: field.name,
                                opened: JSON.stringify(stored),
                                rows: optionDrafts(stored, locale),
                              })
                            }}
                          >
                            {text('studio.editOptions')}
                          </button>
                        )}
                      </td>
                      <td data-label={text('studio.column.required')}>
                        <label className="studio-switch">
                          <input
                            type="checkbox"
                            aria-label={text('studio.requiredOf', { field: field.name })}
                            checked={field.required === true}
                            disabled
                          />
                        </label>
                      </td>
                      <td data-label={text('studio.column.hidden')}>
                        <label className="studio-switch">
                          <input
                            type="checkbox"
                            aria-label={text('studio.hideField', { field: field.name })}
                            checked={hidden}
                            onChange={() =>
                              change(
                                indexInOverlay === undefined
                                  ? hideBaseField(field.name, !hidden)
                                  : hideCustomField(indexInOverlay, !hidden),
                                !hidden,
                                field.hidden === true,
                              )
                            }
                          />
                        </label>
                      </td>
                      <td data-label={text('studio.column.archived')}>
                        {indexInOverlay === undefined ? (
                          <span>—</span>
                        ) : (
                          <label className="studio-switch">
                            <input
                              type="checkbox"
                              aria-label={text('studio.archiveField', { field: field.name })}
                              checked={archived}
                              onChange={() =>
                                change(archiveCustomField(indexInOverlay, !archived), !archived, field.archived === true)
                              }
                            />
                          </label>
                        )}
                      </td>
                      <td data-label={text('studio.column.personal')}>
                        {indexInOverlay === undefined ? (
                          <span>—</span>
                        ) : (
                          <label className="studio-switch">
                            <input
                              type="checkbox"
                              aria-label={text('studio.personalOf', { field: field.name })}
                              checked={personal}
                              disabled={field.personal === true}
                              title={text(field.personal === true ? 'studio.personalLock' : 'studio.personalMark')}
                              onChange={() => change(markPersonal(indexInOverlay), !personal, field.personal === true)}
                            />
                          </label>
                        )}
                      </td>
                      <td className="studio-note">
                        {indexInOverlay === undefined && (
                          <span className="studio-badge" title={text('studio.system.note')}>
                            {text('studio.system')}
                          </span>
                        )}
                        {touched.has(field.name) && <span className="studio-badge changed">{text('studio.changed')}</span>}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>

          {choosing && (
            <EditOptions
              key={choosing.name}
              name={choosing.name}
              rows={choosing.rows}
              onChange={(rows) => setChoosing({ ...choosing, rows })}
              onPreview={() => {
                const index = custom.get(choosing.name)
                if (index === undefined || JSON.stringify(storedOptions(choosing.name)) !== choosing.opened) {
                  return text('studio.options.stale')
                }

                const result = enumOptions(choosing.rows, locale, optionProblem(text))
                if ('problem' in result) return result.problem

                const chosen = { name: choosing.name, draft: JSON.stringify(choosing) }
                void preview(changeOptions(index, result.options), { chosen })
                return null
              }}
              onCancel={() => {
                setChoosing(null)
                if (pending?.chosen) setPending(null)
              }}
              busy={busy}
            />
          )}

          <div className="studio-cards">
            <AddField
              key={added}
              draftRef={addDraft}
              onPreview={(patch, draft) => void preview(patch, { adds: draft })}
              busy={busy}
            />

            <section className="studio-card preview" aria-live="polite">
              {pending ? (
                <>
                  <h3>{text('studio.preview.count', { count: pending.patch.length })}</h3>
                  {changed.length > 0 && (
                    <div className="studio-scroll">
                      <table className="studio-table">
                        <thead>
                          <tr>
                            <th scope="col">{text('studio.preview.operation')}</th>
                            <th scope="col">{text('studio.preview.field')}</th>
                            <th scope="col">{text('studio.preview.values')}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {changed.map((entry) => (
                            <tr key={`${entry.operation}:${entry.field}`}>
                              <td>{text(entry.operation)}</td>
                              <td>
                                <code>{entry.field}</code>
                              </td>
                              <td>
                                {entry.before} → <strong>{entry.after}</strong>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </>
              ) : (
                <h3>{text('studio.preview.title')}</h3>
              )}
              <p className="muted">{text('studio.preview.note')}</p>
            </section>
          </div>

          <section className="studio-card">
            <h3>{text('studio.history', { entity: pick(definition.label, locale) })}</h3>
            <div className="studio-scroll">
              <table className="studio-table">
                <thead>
                  <tr>
                    <th scope="col">{text('studio.history.version')}</th>
                    <th scope="col">{text('studio.history.basedOn')}</th>
                    <th scope="col">{text('studio.history.created')}</th>
                    <th scope="col">{text('studio.history.active')}</th>
                    <th scope="col" />
                  </tr>
                </thead>
                <tbody>
                  {[
                    ...versions.versions,
                    { version: 0, basedOn: null, createdAt: null, active: versions.activeVersion === 0 },
                  ].map((row) => (
                    <tr key={row.version}>
                      <td>{row.version}</td>
                      <td>{row.basedOn ?? '—'}</td>
                      <td className="date">
                        {row.createdAt === null ? text('studio.history.base') : formatDateTime(row.createdAt, format)}
                      </td>
                      <td>{row.active ? text('studio.yes') : ''}</td>
                      <td>
                        {!row.active && (
                          <button type="button" className="journal-button" onClick={() => void rollback(row.version)} disabled={busy}>
                            {text('studio.history.rollback')}
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        </div>

        {/* The host refuses the assistant to a member limited to some shops (GH #620). */}
        {!limited && (
          <aside className="studio-side">
            <AskAiPanel
              entity={entity}
              baseVersion={overlay.version}
              busy={busy}
              answer={pending?.ai}
              changes={() => changes.current}
              onProposal={({ patch, baseVersion, rationale, warnings }) =>
                preview(patch, { baseVersion, ai: { rationale, warnings } })
              }
              onStale={(cause) => report(cause)}
              onReload={reload}
              focusRequested={focusAssistant}
              onFocused={onAssistantFocused}
            />
          </aside>
        )}
      </div>
    </section>
  )
}

function move(names: string[], index: number, delta: number): string[] {
  const target = index + delta
  if (target < 0 || target >= names.length) return names
  const next = [...names]
  const moved = next[index]
  next[index] = next[target]
  next[target] = moved
  return next
}

/** The options of an existing enum field; `onPreview` answers why it could not preview them, or null. */
function EditOptions({
  name,
  rows,
  onChange,
  onPreview,
  onCancel,
  busy,
}: {
  name: string
  rows: OptionDraft[]
  onChange: (rows: OptionDraft[]) => void
  onPreview: () => string | null
  onCancel: () => void
  busy: boolean
}) {
  const text = useText()
  const [problem, setProblem] = useState<string | null>(null)

  return (
    <section className="studio-card">
      <h3>{text('studio.optionsOf', { field: name })}</h3>
      <OptionsEditor options={rows} onChange={onChange} />
      {problem && <p className="field-error">{problem}</p>}
      <div className="studio-actions">
        <button type="button" className="journal-button" onClick={() => setProblem(onPreview())} disabled={busy}>
          {text('studio.options.preview')}
        </button>
        <button type="button" className="journal-button" onClick={onCancel} disabled={busy}>
          {text('studio.cancel')}
        </button>
      </div>
    </section>
  )
}

/** The add-field form: the name is `x_`-prefixed and slugged, and the label is what the list and form show. */
function AddField({
  draftRef,
  onPreview,
  busy,
}: {
  draftRef: RefObject<string>
  onPreview: (patch: PatchOperation[], draft: string) => void
  busy: boolean
}) {
  const text = useText()
  const locale = useIntl().locale.split('-')[0]
  const [nameText, setNameText] = useState('')
  const [label, setLabel] = useState('')
  const [type, setType] = useState<FieldType>('string')
  const [precision, setPrecision] = useState('2')
  const [required, setRequired] = useState(false)
  const [personal, setPersonal] = useState(false)
  const [options, setOptions] = useState<OptionDraft[]>(NO_OPTIONS)
  const [target, setTarget] = useState('')
  const [problem, setProblem] = useState<string | null>(null)

  // Nothing here reaches a preview until "Add" is clicked, so the draft is unsaved work in its own right.
  useUnsavedChanges(
    nameText !== '' ||
      label !== '' ||
      type !== 'string' ||
      precision !== '2' ||
      required ||
      personal ||
      target !== '' ||
      options.some((option) => option.value !== '' || option.label !== ''),
  )

  const draft = JSON.stringify([nameText, label, type, precision, required, personal, options, target])
  useLayoutEffect(() => {
    draftRef.current = draft
  })

  const name = fieldName(nameText)
  const decimal = type === 'number' || type === 'money'

  function create() {
    if (name === 'x_') {
      setProblem(text('studio.add.noName'))
      return
    }

    if (name.length > MAX_NAME) {
      setProblem(text('studio.add.nameTooLong', { max: MAX_NAME, count: name.length }))
      return
    }

    if (decimal && (!/^\d{1,2}$/.test(precision) || Number(precision) > MAX_PRECISION)) {
      setProblem(text('studio.add.precision'))
      return
    }

    let choices: FieldOption[] | undefined
    if (type === 'enum') {
      const result = enumOptions(options, locale, optionProblem(text))
      if ('problem' in result) {
        setProblem(result.problem)
        return
      }
      choices = result.options
    }

    if (type === 'reference' && target === '') {
      setProblem(text('studio.add.noTarget'))
      return
    }

    const typed = label.trim()
    setProblem(null)
    onPreview(
      addField({
        name,
        type,
        label: { en: typed === '' ? nameText.trim() : typed },
        precision: decimal ? Number.parseInt(precision, 10) : undefined,
        required,
        personal,
        reference: type === 'reference' ? target : undefined,
        options: choices,
      }),
      draft,
    )
  }

  return (
    <fieldset className="studio-card add-field">
      <legend>{text('studio.add.title')}</legend>
      <label>
        {text('studio.add.name')}
        <span className="prefix">x_</span>
        <input
          type="text"
          value={nameText}
          placeholder={text('studio.add.name.example')}
          onChange={(event) => setNameText(event.target.value)}
        />
      </label>
      <small>
        {text('studio.add.becomes')} <code>{name === 'x_' ? 'x_…' : name}</code>
      </small>
      <label>
        {text('studio.column.label')}
        <input type="text" value={label} placeholder={text('studio.add.label.example')} onChange={(event) => setLabel(event.target.value)} />
      </label>
      <label>
        {text('studio.column.type')}
        <select value={type} onChange={(event) => setType(event.target.value as FieldType)}>
          {FIELD_TYPES.map((option) => (
            <option key={option} value={option}>
              {typeName(text, option)}
            </option>
          ))}
        </select>
      </label>
      {decimal && (
        <label>
          {text('studio.add.decimals')}
          <input
            type="text"
            inputMode="numeric"
            value={precision}
            onChange={(event) => setPrecision(event.target.value)}
          />
        </label>
      )}
      {type === 'enum' && <OptionsEditor options={options} onChange={setOptions} />}
      {type === 'reference' && <ReferenceTarget value={target} onChange={setTarget} />}
      <label className="field-inline">
        <input type="checkbox" checked={required} onChange={(event) => setRequired(event.target.checked)} />
        {text('studio.column.required')}
      </label>
      <label className="field-inline">
        <input type="checkbox" checked={personal} onChange={(event) => setPersonal(event.target.checked)} />
        {text('studio.add.personal')}
      </label>
      {problem && <p className="field-error">{problem}</p>}
      <button type="button" className="journal-button" onClick={create} disabled={busy}>
        {text('studio.add.preview')}
      </button>
    </fieldset>
  )
}
