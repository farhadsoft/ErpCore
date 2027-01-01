/* What a sale keeps of itself, and how it is read back. */
import { newLineKey, type Draft } from '../documents/draft'
import { keptEntry, type KeptEntry } from './store'

export type KeptSale = {
  serverId?: string
  version?: number
  /** Nothing was typed over the stored draft: the server's own copy is shown, also when somebody changed it meanwhile. */
  asSaved?: true
  draft: Draft
}

/** The stored sale an entry goes on with; null for one the server never kept. */
export const storedIdOf = (entry: KeptEntry): string | null =>
  entry.kind === 'sale' ? ((entry.data as KeptSale).serverId ?? null) : null

/** The kept values with line keys of this run: the old ones would meet the keys of new lines. */
export function readKeptSale(owner: string | null, id: string | null): KeptSale | null {
  const entry = owner && id ? keptEntry(owner, id) : null
  if (entry?.kind !== 'sale') return null
  const data = entry.data as KeptSale
  return { ...data, draft: { ...data.draft, lines: data.draft.lines.map((line) => ({ ...line, key: newLineKey() })) } }
}

/** `autoDate` is the company's today, which fills an untyped date; '' keeps the dates as they stand. */
export function keptSale(draft: Draft, stored: { id: string; version: number } | null, dirty: boolean, autoDate: string): KeptSale {
  if (stored) return { serverId: stored.id, version: stored.version, draft, ...(!dirty && { asSaved: true }) }
  // A date nobody typed is not kept: continued tomorrow, the sale is dated tomorrow.
  const typed = (date: string) => (date === autoDate ? '' : date)
  return { draft: { ...draft, issueDate: typed(draft.issueDate), saleDate: typed(draft.saleDate) } }
}
