import { useState } from 'react'
import { StockDocumentsJournal } from '../journal/StockDocumentsJournal'
import type { PostingKind } from './api'
import { StockDocumentView } from './StockDocumentView'
import { StockPostingForm } from './StockPostingForm'

type View = { mode: 'list' } | { mode: 'new' } | { mode: 'view'; id: string }

/** Mədaxil, Məxaric and Yerdəyişmə: the journal, a new document, and a posted one. */
export function StockDocuments({ kind }: { kind: PostingKind }) {
  const [view, setView] = useState<View>({ mode: 'list' })
  const toList = () => setView({ mode: 'list' })

  if (view.mode === 'new') return <StockPostingForm kind={kind} onClose={toList} />
  if (view.mode === 'view') return <StockDocumentView kind={kind} id={view.id} onClose={toList} />
  return (
    <StockDocumentsJournal
      kind={kind}
      onCreate={() => setView({ mode: 'new' })}
      onOpen={(id) => setView({ mode: 'view', id })}
    />
  )
}
