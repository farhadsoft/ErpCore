import type { LineDraft } from './draft'

/** What a price was asked about: an answer, or a "no price" note, counts only while all three still hold. */
export const askedOf = (listId: string, on: string, productId: string) => `${listId}|${on}|${productId}`

/**
 * What choosing a product does to its line's price while a list is selected. The first product of a line takes the list's
 * price only into an empty field, the same product again changes nothing, and another product loses the old one's price.
 */
export function choiceOf(line: LineDraft, productId: string, listed: boolean): { patch: Partial<LineDraft>; ask: boolean } {
  // Typing in the field clears the choice; the line remembers what was there.
  if (!productId) return { patch: {}, ask: false }
  const patch: Partial<LineDraft> = { lastProductId: productId }
  if (!listed || line.lastProductId === productId) return { patch, ask: false }
  if (line.lastProductId !== undefined) return { patch: { ...patch, unitPrice: '' }, ask: true }
  return { patch, ask: line.unitPrice.trim() === '' }
}

/** A saved form's text with its price list set to `priceListId` ('' for none) and everything else as it was. */
export function withPriceList(saved: string, priceListId: string): string {
  const rest = JSON.parse(saved) as { priceListId?: string }
  delete rest.priceListId
  return JSON.stringify({ ...rest, ...(priceListId ? { priceListId } : {}) })
}

export const priceListOf = (saved: string): string => (JSON.parse(saved) as { priceListId?: string }).priceListId ?? ''
