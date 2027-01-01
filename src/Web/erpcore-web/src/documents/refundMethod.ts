import { getJson, withQuery, type Payment } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { getAdvances, type OrderAdvances } from '../sales/advances'
import type { PaymentMethod } from '../sales/payments'
import { opposite } from '../tills/TillAfter'
import { isAbove } from './money'

type Money = { method: PaymentMethod; amount: string }

/** What is left of each way's money; a way with nothing left is not there. */
function netByMethod(money: readonly Money[]): Map<PaymentMethod, string> {
  const net = new Map<PaymentMethod, string>()
  for (const method of ['cash', 'card', 'bank'] as const) {
    const sum = addDecimals(money.filter((row) => row.method === method).map((row) => row.amount))
    if (sum && isAbove(sum, '0')) net.set(method, sum)
  }
  return net
}

/** The card or the bank, whichever took the most. */
function largestNonCash(net: Map<PaymentMethod, string>): PaymentMethod | undefined {
  const card = net.get('card')
  const bank = net.get('bank')
  if (card && bank) return isAbove(bank, card) ? 'bank' : 'card'
  return card ? 'card' : bank ? 'bank' : undefined
}

/** The invoice's payments and refunds; none when they cannot be read. */
const paymentsOf = (invoiceId: string, signal: AbortSignal) =>
  getJson<Payment[]>(withQuery('/api/payments/payments', { invoiceId }), signal).catch((): Payment[] => [])

/** The order's cash that its other invoices have given back: what each refunded above the cash paid on it. */
async function givenBackElsewhere(advances: OrderAdvances, invoiceId: string, signal: AbortSignal): Promise<string> {
  const others = [...new Set(advances.applications.map((row) => row.invoiceId))].filter((id) => id !== invoiceId)
  const given = await Promise.all(
    others.map(async (id) => {
      const cash = addDecimals((await paymentsOf(id, signal)).filter((row) => row.method === 'cash').map((row) => row.amount))
      return cash && isAbove('0', cash) ? opposite(cash) : '0'
    }),
  )
  return addDecimals(given) ?? '0'
}

/**
 * The money of an order's advance that went into this invoice, by how it was taken. The order keeps its cash first, and cash
 * another of its invoices has given back is not given twice, as the server counts it for a cash refund.
 */
function fromAdvance(advances: OrderAdvances, invoiceId: string, givenBack: string): Money[] {
  const used = addDecimals(advances.applications.filter((row) => row.invoiceId === invoiceId).map((row) => row.amount))
  if (!used || !isAbove(used, '0')) return []
  const net = netByMethod(advances.rows)
  const free = addDecimals([net.get('cash') ?? '0', opposite(advances.held), opposite(givenBack)]) ?? '0'
  const cash = !isAbove(free, '0') ? '0' : isAbove(free, used) ? used : free
  const rest = addDecimals([used, opposite(cash)]) ?? '0'
  const other = largestNonCash(net)
  return [{ method: 'cash', amount: cash }, ...(other ? [{ method: other, amount: rest }] : [])]
}

/**
 * The way a refund starts on (ERPCO-1022): cash while the cash still on the invoice covers the sum, else the card or the bank
 * that took the most. Cash when the payments cannot be read: the server judges every refund either way.
 */
export async function refundMethod(invoiceId: string, orderId: string | null, sum: string, signal: AbortSignal): Promise<PaymentMethod> {
  const [payments, advance] = await Promise.all([
    paymentsOf(invoiceId, signal),
    orderId
      ? getAdvances(orderId, signal).then(
          async (advances) => fromAdvance(advances, invoiceId, await givenBackElsewhere(advances, invoiceId, signal)),
          (): Money[] => [],
        )
      : [],
  ])
  const net = netByMethod([...payments, ...advance])
  const cash = net.get('cash')
  if (cash && !isAbove(sum || '0', cash)) return 'cash'
  return largestNonCash(net) ?? 'cash'
}
