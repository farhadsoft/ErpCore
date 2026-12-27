import { useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'
import { addDecimals } from '../journal/decimal'
import { getAdvances } from '../sales/advances'
import { getInvoice, type InvoiceDetail } from '../sales/api'
import { above } from './useOrderMoney'

/**
 * A draft's "From money held" and "To pay", as the server writes them; null when it says neither. They move with the order's money,
 * not only with the draft, so they are read again when the window is shown again.
 */
export function useHeldForDraft(detail: InvoiceDetail | null): { from: string; toPay: string } | null {
  const { visit } = useWindowState()
  const [read, setRead] = useState<{ of: InvoiceDetail; now: InvoiceDetail | null } | null>(null)
  const draft = detail?.status === 'draft' && detail.orderId ? detail : null

  useEffect(() => {
    if (!draft || !visit) return
    const abort = new AbortController()
    getInvoice(draft.id, abort.signal).then(
      (now) => !abort.signal.aborted && setRead({ of: draft, now }),
      () => !abort.signal.aborted && setRead({ of: draft, now: null }),
    )
    return () => abort.abort()
  }, [draft, visit])

  if (!draft) return null
  // A later read of a draft saved elsewhere meanwhile has other totals than the ones on screen: its figures are not shown under them.
  const now = read?.of === draft ? (read.now?.version === draft.version ? read.now : null) : draft
  const from = now?.advanceToApply
  return from && above(from) && now.toPay !== undefined ? { from, toPay: now.toPay } : null
}

/**
 * What a posted invoice took from the money held on its order, less what was taken back; null when nothing, or while unknown.
 * `orderId` is null when there is nothing to ask. A new `version` asks again, as does showing the window again.
 */
export function useUsedFromOrder(orderId: string | null, invoiceId: string | undefined, version: number): string | null {
  const { visit } = useWindowState()
  const [read, setRead] = useState<{ request: string; used: string | null } | null>(null)
  const request = `${orderId}:${invoiceId}`

  useEffect(() => {
    if (!orderId) return
    const abort = new AbortController()
    getAdvances(orderId, abort.signal).then(
      (money) => {
        if (abort.signal.aborted) return
        const own = money.applications.filter((use) => use.invoiceId === invoiceId).map((use) => use.amount)
        setRead({ request, used: addDecimals(own) })
      },
      // The paid line above already counts this money: a failed read only leaves out how much of it came from the order.
      () => !abort.signal.aborted && setRead({ request, used: null }),
    )
    return () => abort.abort()
  }, [orderId, invoiceId, request, version, visit])

  if (!orderId || read?.request !== request || !read.used) return null
  return above(read.used) ? read.used : null
}
