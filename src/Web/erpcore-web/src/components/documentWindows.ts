/**
 * How the screens reach the windows of documents (decision 175). `useDocuments` is for whatever opens a document; inside a
 * document's own window `useDocumentWindow` is how its form closes itself and names its tab.
 */
import { createContext, useContext, useEffect } from 'react'
import type { DocumentName, DocumentOpening, DocumentType } from './windows'

export type Documents = {
  /** Shows the document's window, or opens one beside the window on screen. */
  open: (opening: DocumentOpening) => void
  /**
   * For a list about to post or mark a document: when its window holds unsaved work, shows that window, says why, and answers
   * true, so the list leaves the document alone.
   */
  holdsBack: (type: DocumentType, id: string, document: string) => boolean
  /** For a list that has deleted the document: its window, when nothing is typed in it, goes. */
  gone: (type: DocumentType, id: string) => void
  /** Closes a window by its key, without asking: for what was thrown away from outside it. */
  close?: (key: string) => void
}

export const DocumentsContext = createContext<Documents | null>(null)

export function useDocuments(): Documents {
  const documents = useContext(DocumentsContext)
  if (!documents) throw new Error('A screen that opens documents needs the windows around it.')
  return documents
}

export type ThisDocumentWindow = {
  /** Opens a document's window from this one. */
  open: (opening: DocumentOpening) => void
  /** Closes this window without asking: the form has asked, or has nothing to lose. */
  close: () => void
  /** The stored id of what the window shows now, and what to call it. */
  named: (id: string | null, name: DocumentName) => void
}

export const DocumentWindowContext = createContext<ThisDocumentWindow | null>(null)

/** Null outside a document's own window, where a form still sits inside its list. */
export const useDocumentWindow = () => useContext(DocumentWindowContext)

/** Keeps the tab of the window saying what the form shows. */
export function useDocumentName(id: string | null, { number, party, date, posted }: DocumentName): void {
  const window = useDocumentWindow()
  useEffect(() => window?.named(id, { number, party, date, posted }), [window, id, number, party, date, posted])
}
