import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { NoPermission } from '../components/states'
import { message } from '../i18n/locale'
import type { ListLink } from '../journal/listLink'
import { StockDocumentsJournal } from '../journal/StockDocumentsJournal'
import { keepsDrafts, type DocumentKind } from './api'

/** Mədaxil, Məxaric, Yerdəyişmə and opening stock: the journal. A new document and a stored one have windows of their own. */
export function StockDocuments({ kind, initial }: { kind: DocumentKind; initial?: ListLink }) {
  const intl = useIntl()
  const { user } = useAuth()
  const documents = useDocuments()

  // The menu hides the page without both rights; a window that was already open says why it is empty.
  if (kind === 'opening' && !(can(user, 'inventory.opening') && can(user, 'inventory.read'))) {
    return (
      <section className="records">
        <NoPermission text={intl.formatMessage(message('openingStock.forbidden'))} />
      </section>
    )
  }

  return (
    <StockDocumentsJournal
      kind={kind}
      initial={initial}
      // A reader only looks (decision 210); opening stock has its own right, checked above.
      onCreate={kind === 'opening' || can(user, 'inventory.write') ? () => documents.open({ type: kind, id: null }) : undefined}
      onOpen={(id, draft) => documents.open(draft && keepsDrafts(kind) ? { type: kind, id, draft: true } : { type: kind, id })}
      onImport={kind === 'opening' ? () => documents.open({ type: 'openingFile', id: null }) : undefined}
    />
  )
}
