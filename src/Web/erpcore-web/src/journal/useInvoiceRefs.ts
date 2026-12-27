import { useEffect, useRef, useState } from 'react'
import { ForbiddenError } from '../auth/apiFetch'
import { ProblemError } from '../metadata/api'
import { getInvoice } from '../sales/api'

/** What a payment's row says about its invoice. */
export type InvoiceRef = { number: string | null; customer: string | null; customerId?: string }

/** A refusal (403) or a missing invoice (404) will answer the same next time; anything else may pass. */
const isFinal = (cause: unknown) =>
  cause instanceof ForbiddenError || (cause instanceof ProblemError && cause.status === 404)

/**
 * The invoice number and customer behind each id. A payment carries only `invoiceId`, so each invoice is read once, when its row
 * first shows. One that is refused (no `sales.read`) or gone stays blank and is not asked for again while the journal is open;
 * after any other failure it is asked for again when the rows next change.
 */
export function useInvoiceRefs(ids: readonly string[]): Readonly<Record<string, InvoiceRef>> {
  const [refs, setRefs] = useState<Readonly<Record<string, InvoiceRef>>>({})
  // Read or on the way. A batch that arrives redraws the screen, and that must not ask again for the batches behind it.
  const asked = useRef(new Set<string>())
  const lifetime = useRef<AbortController | null>(null)
  const wanted = [...new Set(ids)].sort().join(',')

  useEffect(() => {
    const controller = new AbortController()
    const known = asked.current
    lifetime.current = controller
    return () => {
      controller.abort()
      known.clear()
    }
  }, [])

  useEffect(() => {
    const signal = lifetime.current?.signal
    const fresh = wanted.split(',').filter((id) => id !== '' && !asked.current.has(id))
    if (!signal || fresh.length === 0) return
    for (const id of fresh) asked.current.add(id)

    void (async () => {
      // Six at a time, as many as a browser sends to one host anyway.
      for (let start = 0; start < fresh.length && !signal.aborted; start += 6) {
        const found: Record<string, InvoiceRef> = {}
        await Promise.all(
          fresh.slice(start, start + 6).map(async (id) => {
            try {
              const invoice = await getInvoice(id, signal)
              found[id] = {
                number: invoice.number,
                customer: invoice.buyerName ?? invoice.customerName ?? null,
                customerId: invoice.customerId,
              }
            } catch (cause) {
              if (!isFinal(cause)) asked.current.delete(id)
            }
          }),
        )
        if (!signal.aborted) setRefs((current) => ({ ...current, ...found }))
      }
    })()
  }, [wanted])

  return refs
}
