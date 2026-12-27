import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { NoPermission } from '../components/states'
import { message } from '../i18n/locale'
import { StockDocumentsJournal } from '../journal/StockDocumentsJournal'
import type { DocumentKind } from './api'
import { OpeningFile } from './OpeningFile'
import { StockDocumentView } from './StockDocumentView'
import { StockPostingForm, type OpenItem } from './StockPostingForm'

type View = { mode: 'list' } | { mode: 'new' } | { mode: 'file' } | { mode: 'view'; id: string }

/** Mədaxil, Məxaric, Yerdəyişmə and opening stock: the journal, a new document, and a posted one. */
export function StockDocuments({
  kind,
  initialId,
  openItem,
}: {
  kind: DocumentKind
  /** The posted document to open at once. */
  initialId?: string
  openItem?: OpenItem
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const [view, setView] = useState<View>(initialId ? { mode: 'view', id: initialId } : { mode: 'list' })
  const toList = () => setView({ mode: 'list' })
  const toNew = () => setView({ mode: 'new' })

  // The menu hides the page without both rights; a window that was already open says why it is empty.
  if (kind === 'opening' && !(can(user, 'inventory.opening') && can(user, 'inventory.read'))) {
    return (
      <section className="records">
        <NoPermission text={intl.formatMessage(message('openingStock.forbidden'))} />
      </section>
    )
  }

  if (view.mode === 'new') return <StockPostingForm kind={kind} openItem={openItem} onClose={toList} />
  if (view.mode === 'file') return <OpeningFile onClose={toList} onOpen={(id) => setView({ mode: 'view', id })} />
  if (view.mode === 'view') {
    return <StockDocumentView kind={kind} id={view.id} openItem={openItem} onCreate={toNew} onClose={toList} />
  }
  return (
    <StockDocumentsJournal
      kind={kind}
      onCreate={toNew}
      onOpen={(id) => setView({ mode: 'view', id })}
      onImport={kind === 'opening' ? () => setView({ mode: 'file' }) : undefined}
    />
  )
}
