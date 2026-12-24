/**
 * Exact arithmetic on the server's amount strings (`-1234.50`), as whole numbers of a hundred-millionth: the books are checked
 * for equality, which floating point cannot answer.
 */
const AMOUNT = /^(-?)(\d+)(?:\.(\d{1,8}))?$/

export function units(amount: string): bigint {
  const parts = AMOUNT.exec(amount)
  if (!parts) throw new Error(`Not an amount: ${amount}`)
  const whole = BigInt(parts[2] + (parts[3] ?? '').padEnd(8, '0'))
  return parts[1] ? -whole : whole
}

/** A balance that is debit positive, as the two columns the books show it in. */
export function sides(balance: string): { debit: string; credit: string } {
  return units(balance) < 0n ? { debit: '0', credit: balance.slice(1) } : { debit: balance, credit: '0' }
}
