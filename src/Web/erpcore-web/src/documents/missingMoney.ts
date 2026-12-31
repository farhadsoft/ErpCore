/**
 * A money window that lacks its amount, its date or both names only what is lacking and puts the cursor in that box
 * (decision 174). `fields` holds the two boxes; with both empty the cursor goes to the amount.
 */
export function missingMoney(fields: Element | null, noAmount: boolean, noDate: boolean) {
  fields?.querySelector<HTMLInputElement>(noAmount ? 'input[inputmode="decimal"]' : 'input[type="date"]')?.focus()
  if (noAmount && noDate) return 'payment.incomplete'
  return noDate ? 'payment.incomplete.date' : 'payment.incomplete.amount'
}
