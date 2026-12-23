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

/** The lists every company starts from. The names are data, the same in every language; the first one is the default. */
const STANDARD_PRICE_LISTS = ['Satış', 'Topdan'] as const

/** The standard lists still to create: none once the company has a list of its own. */
export function missingStandardLists(lists: ReadonlyArray<PriceList>): string[] {
  const own = lists.some((list) => !STANDARD_PRICE_LISTS.some((name) => name === list.name))
  return own ? [] : STANDARD_PRICE_LISTS.filter((name) => !lists.some((list) => list.name === name))
}

/** Creates a price list in the company's base currency; a new default takes the mark off the old one. */
export async function createPriceList(name: string, isDefault: boolean): Promise<void> {
  await readJson(await apiFetch('/api/catalog/price-lists', jsonRequest({ name, isDefault }, 'POST')))
}

/**
 * Creates the standard lists the company does not have yet, asked from the server again so another window's work is not repeated.
 * It stops at the first failure: what was created stays.
 */
export async function createStandardPriceLists(): Promise<void> {
  const lists = await getJson<PriceList[]>('/api/catalog/price-lists')
  const hasDefault = lists.some((list) => list.isDefault)
  for (const name of missingStandardLists(lists)) {
    await createPriceList(name, !hasDefault && name === STANDARD_PRICE_LISTS[0])
  }
}

/** Sets the net price of a product in a list from a date. */
export async function setPrice(listId: string, productId: string, unitPrice: string, validFrom: string): Promise<void> {
  await readJson(
    await apiFetch(`/api/catalog/price-lists/${listId}/items`, jsonRequest({ productId, unitPrice, validFrom }, 'PUT')),
  )
}
