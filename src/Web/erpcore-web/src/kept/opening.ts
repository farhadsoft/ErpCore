/* What opening stock keeps of itself, and how it is read back. */
import { newLineKey } from '../documents/draft'
import type { Choice, LineDraft } from '../inventory/stockDraft'
import { keptEntry } from './store'

export type KeptOpening = {
  /** The server records a source key once, whatever is retried, also after a reload. */
  sourceKey: string
  typedDate: string | null
  warehouse: Choice
  lines: LineDraft[]
}

export function readKeptOpening(owner: string | null, id: string | null): KeptOpening | null {
  const entry = owner && id ? keptEntry(owner, id) : null
  if (entry?.kind !== 'opening') return null
  const data = entry.data as KeptOpening
  return { ...data, lines: data.lines.map((line) => ({ ...line, key: newLineKey() })) }
}
