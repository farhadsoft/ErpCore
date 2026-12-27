import { useMemo, useState, type ReactNode } from 'react'
import { DocumentWindowContext, DocumentsContext, type Documents } from '../components/documentWindows'
import { WindowPane } from '../components/WindowPane'
import type { DocumentOpening } from '../components/windows'
import { DocumentScreen } from './DocumentScreen'

type Opened = { key: string; opening: DocumentOpening }

/**
 * What a list needs of the shell, for the tests that render one without it (decision 175): each document it opens has a window
 * over the list, the list stays mounted under it, and closing the window goes back to what was under it.
 */
export function InWindows({
  children,
  openItem = () => {},
  first,
}: {
  children: ReactNode
  /** A document whose window is open from the start. */
  first?: DocumentOpening
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}) {
  const [opened, setOpened] = useState<Opened[]>(() => (first ? [{ key: 'document:0', opening: first }] : []))
  const documents = useMemo<Documents>(
    () => ({
      open: (opening) => setOpened((list) => [...list, { key: `document:${list.length + 1}`, opening }]),
      holdsBack: () => false,
      gone: (type, id) => setOpened((list) => list.filter((window) => window.opening.type !== type || window.opening.id !== id)),
    }),
    [],
  )
  return (
    <DocumentsContext.Provider value={documents}>
      <WindowPane windowKey="list" shown={opened.length === 0}>
        {children}
      </WindowPane>
      {opened.map((window, index) => (
        <WindowPane key={window.key} windowKey={window.key} shown={index === opened.length - 1}>
          <DocumentWindowContext.Provider
            value={{
              open: documents.open,
              close: () => setOpened((list) => list.filter((candidate) => candidate.key !== window.key)),
              named: () => {},
            }}
          >
            <DocumentScreen opening={window.opening} openItem={openItem} />
          </DocumentWindowContext.Provider>
        </WindowPane>
      ))}
    </DocumentsContext.Provider>
  )
}
