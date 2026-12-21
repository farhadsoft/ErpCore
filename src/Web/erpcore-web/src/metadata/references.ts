import { getDefinition, listRecords } from './api'
import { activeFields, displayField } from './fields'
import type { EntityDefinition, RecordView } from './types'

/** One request carries at most this many ids, the API's own bound on an `in` filter. */
const MAX_IDS = 50

const definitions = new Map<string, Promise<EntityDefinition>>()

/**
 * The definition of a target entity, loaded once per company and entity. A tenant switch without a reload must never reuse another
 * company's definition (an overlay changes the fields), so the tenant is part of the key.
 */
export function getDefinitionCached(
  tenantId: string,
  entity: string,
  fetchDefinition: (entity: string) => Promise<EntityDefinition> = getDefinition,
): Promise<EntityDefinition> {
  const key = `${tenantId}:${entity}`
  const cached = definitions.get(key)
  if (cached) return cached

  const loading = fetchDefinition(entity)
  definitions.set(key, loading)
  // A failed load is not cached: the next render may succeed and must be allowed to try.
  loading.catch(() => definitions.delete(key))
  return loading
}

/**
 * The display names of some records of one entity, by id. An id the company cannot read (or that no longer exists) is absent.
 */
export async function loadRecordNames(
  tenantId: string,
  entity: string,
  ids: readonly string[],
  fetchDefinition: (entity: string) => Promise<EntityDefinition> = getDefinition,
  list: typeof listRecords = listRecords,
): Promise<Record<string, string>> {
  const definition = await getDefinitionCached(tenantId, entity, fetchDefinition)
  const display = displayField(definition)
  const found: Record<string, string> = {}
  if (!display) return found

  for (let start = 0; start < ids.length; start += MAX_IDS) {
    const chunk = ids.slice(start, start + MAX_IDS)
    const page = await list(entity, { where: [{ field: 'id', op: 'in', value: chunk }], limit: chunk.length })

    for (const record of page.items) {
      const label = record.data[display.name]
      found[record.id] = typeof label === 'string' && label !== '' ? label : '—'
    }
  }

  return found
}

/**
 * The labels of the records a page of rows points at: one request per target entity for the whole page, however many reference
 * fields and rows name it. A record that no longer exists (or that the company cannot read) has no label, and the cell shows a dash.
 */
export async function loadReferenceLabels(
  tenantId: string,
  definition: EntityDefinition,
  items: RecordView[],
  fetchDefinition: (entity: string) => Promise<EntityDefinition> = getDefinition,
  list: typeof listRecords = listRecords,
): Promise<Record<string, Record<string, string>>> {
  const byTarget = new Map<string, Set<string>>()
  for (const field of activeFields(definition)) {
    const target = field.type === 'reference' ? field.reference : undefined
    if (!target) continue

    for (const item of items) {
      const value = item.data[field.name]
      if (typeof value !== 'string' || value === '') continue

      const ids = byTarget.get(target) ?? new Set<string>()
      ids.add(value)
      byTarget.set(target, ids)
    }
  }

  const labels: Record<string, Record<string, string>> = {}
  await Promise.all(
    [...byTarget].map(async ([target, ids]) => {
      labels[target] = await loadRecordNames(tenantId, target, [...ids], fetchDefinition, list)
    }),
  )

  return labels
}
