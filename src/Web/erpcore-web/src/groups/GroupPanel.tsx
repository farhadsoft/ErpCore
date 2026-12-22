import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { MoveIcon, PencilIcon, PlusIcon, TrashIcon } from '../components/icons'
import { SelectionDialog, type Search } from '../components/SelectionDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { createGroup, deleteGroup, moveGroup, renameGroup, type Group } from './api'
import { GroupTree } from './GroupTree'
import { subtreeIds, treeRows } from './tree'
import { useGroupWriteAccess } from './useGroups'
import { useFormValidation } from '../components/formValidation'

/** What the panel is asking for: a name (of a new or an existing group), a new parent, or a yes to a delete. */
type Asking = { kind: 'create' } | { kind: 'rename' | 'move' | 'delete'; group: Group }

/**
 * The tree beside a list, with the writes on it for a user who may make them: a new group goes under the selected one, or on
 * the top level under All.
 */
export function GroupPanel({
  path,
  groups,
  loadError,
  selected,
  onSelect,
  onChanged,
}: {
  path: string
  groups: Group[]
  loadError: { cause: unknown } | null
  selected: string | null
  onSelect: (id: string | null) => void
  /** The tree was written, or refused a write because it had changed: read it again. */
  onChanged: () => void
}) {
  const intl = useIntl()
  const validation = useFormValidation()
  const refusal = useRecordRefusal()
  const mayWrite = useGroupWriteAccess(path)
  const [asking, setAsking] = useState<Asking | null>(null)
  const [name, setName] = useState('')
  const [refused, setRefused] = useState<{ cause: unknown } | null>(null)
  const [busy, setBusy] = useState(false)

  const current = groups.find((group) => group.id === selected)
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)

  function ask(next: Asking) {
    setRefused(null)
    setName(next.kind === 'rename' ? next.group.name : '')
    setAsking(next)
  }

  async function write(change: () => Promise<unknown>) {
    setBusy(true)
    setRefused(null)
    try {
      await change()
      setAsking(null)
    } catch (cause) {
      setRefused({ cause })
      // A move or a delete has no form to keep; a refused name stays typed.
      setAsking((open) => (open?.kind === 'create' || open?.kind === 'rename' ? open : null))
    } finally {
      setBusy(false)
      onChanged()
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (busy || !asking) return
    if (asking.kind === 'create') {
      void write(() => createGroup(path, name, current?.id ?? null))
    } else if (asking.kind === 'rename') {
      void write(() => renameGroup(path, asking.group, name))
    }
  }

  const moving = asking?.kind === 'move' ? asking.group : null

  return (
    <aside className="group-panel">
      <div className="group-head">
        <h3>{t('groups.title')}</h3>
        {mayWrite && (
          <div className="group-actions">
            <button type="button" className="journal-button" disabled={busy} aria-label={t('groups.create')} title={t('groups.create')} onClick={() => ask({ kind: 'create' })}>
              <PlusIcon />
            </button>
            <button type="button" className="journal-button" disabled={busy || !current} aria-label={t('groups.rename')} title={t('groups.rename')} onClick={() => current && ask({ kind: 'rename', group: current })}>
              <PencilIcon />
            </button>
            <button type="button" className="journal-button" disabled={busy || !current} aria-label={t('groups.move')} title={t('groups.move')} onClick={() => current && ask({ kind: 'move', group: current })}>
              <MoveIcon />
            </button>
            <button type="button" className="journal-button" disabled={busy || !current} aria-label={t('groups.delete')} title={t('groups.delete')} onClick={() => current && ask({ kind: 'delete', group: current })}>
              <TrashIcon />
            </button>
          </div>
        )}
      </div>
      {(asking?.kind === 'create' || asking?.kind === 'rename') && (
        <form
          className="group-name"
          {...validation.form(submit)}
          onKeyDown={(event) => {
            if (event.key === 'Escape') setAsking(null)
          }}
        >
          {validation.alert}
          <label>
            {t('groups.name')}
            <input type="text" required maxLength={200} autoFocus value={name} onChange={(event) => setName(event.target.value)} />
          </label>
          <button type="submit" className="journal-button" disabled={busy}>
            {t('record.save')}
          </button>
          <button type="button" className="journal-button" onClick={() => setAsking(null)}>
            {t('journal.confirm.cancel')}
          </button>
        </form>
      )}
      {(refused ?? loadError) && (
        <p role="alert" className="error">
          {refusal.text((refused ?? loadError)!.cause)}
        </p>
      )}
      <GroupTree
        groups={groups}
        selected={selected}
        onSelect={(id) => {
          // What was asked or refused was about the group chosen before.
          setAsking(null)
          setRefused(null)
          onSelect(id)
        }}
      />
      {moving && (
        <MoveDialog
          group={moving}
          groups={groups}
          onClose={() => setAsking(null)}
          onChoose={(parentId) => {
            setAsking(null)
            void write(() => moveGroup(path, moving, parentId))
          }}
        />
      )}
      {asking?.kind === 'delete' && (
        <ConfirmDialog
          title={t('groups.deleteTitle', { name: asking.group.name })}
          message={t('groups.deleteText')}
          confirmLabel={t('groups.delete')}
          cancelLabel={t('journal.confirm.cancel')}
          onCancel={() => setAsking(null)}
          onConfirm={() => {
            const group = asking.group
            setAsking(null)
            void write(async () => {
              await deleteGroup(path, group)
              onSelect(group.parentId)
            })
          }}
        />
      )}
    </aside>
  )
}

/** The new parent, chosen in the selection window: the top level, or any group outside the one that moves. */
function MoveDialog({
  group,
  groups,
  onChoose,
  onClose,
}: {
  group: Group
  groups: Group[]
  onChoose: (parentId: string | null) => void
  onClose: () => void
}) {
  const intl = useIntl()
  // Built once: a new function on every render would restart the dialog's search.
  const [search] = useState<Search>(() => {
    const moved = subtreeIds(groups, group.id)
    const top = intl.formatMessage(message('groups.top'))
    const choices = [
      { id: '', label: top, cells: [top] },
      ...treeRows(groups)
        .filter((row) => !moved.has(row.group.id))
        .map((row) => ({ id: row.group.id, label: row.path, cells: [row.path] })),
    ]
    return (query: string) =>
      Promise.resolve(choices.filter((choice) => choice.label.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase())))
  })

  return (
    <SelectionDialog
      title={intl.formatMessage(message('groups.moveTitle'), { name: group.name })}
      columns={[intl.formatMessage(message('groups.path'))]}
      search={search}
      initialQuery=""
      onChoose={(row) => onChoose(row.id || null)}
      onClose={onClose}
    />
  )
}
