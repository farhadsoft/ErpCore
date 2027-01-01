import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'

/*
 * An amount of money with one point or comma and exactly three digits after it, "1.250" or "1,250", is 1250 to whoever leaves
 * out the decimals of 1.250,00 or 1,250.00, and one and a quarter as a plain decimal. It is not guessed (decision 217). For
 * money boxes only: a quantity or a unit price may well have three decimals. The server's file reader has the same rule
 * (DebtFileReader).
 */
const ONE_MARK_THREE_DIGITS = /^\+?(-?[1-9]\d{0,2})[.,](\d{3})$/

/** The amount a money box sends: empty for a text that is not guessed, so that it is never counted or sent as a fraction. */
export function amountWire(typed: string): string {
  const text = typed.trim()
  return ONE_MARK_THREE_DIGITS.test(text) ? '' : normalizeDecimal(text)
}

/** What to say about a typed amount that is not guessed: what was written and what to write instead; null for any other. */
export function useAmountMark(): (typed: string) => string | null {
  const intl = useIntl()
  const { number } = useDisplayFormat()

  return (typed) => {
    const text = typed.trim()
    const match = ONE_MARK_THREE_DIGITS.exec(text)
    if (!match) return null

    const [, before, after] = match
    const whole = before + after
    // Where the third digit is not 0, the fraction is no amount of money and is not offered.
    if (!after.endsWith('0')) return intl.formatMessage(message('record.amountMarkWhole'), { typed: text, whole })
    const decimals = after.replace(/0+$/, '')
    const fraction = decimals ? before + number.decimal + decimals : before
    return intl.formatMessage(message('record.amountMark'), { typed: text, whole, fraction })
  }
}
