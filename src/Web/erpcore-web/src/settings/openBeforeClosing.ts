import { can, type SessionUser } from '../auth/session'
import { listPostingFailures, listUnposted } from '../ledger/api'
import {
  countOpenStockCounts,
  countSalesDrafts,
  countStockDrafts,
  getMonthEndMoney,
  getMonthEndReports,
} from '../ledger/monthEndApi'

/** What is still open when the books are about to be closed up to a day (decision 224). */
export type OpenBeforeClosing = {
  /** The checks of the closing day's month that do not match. */
  differences: number
  salesDrafts: number
  stockDrafts: number
  counts: number
  /** Posted documents that are not in the journal. */
  missing: number
  /** Something was not read: a read that failed, a figure the server held back, or a right the member does not have. */
  unchecked: boolean
}

export const nothingOpen = (open: OpenBeforeClosing) =>
  !open.unchecked && open.differences + open.salesDrafts + open.stockDrafts + open.counts + open.missing === 0

/** Reads what is still open up to the day. A warning only: what cannot be read is said, and never stops the closing. */
export async function readOpenBeforeClosing(day: string, user: SessionUser | null, signal: AbortSignal): Promise<OpenBeforeClosing> {
  let unchecked = false
  const read = async (allowed: boolean, figure: () => Promise<number>) => {
    if (allowed) {
      try {
        return await figure()
      } catch {
        // Said below, as a right the member does not have is.
      }
    }
    unchecked = true
    return 0
  }
  /** A check without an answer is not a match. */
  const differing = (checks: { matches: boolean | null }[]) => {
    if (checks.some((check) => check.matches === null)) unchecked = true
    return checks.filter((check) => check.matches === false).length
  }

  const month = day.slice(0, 7)
  const ledger = can(user, 'ledger.read')
  const stock = can(user, 'inventory.read')
  const [reports, money, salesDrafts, stockDrafts, counts, missing] = await Promise.all([
    read(ledger, async () => differing((await getMonthEndReports(month, signal)).checks)),
    read(ledger && can(user, 'payments.read') && can(user, 'payments.out'), async () =>
      differing((await getMonthEndMoney(month, signal)).checks),
    ),
    read(can(user, 'sales.read'), async () => (await countSalesDrafts(day, signal)).count),
    read(stock, async () => (await countStockDrafts(day, signal)).count),
    read(stock, async () => (await countOpenStockCounts(day, signal)).count),
    read(ledger, async () => {
      const [unposted, failures] = await Promise.all([listUnposted(signal), listPostingFailures(true, signal)])
      return unposted.total + failures.length
    }),
  ])
  return { differences: reports + money, salesDrafts, stockDrafts, counts, missing, unchecked }
}
