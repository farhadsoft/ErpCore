import { useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../../documents/DocumentDialog'
import { useFailureText } from '../../documents/useFailureText'
import { listGroups, type Group } from '../../groups/api'
import { treeRows } from '../../groups/tree'
import { message, type MessageKey } from '../../i18n/locale'
import type { FillRequest } from './api'

export type FillKind = 'group' | 'without-price' | 'copy'

const TITLES: Record<FillKind, MessageKey> = {
  group: 'priceSetting.fill.group',
  'without-price': 'priceSetting.fill.withoutPrice',
  copy: 'priceSetting.fill.copy',
}

/** What one kind of filling still needs to know, asked before the products are read. */
export function FillDialog({
  kind,
  listIds,
  allLists,
  listName,
  date,
  onFill,
  onClose,
}: {
  kind: FillKind
  /** The document's price types, the ones a fill can write to. */
  listIds: string[]
  /** Every price type of the company, the ones a copy can read from. */
  allLists: ReadonlyArray<{ id: string; name: string }>
  listName: (id: string) => string
  /** The document's date. */
  date: string
  onFill: (request: FillRequest, keepTyped: boolean) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const failureText = useFailureText()
  const [groups, setGroups] = useState<Group[] | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)
  const [groupId, setGroupId] = useState('')
  const [target, setTarget] = useState(listIds[0] ?? '')
  const [source, setSource] = useState(() => allLists.find((list) => list.id !== listIds[0])?.id ?? '')
  const [on, setOn] = useState(date)
  const [keepTyped, setKeepTyped] = useState(true)

  useEffect(() => {
    if (kind !== 'group') return
    const abort = new AbortController()
    listGroups('/api/catalog/product-groups', abort.signal).then(
      (found) => !abort.signal.aborted && setGroups(found),
      (cause) => !abort.signal.aborted && setFailure({ cause }),
    )
    return () => abort.abort()
  }, [kind])

  const ready = kind === 'group' ? groupId !== '' : kind === 'copy' ? source !== '' && source !== target && on !== '' : true

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!ready) return
    if (kind === 'group') onFill({ mode: 'group', groupId, priceListIds: listIds, on: date }, true)
    else if (kind === 'without-price') onFill({ mode: 'without-price', priceListIds: [target], on: date }, true)
    else onFill({ mode: 'copy', fromListId: source, priceListIds: [target], on }, keepTyped)
  }

  const targetSelect = (label: MessageKey) => (
    <label>
      {t(label)}
      <select value={target} onChange={(event) => setTarget(event.target.value)}>
        {listIds.map((id) => (
          <option key={id} value={id}>
            {listName(id)}
          </option>
        ))}
      </select>
    </label>
  )

  return (
    <DocumentDialog title={t(TITLES[kind])} onClose={onClose}>
      <form className="dialog-fields" onSubmit={submit}>
        {kind === 'group' && (
          <>
            <label>
              {t('priceSetting.fill.groupName')}
              <select value={groupId} autoFocus onChange={(event) => setGroupId(event.target.value)}>
                <option value="">—</option>
                {treeRows(groups ?? []).map((row) => (
                  <option key={row.group.id} value={row.group.id}>
                    {row.path}
                  </option>
                ))}
              </select>
            </label>
            <p className="muted">{t('priceSetting.fill.group.note')}</p>
          </>
        )}
        {kind === 'without-price' && targetSelect('priceSetting.fill.without.list')}
        {kind === 'copy' && (
          <>
            <label>
              {t('priceSetting.fill.copy.from')}
              <select value={source} autoFocus onChange={(event) => setSource(event.target.value)}>
                <option value="">—</option>
                {allLists.map((list) => (
                  <option key={list.id} value={list.id}>
                    {list.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('priceSetting.fill.copy.on')}
              <input type="date" value={on} onChange={(event) => setOn(event.target.value)} />
            </label>
            {targetSelect('priceSetting.fill.copy.to')}
            <label className="check">
              <input type="checkbox" checked={keepTyped} onChange={(event) => setKeepTyped(event.target.checked)} />
              {t('priceSetting.fill.copy.keep')}
            </label>
            <p className="muted">{t('priceSetting.fill.copy.note')}</p>
          </>
        )}
        {failure && (
          <p role="alert" className="error">
            {failureText(failure.cause).text}
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button primary" disabled={!ready}>
            {t('priceSetting.fill.run')}
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {t('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
