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
