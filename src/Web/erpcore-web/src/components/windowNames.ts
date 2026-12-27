/** What the strip and the lists of windows call a window. */
import type { IntlShape } from 'react-intl'
import { message } from '../i18n/locale'
import { isCard, type DocumentWindow, type OpenWindow } from './windows'

export type WindowNames = {
  /** On the tab: the number once there is one. */
  title: string
  /** Under the pointer: the kind of document as well. */
  tooltip: string
  /** The second line in the list of windows. */
  detail: string
}

export function documentNames(intl: IntlShape, { type, id, serial, name }: DocumentWindow): WindowNames {
  const text = (key: Parameters<typeof message>[0], values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const kind = text(`nav.document.kind.${type}`)
  const { number, party, date, posted } = name
  const join = (...parts: (string | undefined)[]) => parts.filter(Boolean).join(' · ')

  if (number) return { title: number, tooltip: `${kind} ${number}`, detail: join(kind, party) }
  const numbered = (words: string) => (serial > 1 ? `${words} ${serial}` : words)
  // A card goes by the name of its record.
  if (isCard(type)) {
    const title = party ?? (id === null ? numbered(text(`nav.document.new.${type}`)) : kind)
    return { title, tooltip: party ? text(`nav.document.card.${type}`, { name: party }) : title, detail: kind }
  }
  if (id === null && type !== 'supplierAccount') {
    const title = numbered(text(`nav.document.new.${type}`))
    return { title, tooltip: join(title, party), detail: join(kind, date) }
  }
  // A saved draft has no number yet, so it goes by whom it is with. Before the form has read it, by its kind.
  const title = party ? text(`nav.document.draft.${type}`, { party }) : kind
  return { title, tooltip: title, detail: posted ? kind : text('nav.document.draftDetail', { kind }) }
}

/**
 * The names of the document windows, by window key. Two drafts for one customer would read the same, so a title that an
 * earlier window already has is followed by 2, 3.
 */
export function titledDocuments(intl: IntlShape, windows: readonly OpenWindow[]): Map<string, WindowNames> {
  const seen = new Map<string, number>()
  return new Map(
    windows.flatMap(({ key, document }): [string, WindowNames][] => {
      if (!document) return []
      const names = documentNames(intl, document)
      const count = (seen.get(names.title) ?? 0) + 1
      seen.set(names.title, count)
      if (count === 1) return [[key, names]]
      const title = `${names.title} ${count}`
      return [[key, { ...names, title, tooltip: names.tooltip === names.title ? title : names.tooltip }]]
    }),
  )
}
