import { can, isLimited, type SessionUser } from '../auth/session'
import { listEmployees } from '../employees/api'
import { parseChoice, storedChoice } from '../employees/memory'
import { getReceivables } from '../sales/payments'
import { readShopTill, type TillDay } from '../tills/api'
import { getDayTotals, getSoldUnpaid, type DayTotals, type SoldUnpaid } from './api'

/** The invoices the server names what is owed on in one request. */
const AT_ONCE = 100

/** What the printed day total says of one shop's date. */
export type DaySheet = {
  totals: DayTotals
  /** What should be in the till; null for a day gone by, and for a member who may not see it. */
  till: TillDay | null
  unpaid: Omit<SoldUnpaid, 'invoices'> & { invoices: (SoldUnpaid['invoices'][number] & { paid: string; credited: string })[] }
  cashier: string
}

/**
 * The name the member's documents carry: the one last chosen on this device, their own, or the start of their e-mail. Only the
 * list tells whether the one chosen still works here; while it cannot be read, the name kept on the device stands.
 */
async function readCashier(user: SessionUser, signal: AbortSignal): Promise<string> {
  const people = can(user, 'identity.employees.read') ? await listEmployees(signal).catch(() => null) : null
  const chosen = parseChoice(storedChoice(`${user.userId}.${user.tenantId ?? ''}`))
  const active = people?.filter((person) => person.isActive)
  const known = active
    ? (active.find((person) => person.id === chosen?.id) ?? active.find((person) => person.userId === user.userId))
    : chosen
  return known?.name ?? user.email.split('@')[0]
}

/**
 * Every figure anew, so the paper is of the minute it is printed at and not of when the screen was opened. `today` is the
 * company's, as the screen last heard it, or `''`: it can be behind, never ahead, so a date before it is surely gone by.
 */
export async function readDaySheet(
  user: SessionUser,
  date: string,
  today: string,
  warehouseId: string,
  signal: AbortSignal,
): Promise<DaySheet> {
  const goneBy = date !== '' && date < today
  const mayTill = isLimited(user) || can(user, 'payments.out')
  const [totals, till, sold, cashier] = await Promise.all([
    getDayTotals(date, warehouseId, signal),
    mayTill && !goneBy ? readShopTill(warehouseId, signal) : null,
    getSoldUnpaid(date, warehouseId, signal),
    readCashier(user, signal),
  ])

  const ids = sold.invoices.map((invoice) => invoice.invoiceId)
  const parts = Array.from({ length: Math.ceil(ids.length / AT_ONCE) }, (_, at) => ids.slice(at * AT_ONCE, (at + 1) * AT_ONCE))
  const owed = new Map((await Promise.all(parts.map((part) => getReceivables(part, signal)))).flat().map((each) => [each.invoiceId, each]))

  return {
    totals,
    // The till is of the company's today only.
    till: till?.date === totals.date ? till : null,
    unpaid: {
      ...sold,
      invoices: sold.invoices.map((invoice) => {
        const { paid, credited } = owed.get(invoice.invoiceId) ?? {}
        if (paid === undefined || credited === undefined) throw new Error('What was paid on an invoice is not known.')
        return { ...invoice, paid, credited }
      }),
    },
    cashier,
  }
}
