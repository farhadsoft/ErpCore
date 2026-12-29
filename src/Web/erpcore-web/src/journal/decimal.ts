/*
 * Exact sums and products of the wire's decimal strings, for a journal's page totals and the question before posting. Every
 * digit goes through BigInt: no amount ever passes through a float.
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

  return decimalString(sum, scale)
}

/** A number of `10^-scale` units as a decimal string. */
function decimalString(units: bigint, scale: number): string {
  const digits = (units < 0n ? -units : units).toString().padStart(scale + 1, '0')
  const whole = digits.slice(0, digits.length - scale)
  const fraction = scale ? `.${digits.slice(digits.length - scale)}` : ''
  return `${units < 0n ? '-' : ''}${whole}${fraction}`
}

/**
 * `amount x part / whole` with `places` decimals, half away from zero, for figures that are not below zero: the server's
 * share of a sent cost. `null` when a term is not such a decimal string or `whole` is zero.
 */
export function shareAndRound(amount: string, part: string, whole: string, places: number): string | null {
  const terms = [amount, part, whole].map((value) => DECIMAL.exec(value.trim()))
  const [a, p, w] = terms
  if (!a || !p || !w || a[1] || p[1] || w[1]) return null

  const [[au, as], [pu, ps], [wu, ws]] = [a, p, w].map(
    ([, , integer, fraction = '']) => [BigInt(integer + fraction), fraction.length] as const,
  )
  if (wu === 0n) return null
  const dividend = au * pu * 10n ** BigInt(places + ws)
  const divisor = wu * 10n ** BigInt(as + ps)
  const units = dividend / divisor + ((dividend % divisor) * 2n >= divisor ? 1n : 0n)
  return decimalString(units, places)
}

/**
 * `a x b` with `places` decimals, half away from zero: how the server rounds the cost of one receipt line
 * (`StockCosting.Round`), so lines are rounded first and then added. `null` when either is not a decimal string.
 */
export function multiplyAndRound(a: string, b: string, places: number): string | null {
  const left = DECIMAL.exec(a.trim())
  const right = DECIMAL.exec(b.trim())
  if (!left || !right) return null

  const [, leftSign, leftInteger, leftFraction = ''] = left
  const [, rightSign, rightInteger, rightFraction = ''] = right
  let units = BigInt(leftInteger + leftFraction) * BigInt(rightInteger + rightFraction)
  const scale = leftFraction.length + rightFraction.length
  if (scale > places) {
    const divisor = 10n ** BigInt(scale - places)
    units = units / divisor + ((units % divisor) * 2n >= divisor ? 1n : 0n)
  } else {
    units *= 10n ** BigInt(places - scale)
  }

  return decimalString(leftSign === rightSign ? units : -units, places)
}

/**
 * What one unit costs with VAT at `percent`, before any discount: the price rounded to two decimals, plus its VAT rounded
 * the same way, half away from zero, as the server's `VatCalculator` prices one unit. `null` when either is not a decimal
 * string or is below zero.
 */
export function priceWithVat(price: string, percent: string): string | null {
  const net = shareAndRound(price, '1', '1', 2)
  const vat = net === null ? null : shareAndRound(net, percent, '100', 2)
  return net === null || vat === null ? null : addDecimals([net, vat])
}

/** One total per currency, in the order the currencies first appear: two currencies are never added together. */
export function totalsByCurrency(
  items: ReadonlyArray<{ amount: string; currency: string }>,
): { currency: string; total: string | null }[] {
  return totalsBy(items.map(({ currency, amount }) => [currency, amount])).map(([currency, total]) => ({ currency, total }))
}

/** One total per unit, in the order the units first appear: two units are never added together (GH #885). */
export function totalsByUnit(
  items: ReadonlyArray<{ quantity: string; unit: string }>,
): { unit: string; total: string | null }[] {
  return totalsBy(items.map(({ unit, quantity }) => [unit, quantity])).map(([unit, total]) => ({ unit, total }))
}

function totalsBy(items: ReadonlyArray<readonly [key: string, value: string]>): [string, string | null][] {
  const byKey = new Map<string, string[]>()
  for (const [key, value] of items) {
    const terms = byKey.get(key)
    if (terms) terms.push(value)
    else byKey.set(key, [value])
  }

  return [...byKey].map(([key, values]) => [key, addDecimals(values)])
}
