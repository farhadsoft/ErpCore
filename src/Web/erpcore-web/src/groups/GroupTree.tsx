import { useIntl } from 'react-intl'
import { moveFocus } from '../components/arrowKeys'
import { message } from '../i18n/locale'
import type { Group } from './api'
import { treeRows } from './tree'

/**
 * "All" and the tree under it, one button a group, always open (the server allows five levels). Tab and Enter work as on any
 * button; the arrows, Home and End move between them. `selected` null is All, which also holds what has no group.
 */
export function GroupTree({
  groups,
  selected,
  onSelect,
}: {
  groups: Group[]
  selected: string | null
  onSelect: (id: string | null) => void
}) {
  const intl = useIntl()
  const item = (id: string | null, name: string, depth: number) => (
    <li key={id ?? ''}>
      <button
        type="button"
        className="group-node"
        style={{ paddingInlineStart: `calc(var(--group-indent) * ${depth} + var(--group-inset))` }}
        aria-current={selected === id ? 'true' : undefined}
        onClick={() => onSelect(id)}
      >
        {name}
      </button>
    </li>
  )

  return (
    <ul
      className="group-tree"
      aria-label={intl.formatMessage(message('groups.title'))}
      onKeyDown={(event) => moveFocus(event, 'vertical')}
    >
      {item(null, intl.formatMessage(message('groups.all')), 0)}
      {treeRows(groups).map((row) => item(row.group.id, row.group.name, row.depth + 1))}
    </ul>
  )
}
