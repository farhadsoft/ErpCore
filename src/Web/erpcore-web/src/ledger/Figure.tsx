import { MoneyText } from '../i18n/displayFormat'
import { units } from './amounts'

/** An amount in the books: a dash where there is nothing, so the figures that are there stand out. */
export function Figure({ amount }: { amount: string }) {
  return units(amount) === 0n ? <>–</> : <MoneyText amount={amount} currency="" />
}
