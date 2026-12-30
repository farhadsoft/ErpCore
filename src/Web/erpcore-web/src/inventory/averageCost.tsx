/*
 * Under the price of a receipt line: what the warehouse's stock of the product costs on average, so that a price typed ten
 * times too high is seen before it goes into the cost (decision 209, ERPCO-945). A warning at most: nothing is filled in and
 * nothing is blocked. Only for who may see costs.
 */
import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatMoney, formatQuantity, trimZeros, type DisplayFormat } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, withQuery } from '../journal/api'
import { normalizeDecimal } from '../metadata/fields'

type Balance = { quantity: string; averageCost?: string | null }

/** What is said of one line; `far` is the warning. */
export type PriceNote = { said: string; far: boolean }

/** A price against the average: more than twice as dear, or under half of it. Null while it is neither, or not a price. */
export function priceGap(typed: string, average: string): { kind: 'dearer' | 'cheaper'; times: string } | { kind: 'free' } | null {
  const price = normalizeDecimal(typed.trim())
  if (!/^\d+(\.\d+)?$/.test(price)) return null
  const paid = Number(price)
  const usual = Number(average)
  const times = (ratio: number) => String(Math.round(ratio * 10) / 10)
  if (paid > usual * 2) return { kind: 'dearer', times: times(paid / usual) }
  if (paid * 2 >= usual) return null
  return paid === 0 ? { kind: 'free' } : { kind: 'cheaper', times: times(usual / paid) }
}

/** A small unit cost keeps all its decimals: rounded to money it would read as nothing. */
function costText(cost: string, currency: string, format: DisplayFormat) {
  const shown: DisplayFormat = Number(cost) < 1 ? { ...format, money: { ...format.money, decimals: 'auto' } } : format
  const amount = trimZeros(cost)
  return currency ? formatMoney(amount, currency, shown) : formatAmount(amount, shown)
}

/**
 * The averages of the lines' products in the chosen warehouse, read again each time the window is returned to. The note of
 * a line is null while there is nothing to compare with: no warehouse, nothing in stock there, no cost told, a failed read.
 */
export function useAverageCosts(products: readonly string[], warehouseId: string, on: boolean, currency: string) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { visit } = useWindowState()
  const wanted = on && warehouseId ? [...new Set(products.filter(Boolean))].sort().join(',') : ''
  const [read, setRead] = useState<ReadonlyMap<string, string>>(new Map())
  // A line added asks for its own product only.
  const asked = useRef(new Set<string>())

  useEffect(() => {
    if (!wanted) return
    for (const productId of wanted.split(',')) {
      const key = `${warehouseId}:${productId}`
      const once = `${visit}:${key}`
      if (asked.current.has(once)) continue
      asked.current.add(once)
      const keep = (cost: string | null | undefined) =>
        setRead((current) => {
          const next = new Map(current)
          if (cost) next.set(key, cost)
          else next.delete(key)
          return next
        })
      getJson<Balance>(withQuery('/api/inventory/balances', { warehouseId, productId })).then(
        (balance) => keep(Number(balance.quantity) > 0 ? balance.averageCost : null),
        () => {
          asked.current.delete(once)
          keep(null)
        },
      )
    }
  }, [wanted, warehouseId, visit])

  return (productId: string, typed: string): PriceNote | null => {
    const average = on ? read.get(`${warehouseId}:${productId}`) : undefined
    if (average === undefined) return null
    const say = (key: MessageKey, values: Record<string, string> = {}) =>
      intl.formatMessage(message(key), { cost: costText(average, currency, format), ...values })
    // Goods that cost nothing so far give nothing to compare with.
    const gap = Number(average) > 0 ? priceGap(typed, average) : null
    if (!gap) return { said: say('posting.avg.cost'), far: false }
    if (gap.kind === 'free') return { said: say('posting.avg.free'), far: true }
    return { said: say(`posting.avg.${gap.kind}`, { times: formatQuantity(gap.times, format) }), far: true }
  }
}
