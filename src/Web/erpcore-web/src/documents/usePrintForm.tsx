import { useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { apiFetch } from '../auth/apiFetch'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { getRecord } from '../metadata/api'
import type { InvoiceDetail, InvoiceSummary, PrintForm } from '../sales/api'

/** What the question reads of a document: a journal row or the open document. */
type Printed = Pick<InvoiceSummary, 'status' | 'isVatPayer' | 'sellerTaxId' | 'buyerTaxId'> & Partial<Pick<InvoiceDetail, 'customerId'>>

/** The chosen paper: no `form` is the one with tax numbers. */
export type Paper = { form?: PrintForm }

/**
 * Whether there are two papers to choose from (decisions 101, 128, 154): a document made without VAT, of a company in
 * Azerbaijan, with a tax number on one side at least. Where the company cannot be read the one full paper prints.
 */
async function hasTwoPapers(document: Printed): Promise<boolean> {
  if (document.isVatPayer !== false) return false
  const response = await apiFetch('/api/identity/company').catch(() => null)
  if (!response?.ok) return false
  const company = (await response.json()) as { countryCode?: string; taxId?: string | null }
  if (company.countryCode !== 'AZ') return false
  // A posted document prints what was written on it; a draft, the company and the customer as they are now.
  if (document.status === 'posted') return Boolean(document.sellerTaxId || document.buyerTaxId)
  if (company.taxId) return true
  try {
    return Boolean((await getRecord('customer', document.customerId ?? '')).data.taxId)
  } catch {
    // A member who may not read the customer is asked: the paper chosen is right either way.
    return true
  }
}

/**
 * The question Print and Preview ask where the paper can be chosen. `choose` answers the paper, or null when the reader
 * cancelled or a question is already open. Nothing is remembered: every print asks again. The screen draws `question`.
 */
export function usePrintForm(): { choose: (document: Printed) => Promise<Paper | null>; question: ReactNode } {
  const intl = useIntl()
  const [asking, setAsking] = useState<((paper: Paper | null) => void) | null>(null)
  const choosing = useRef(false)

  async function choose(document: Printed): Promise<Paper | null> {
    if (choosing.current) return null
    choosing.current = true
    try {
      if (!(await hasTwoPapers(document))) return {}
      return await new Promise<Paper | null>((resolve) => setAsking(() => resolve))
    } finally {
      choosing.current = false
    }
  }

  function answer(paper: Paper | null) {
    setAsking(null)
    asking?.(paper)
  }

  const text = (id: string) => intl.formatMessage({ id })
  const question = asking && (
    <ConfirmDialog
      className="print-form"
      title={text('print.form.title')}
      confirmLabel={text('print.form.full')}
      otherLabel={text('print.form.simple')}
      cancelLabel={text('journal.confirm.cancel')}
      evenAnswers
      onConfirm={() => answer({})}
      onOther={() => answer({ form: 'simple' })}
      onCancel={() => answer(null)}
    />
  )
  return { choose, question }
}
