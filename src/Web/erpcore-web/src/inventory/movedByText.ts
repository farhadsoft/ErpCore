import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { MovedBy } from '../metadata/api'

const KINDS: Partial<Record<string, MessageKey>> = {
  receipt: 'nav.document.kind.receipt',
  issue: 'nav.document.kind.issue',
  transfer: 'nav.document.kind.transfer',
  opening: 'nav.document.kind.opening',
  count: 'nav.document.kind.count',
  invoice: 'nav.document.kind.invoice',
  credit_note: 'nav.document.kind.credit_note',
}

/** The documents that moved one product, as a sentence under its line; empty when none may be named. */
export function movedByText(intl: IntlShape, moved: MovedBy[string] | undefined): string {
  if (!moved || moved.documents.length === 0) return ''
  const documents = moved.documents
    .map(({ kind, number }) => {
      const key = KINDS[kind]
      return key ? `${intl.formatMessage(message(key))} ${number}` : number
    })
    .join(', ')
  const count = moved.count - moved.documents.length
  return count > 0
    ? intl.formatMessage(message('openingStock.moved.documentsMore'), { documents, count })
    : intl.formatMessage(message('openingStock.moved.documents'), { documents })
}
