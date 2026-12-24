import { useState } from 'react'
import { PriceSettingForm } from './PriceSettingForm'
import { PriceSettingJournal } from './PriceSettingJournal'

export type OpenRecord = (sectionId: string, itemId: string, recordId?: string) => void

/** `seq` mounts a fresh form each time one is opened, a copy made from an open document included. */
type View = { kind: 'list' } | { kind: 'form'; id: string | null; copyFrom?: string; seq: number }

/** The price setting documents (GH #775): their journal, and the form of one. */
export function PriceSetting({ openItem }: { openItem?: OpenRecord }) {
  const [view, setView] = useState<View>({ kind: 'list' })
  const open = (id: string | null, copyFrom?: string) =>
    setView((now) => ({ kind: 'form', id, copyFrom, seq: now.kind === 'form' ? now.seq + 1 : 1 }))

  return view.kind === 'list' ? (
    <PriceSettingJournal onOpen={(id) => open(id)} onCreate={() => open(null)} onCopy={(id) => open(null, id)} />
  ) : (
    <PriceSettingForm
      key={view.seq}
      id={view.id}
      copyFrom={view.copyFrom}
      onCopy={(id) => open(null, id)}
      onClose={() => setView({ kind: 'list' })}
      openItem={openItem}
    />
  )
}
