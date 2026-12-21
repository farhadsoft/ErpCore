import type { Group } from './api'

/** A group with its place in the tree. `path` is the names from the top, for a choice out of context. */
export interface GroupRow {
  group: Group
  depth: number
  path: string
}

/** The flat list in tree order: every group before its subgroups, siblings in the order the server sent them (by name). */
export function treeRows(groups: Group[]): GroupRow[] {
  const children = new Map<string | null, Group[]>()
  for (const group of groups) {
    const siblings = children.get(group.parentId)
    if (siblings) siblings.push(group)
    else children.set(group.parentId, [group])
  }

  const rows: GroupRow[] = []
  const walk = (parentId: string | null, depth: number, prefix: string) => {
    for (const group of children.get(parentId) ?? []) {
      const path = prefix + group.name
      rows.push({ group, depth, path })
      walk(group.id, depth + 1, `${path} / `)
    }
  }
  walk(null, 0, '')
  return rows
}

/** The group and everything below it. */
export function subtreeIds(groups: Group[], id: string): Set<string> {
  const rows = treeRows(groups)
  const start = rows.findIndex((row) => row.group.id === id)
  const found = new Set([id])
  for (let index = start + 1; start >= 0 && index < rows.length && rows[index].depth > rows[start].depth; index++) {
    found.add(rows[index].group.id)
  }
  return found
}
