/*
 * A delivery price above the sale price is marked on the line, in the question before posting and on the posted delivery,
 * and the product card is one click away for who may set a new price (ERPCO-1036, decision 222). A warning at most: nothing
 * is filled in and nothing is blocked. The sale price is the default price list's, in force today. It is compared with the
 * cost already on the screen, so it tells nothing to somebody who may not see that cost (decision 174). A price list is
 * without VAT, which a VAT payer is told: the selling screens show that company its prices with VAT.
 */
import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { CURRENT_CHUNK, currentPrices } from '../catalog/priceSetting/api'
import { priceMoney } from '../catalog/priceText'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { getJson, type PriceList } from '../journal/api'
import { normalizeDecimal } from '../metadata/fields'
import { useVatWords } from '../sales/useVatWords'
import type { OpenItem } from './StockPostingForm'

type Price = { amount: string; currency: string }

/** The default list's price in force on `on`, by product; a product with none is left out. */
async function readSalePrices(productIds: string[], on: string): Promise<Map<string, Price>> {
  const lists = await getJson<PriceList[]>('/api/catalog/price-lists')
  const list = lists.find((candidate) => candidate.isDefault && candidate.standardKind !== 'cost')
  const found = new Map<string, Price>()
  if (!list) return found
  for (let from = 0; from < productIds.length; from += CURRENT_CHUNK) {
    for (const product of await currentPrices(productIds.slice(from, from + CURRENT_CHUNK), [list.id], on)) {
      const price = product.prices.find((candidate) => candidate.priceListId === list.id)
      if (price) found.set(product.productId, { amount: price.unitPrice, currency: list.currency })
    }
  }
  return found
}

/** Whether what was paid for one is more than it sells for, digit by digit. False for what is not a price. */
export function isAbove(typed: string, sale: string): boolean {
  const over = addDecimals([normalizeDecimal(typed.trim()), `-${sale}`])
  return over !== null && !over.startsWith('-') && /[1-9]/.test(over)
}

/**
 * What to say of a line whose unit cost is above the product's sale price; null otherwise, and while there is nothing to
 * compare with. Only lines that show a cost are asked about, again each time the window is returned to.
 */
export function useSalePrices(
  lines: readonly { productId: string; unitCost?: string | null }[],
  today: string,
  on: boolean,
) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const mayRead = can(useAuth().user, 'catalog.read')
  const { visit } = useWindowState()
  const enabled = on && mayRead && today !== ''
  const wanted = enabled
    ? [...new Set(lines.filter((line) => line.productId && line.unitCost?.trim()).map((line) => line.productId))].sort().join(',')
    : ''
  const words = useVatWords(wanted !== '')
  const [read, setRead] = useState<ReadonlyMap<string, Price>>(new Map())
  // A line added asks for its own product only.
  const asked = useRef(new Set<string>())

  useEffect(() => {
    if (!wanted) return
    const once = (productId: string) => `${visit}:${today}:${productId}`
    const missing = wanted.split(',').filter((productId) => !asked.current.has(once(productId)))
    if (missing.length === 0) return
    for (const productId of missing) asked.current.add(once(productId))
    readSalePrices(missing, today).then(
      (found) =>
        setRead((current) => {
          const next = new Map(current)
          for (const productId of missing) {
            const price = found.get(productId)
            if (price) next.set(productId, price)
            else next.delete(productId)
          }
          return next
        }),
      () => {
        for (const productId of missing) asked.current.delete(once(productId))
      },
    )
  }, [wanted, today, visit])

  return (productId: string, unitCost: string | null | undefined): string | null => {
    const price = enabled ? read.get(productId) : undefined
    if (!price || !unitCost || !isAbove(unitCost, price.amount)) return null
    return intl.formatMessage(message(words('posting.aboveSalePrice')), {
      price: priceMoney(price.amount, price.currency, format),
    })
  }
}

/** The mark under a line's price, and the way to the product card, where a new sale price is set. */
export function SalePriceNote({
  id,
  said,
  productId,
  openItem,
}: {
  id?: string
  said: string
  productId: string
  openItem?: OpenItem
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const maySet = can(user, 'catalog.read') && can(user, 'catalog.prices.post')
  return (
    <>
      <small id={id} className="line-stock price-far">
        {said}
      </small>
      {maySet && openItem && (
        <button type="button" className="link-button" onClick={() => openItem('warehouse', 'warehouse.products', productId)}>
          {intl.formatMessage(message('posting.setSalePrice'))}
        </button>
      )}
    </>
  )
}
