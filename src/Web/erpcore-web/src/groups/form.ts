import type { EntityDefinition, FieldDefinition } from '../metadata/types'
import type { Group } from './api'
import { treeRows } from './tree'

const GROUP = 'group'

/**
 * The definition with its hidden `group` field turned into a choice over the tree. Where it stands is the form layout's: a layout
 * that places `group` shows it there once, and one that does not leaves it to the fields the layout does not place (the cards put it
 * first in their extra column). A company that archived the field, or a definition without it, is left as it is.
 */
export function withGroupField(definition: EntityDefinition, groups: Group[], none: string): EntityDefinition {
  const field = definition.fields.find((candidate) => candidate.name === GROUP && !candidate.archived)
  if (!field) return definition

  const choice: FieldDefinition = {
    ...field,
    type: 'enum',
    hidden: false,
    emptyLabel: none,
    options: treeRows(groups).map((row) => ({ value: row.group.id, label: { en: row.path } })),
  }

  return { ...definition, fields: definition.fields.map((candidate) => (candidate === field ? choice : candidate)) }
}
