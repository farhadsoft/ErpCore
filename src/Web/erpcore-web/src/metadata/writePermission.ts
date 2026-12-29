import { can, type SessionUser } from '../auth/session'
import type { EntityDefinition } from './types'

/**
 * The right that adding or changing a record of an entity asks for on the server: the owning module's for records a module
 * stores, the metadata one for the company's own entities.
 */
const MODULE_ENTITIES: Record<string, string> = {
  product: 'catalog.write',
  customer: 'parties.write',
  supplier: 'parties.write',
}

export function recordWritePermission(entity: string): string {
  return Object.hasOwn(MODULE_ENTITIES, entity) ? MODULE_ENTITIES[entity] : 'metadata.records.write'
}

/** A right that adds a record of an entity and does nothing else, with the fields it may not fill (ERPCO-787). */
const ADD_ONLY: Record<string, { permission: string; closed: readonly string[] }> = {
  customer: { permission: 'parties.add_customer', closed: ['creditLimit', 'group'] },
}

const addOnly = (entity: string) => (Object.hasOwn(ADD_ONLY, entity) ? ADD_ONLY[entity] : undefined)

export function canAddRecord(user: SessionUser | null, entity: string): boolean {
  const narrower = addOnly(entity)
  return can(user, recordWritePermission(entity)) || (narrower !== undefined && can(user, narrower.permission))
}

/** The form of a new record as this member may fill it: without the fields that only the write right sets. */
export function definitionToAdd(definition: EntityDefinition, user: SessionUser | null): EntityDefinition {
  const narrower = addOnly(definition.name)
  if (!narrower || can(user, recordWritePermission(definition.name))) return definition
  return {
    ...definition,
    fields: definition.fields.map((field) => (narrower.closed.includes(field.name) ? { ...field, hidden: true } : field)),
  }
}
