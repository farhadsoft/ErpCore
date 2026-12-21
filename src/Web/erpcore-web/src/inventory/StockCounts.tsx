import { useState } from 'react'
import { CountsJournal } from '../journal/CountsJournal'
import { CountForm } from './CountForm'

type View = { mode: 'list' } | { mode: 'form'; id: string | null }

/** İnventarizasiya: the journal and the stock count form. */
export function StockCounts() {
  const [view, setView] = useState<View>({ mode: 'list' })

  if (view.mode === 'form') return <CountForm id={view.id} onClose={() => setView({ mode: 'list' })} />
  return (
    <CountsJournal
      onOpen={(id) => setView({ mode: 'form', id })}
      onCreate={() => setView({ mode: 'form', id: null })}
    />
  )
}
