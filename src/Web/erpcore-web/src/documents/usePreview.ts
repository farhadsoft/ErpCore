import { useEffect, useState } from 'react'
import { ForbiddenError } from '../auth/apiFetch'
import { normalizeDecimal } from '../metadata/fields'
import { previewInvoice, type InvoiceInput, type InvoicePreview } from '../sales/api'
import type { Draft } from './draft'
import { useFailureText } from './useFailureText'
import type { Said } from '../i18n/useProblemTitle'

const PREVIEW_DELAY = 300
// The preview prices lines only; the server does not look the customer or the warehouse up, but the body needs both ids.
const NOBODY = '00000000-0000-0000-0000-000000000000'

/** The preview body for the lines that can be priced, and which line of the form each one is; null when none can be. */
function requestOf(draft: Draft): { body: InvoiceInput; keys: string[] } | null {
  const lines = draft.lines.filter((line) => line.productId && line.quantity.trim() && line.unitPrice.trim())
  if (!draft.issueDate || lines.length === 0) return null
  return {
    keys: lines.map((line) => line.key),
    body: {
      customerId: draft.customerId || NOBODY,
      warehouseId: draft.warehouseId || NOBODY,
      issueDate: draft.issueDate,
      saleDate: draft.saleDate || draft.issueDate,
      dueDate: null,
      exemptionBasis: draft.exemptionBasis.trim() || null,
      lines: lines.map((line) => ({
        productId: line.productId,
        quantity: normalizeDecimal(line.quantity.trim()),
        unitPrice: normalizeDecimal(line.unitPrice.trim()),
        discountPercent: normalizeDecimal(line.discountPercent.trim() || '0'),
      })),
    },
  }
}

export type LinePrice = InvoicePreview['lines'][number]

export type Priced = {
  isVatPayer?: boolean
  currency: string
  net: string
  vat: string
  gross: string
  lines: ReadonlyMap<string, LinePrice>
}

/**
 * The server's price of the form as it stands (the SPA never computes an amount, save the price with VAT shown under a line’s price, decision 197). An answer is shown only while the form still
 * holds what it was asked about, so an edited line never stands beside an older amount.
 */
export function usePreview(draft: Draft, on: boolean): { priced: Priced | null; payer: boolean | null; failure: Said | null } {
  const reason = useFailureText()
  const request = on ? requestOf(draft) : null
  // The object is new on every render, so the effect follows the body and the line keys as text.
  const asked = request ? JSON.stringify(request) : null
  const [answer, setAnswer] = useState<{ asked: string; priced: Priced | null; failure: Said | null } | null>(null)

  useEffect(() => {
    if (!asked) return
    const { body, keys } = JSON.parse(asked) as NonNullable<ReturnType<typeof requestOf>>
    const abort = new AbortController()
    const timer = setTimeout(() => {
      previewInvoice(body, abort.signal).then(
        (preview) => {
          if (abort.signal.aborted) return
          const lines = new Map(preview.lines.map((line) => [keys[line.lineNo - 1], line]))
          setAnswer({ asked, failure: null, priced: { ...preview, lines } })
        },
        (cause: unknown) => {
          if (abort.signal.aborted) return
          // A user who may only read documents cannot price them: the amounts stay "—" and nothing is reported.
          setAnswer({ asked, priced: null, failure: cause instanceof ForbiddenError ? null : reason(cause) })
        },
      )
    }, PREVIEW_DELAY)
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
    // The failure text reads the locale; a language change must not ask for the price again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [asked])

  const current = answer && answer.asked === asked ? answer : null
  // The payer flag of the last answer stays while the next one is on its way, so the VAT columns do not blink as a line is typed.
  return { priced: current?.priced ?? null, payer: answer?.priced?.isVatPayer ?? null, failure: current?.failure ?? null }
}
