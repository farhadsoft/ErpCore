import { postStock } from '../inventory/api'
import type { PriceList } from '../journal/api'
import type { ActionKeys } from '../sales/actionKeys'
import { setPrice } from './prices'

/** What a new product's card asks for beside the product itself, as it is to be written: figures are wire decimals. */
export type SellingPlan = {
  /** The company's date at the save: a try again after midnight is still the same document. */
  today: string
  price?: { list: PriceList; amount: string }
  stock?: { warehouse: { id: string; name: string }; quantity: string; unitCost: string; sourceKey: string }
}

type Step = 'price' | 'stock'

/** What a write left undone: `plan` holds only that, `at` is the step that failed, and the ones after it were not tried. */
export type SellingLeft = { plan: SellingPlan; at: Step; cause: unknown; priceSaved: boolean }

/**
 * Writes the price, then the stock, and stops at the first that fails. What is written leaves the plan, and the stock keeps its
 * `sourceKey` and its idempotency key, so writing what is left never writes anything twice.
 */
export async function writeSelling(productId: string, plan: SellingPlan, keys: ActionKeys): Promise<SellingLeft | null> {
  const { today, price, stock } = plan
  if (price) {
    try {
      await setPrice(price.list.id, productId, price.amount, today)
    } catch (cause) {
      return { plan, at: 'price', cause, priceSaved: false }
    }
  }
  if (stock) {
    const line = { productId, quantity: stock.quantity, unitCost: stock.unitCost }
    const input = { warehouseId: stock.warehouse.id, asOf: today, lines: [line], sourceKey: stock.sourceKey }
    try {
      await keys.run('opening', (key) => postStock('opening', input, key))
    } catch (cause) {
      return { plan: { today, stock }, at: 'stock', cause, priceSaved: price !== undefined }
    }
  }
  return null
}
