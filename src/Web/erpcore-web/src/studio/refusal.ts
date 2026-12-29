import type { MessageKey } from '../i18n/locale'
import type { ProblemError } from '../metadata/api'
import { pick } from '../metadata/fields'
import type { FieldDefinition, FieldType } from '../metadata/types'
import type { OverlayCustomField } from './api'
import type { PatchOperation } from './patch'

/** A refused change in the Studio's words; `types` are worded by the caller, which has the names of the types. */
export interface StudioRefusal {
  id: MessageKey
  values: Record<string, string>
  types?: Record<'type' | 'earlier', FieldType>
}

/**
 * The sentence for a refused change. The server names the field, its types and the option; what was being done (a patch, or a
 * rollback) only decides what the user is told to do about it. Null where a fact is missing: the caller shows the server's words.
 */
export function studioRefusal(
  { code, refusedField }: ProblemError,
  change: PatchOperation[] | 'rollback',
  fields: FieldDefinition[],
  customFields: OverlayCustomField[],
  locale: string,
): StudioRefusal | null {
  if (!refusedField) return null
  const { name, type, earlierType, option } = refusedField

  switch (code) {
    case 'metadata.duplicate_field': {
      const holder = fields.find((field) => field.name === name)
      if (!holder) return null
      return {
        id: 'studio.refusal.duplicate',
        values: { field: name, label: pick(holder.label, locale), archived: holder.archived === true ? 'yes' : 'no' },
      }
    }
    case 'metadata.field_name_reused':
      if (!type || !earlierType) return null
      return {
        id: 'studio.refusal.nameReused',
        values: { field: name },
        types: { type: type as FieldType, earlier: earlierType as FieldType },
      }
    case 'metadata.personal_downgrade_refused':
      // The server checks every field: one marked personal in a version rolled back since is refused whatever is added.
      return {
        id: 'studio.refusal.personal',
        values: { field: name, existing: customFields.some((field) => field.name === name) ? 'yes' : 'no' },
      }
    case 'metadata.option_in_use':
      if (option === undefined) return null
      return { id: 'studio.refusal.optionInUse', values: { field: name, option, during: during(change, name, customFields) } }
    default:
      return null
  }
}

/** Where the option went missing: in the open options editor, by a rollback, or in any other change. */
function during(change: PatchOperation[] | 'rollback', name: string, customFields: OverlayCustomField[]) {
  if (change === 'rollback') return 'rollback'
  const index = change.length === 1 ? /^\/customFields\/(\d+)\/options$/.exec(change[0].path)?.[1] : undefined
  return index !== undefined && customFields[Number(index)]?.name === name ? 'edit' : 'other'
}
