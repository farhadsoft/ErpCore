import { formatMoney, formatQuantity, trimZeros, type DisplayFormat, type ShownFormat } from '../i18n/format'
import { amount } from '../reporting/api'

/** A unit price as money. It may carry more decimals than money does: none of them is rounded away. */
export function priceText(value: string, format: ShownFormat): string {
  const places = format.money.decimals
  const kept = value.split('.')[1]?.replace(/0+$/, '').length ?? 0
  return places !== 'auto' && kept > places ? formatQuantity(value, format) : amount(value, format)
}

/** A price or a typed amount with its currency. No digit is rounded away, so what is read is what is compared. */
export function priceMoney(value: string, currency: string, format: DisplayFormat): string {
  const wire = trimZeros(value)
  const { decimals } = format.money
  const longer = decimals !== 'auto' && (wire.split('.')[1]?.length ?? 0) > decimals
  return formatMoney(wire, currency, longer ? { ...format, money: { ...format.money, decimals: 'auto' } } : format)
}
