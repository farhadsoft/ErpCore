import { apiFetch } from '../auth/apiFetch'
import { getJson, type PriceList } from '../journal/api'
import { jsonRequest, readJson, ProblemError } from '../metadata/api'

/** A product's price in one list, as the server sent it: the amount stays a decimal string. */
export type ListPrice = { list: PriceList; unitPrice: string; validFrom: string }

export type ProductPrices = { lists: PriceList[]; prices: ListPrice[] }

/** The price in force on `on` in every price list that has one for the product. */
export async function readProductPrices(productId: string, on: string, signal: AbortSignal): Promise<ProductPrices> {
  const lists = await getJson<PriceList[]>('/api/catalog/price-lists', signal)
  const found = await Promise.all(
    lists.map(async (list): Promise<ListPrice | null> => {
      const query = new URLSearchParams({ productId, on })
      const response = await apiFetch(`/api/catalog/price-lists/${list.id}/price?${query}`, { signal })
      try {
        const price = await readJson<{ unitPrice: string; validFrom: string }>(response)
        return { list, unitPrice: price.unitPrice, validFrom: price.validFrom }
      } catch (cause) {
        // A list with no price for this product on that date simply has no line.
        if (cause instanceof ProblemError && cause.code === 'catalog.price_not_found') return null
        throw cause
      }
    }),
  )
  return { lists, prices: found.filter((price) => price !== null) }
}

export type PriceHistoryRow = {
  kind: 'document' | 'card'
  documentId: string | null
  number: string | null
  status: 'posted' | 'unposted' | null
  validFrom: string
  /** Null for a card price set before the program kept this. */
  setAt: string | null
  setBy: string | null
  prices: { priceListId: string; price: string; inForce: boolean }[]
}

export const HISTORY_PAGE = 50

/** Every price the product was given, by a document or on its card, the newest first. */
export const readPriceHistory = (productId: string, offset: number, signal: AbortSignal) =>
  getJson<{ total: number; rows: PriceHistoryRow[] }>(
    `/api/catalog/products/${encodeURIComponent(productId)}/price-history?offset=${offset}&limit=${HISTORY_PAGE}`,
    signal,
  )

/** Creates a price list in the company's base currency; a new default takes the mark off the old one. */
export async function createPriceList(name: string, isDefault: boolean): Promise<void> {
  await readJson(await apiFetch('/api/catalog/price-lists', jsonRequest({ name, isDefault }, 'POST')))
}

/** Sets the net price of a product in a list from a date. */
export async function setPrice(listId: string, productId: string, unitPrice: string, validFrom: string): Promise<void> {
  await readJson(
    await apiFetch(`/api/catalog/price-lists/${listId}/items`, jsonRequest({ productId, unitPrice, validFrom }, 'PUT')),
  )
}
