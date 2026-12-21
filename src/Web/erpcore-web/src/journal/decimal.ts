/*
 * Exact sums of the wire's decimal strings, for a journal's page totals. Every digit goes through BigInt: no amount
 * ever passes through a float.
 */

const DECIMAL = /^(-?)(\d+)(?:\.(\d+))?$/

/** The sum, with as many decimals as the longest term; `null` when a term is not a decimal string. */
export function addDecimals(values: readonly string[]): string | null {
  const terms: RegExpExecArray[] = []
  for (const value of values) {
    const term = DECIMAL.exec(value.trim())
    if (!term) return null
    terms.push(term)
  }

  const scale = Math.max(0, ...terms.map((term) => (term[3] ?? '').length))
  const sum = terms.reduce((total, [, sign, integer, fraction = '']) => {
    const scaled = BigInt(integer + fraction.padEnd(scale, '0'))
    return sign ? total - scaled : total + scaled
  }, 0n)

  const digits = (sum < 0n ? -sum : sum).toString().padStart(scale + 1, '0')
  const whole = digits.slice(0, digits.length - scale)
  const fraction = scale ? `.${digits.slice(digits.length - scale)}` : ''
  return `${sum < 0n ? '-' : ''}${whole}${fraction}`
}

/** One total per currency, in the order the currencies first appear: two currencies are never added together. */
export function totalsByCurrency(
  items: ReadonlyArray<{ amount: string; currency: string }>,
): { currency: string; total: string | null }[] {
  const byCurrency = new Map<string, string[]>()
  for (const { amount, currency } of items) {
    const terms = byCurrency.get(currency)
    if (terms) terms.push(amount)
    else byCurrency.set(currency, [amount])
  }

  return [...byCurrency].map(([currency, amounts]) => ({ currency, total: addDecimals(amounts) }))
}
