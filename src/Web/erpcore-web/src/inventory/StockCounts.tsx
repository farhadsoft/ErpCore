import { useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { CountsJournal } from '../journal/CountsJournal'
import { CountForm } from './CountForm'

type View = { mode: 'list' } | { mode: 'form'; id: string | null }

/** İnventarizasiya: the journal and the stock count form. */
export function StockCounts({ openItem }: { openItem?: (sectionId: string, itemId: string, recordId?: string) => void }) {
  const [view, setView] = useState<View>({ mode: 'list' })
  const canWrite = can(useAuth().user, 'inventory.write')

  if (view.mode === 'form') return <CountForm id={view.id} viewOnly={!canWrite} openItem={openItem} onClose={() => setView({ mode: 'list' })} />
  return (
    <CountsJournal
      onOpen={(id) => setView({ mode: 'form', id })}
      onCreate={canWrite ? () => setView({ mode: 'form', id: null }) : undefined}
    />
  )
}
