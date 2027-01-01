import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { apiFetch } from '../auth/apiFetch'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { readJson } from '../metadata/api'
import type { Section } from '../navigation'
import { KIND_PLACES, menuPlaces, sectionOf, type SearchKind } from './searchPlaces'
import { useShellKey } from './shellKeys'
import { usePhone } from './usePhone'

type Party = { id: string; name: string; taxId: string | null; isActive: boolean }

type DocumentKind = Exclude<SearchKind, 'customer' | 'supplier' | 'product'>

/** In the order the list shows them. */
const DOCUMENT_KINDS: readonly DocumentKind[] = [
  'order',
  'invoice',
  'credit_note',
  'receipt',
  'issue',
  'transfer',
  'opening',
  'count',
  'price_document',
  'supplier_payment',
  'expense',
  'money_transfer',
  'owner_money',
]

/** `GET /api/search`: a kind the caller may not read is absent, at most five hits of each, and `more` names those holding more. */
type SearchResponse = {
  query: string
  customers?: Party[]
  suppliers?: Party[]
  products?: { id: string; code: string; name: string; isActive: boolean; markedForDeletion?: boolean }[]
  documents?: { id: string; kind: DocumentKind; number: string | null; date: string; name: string | null; reference: string | null }[]
  more?: SearchKind[]
}

/** One row of the list: a menu place, a record, or "all in the list" of a kind. `recordId` `''` opens the list afresh. */
type Hit = { key: string; itemId: string; sectionId: string; recordId?: string; title: string; detail: string }

type Answer = { query: string; found: SearchResponse } | { query: string; cause: unknown }

/**
 * How long typing has to pause before the server is asked: each request searches many tables. A request still running when the text
 * changes is aborted, which stops it on the server too.
 */
const PAUSE = 300

/** From this length on the menu items and the documents are searched; the server searches parties and products from one letter. */
const FULL_SEARCH_LENGTH = 2

/** The server refuses a longer text. */
const MAX_LENGTH = 100

/**
 * The top bar's search: a combobox whose list groups the hits by kind. The arrows move through them, Enter or a click
 * opens one, Escape closes the list and then empties the box.
 */
export function SearchBox({
  menu,
  onOpen,
}: {
  /** The member's own menu: what can be found, and where each hit leads. */
  menu: readonly Section[]
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void
}) {
  const intl = useIntl()
  const phone = usePhone()
  const reasonOf = useReason()
  const format = useDisplayFormat()
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  const [text, setText] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)
  const [answer, setAnswer] = useState<Answer | null>(null)
  const [attempt, setAttempt] = useState(0)

  // A pasted tab or line break is a space here: the server refuses control characters.
  const query = text.replace(/\p{Cc}/gu, ' ').trim()

  useEffect(() => {
    if (!query) return
    const controller = new AbortController()
    const timer = setTimeout(() => {
      apiFetch(`/api/search?${new URLSearchParams({ q: query })}`, { signal: controller.signal })
        .then((response) => readJson<SearchResponse>(response))
        .then(
          (found) => !controller.signal.aborted && setAnswer({ query, found }),
          (cause: unknown) =>
            !controller.signal.aborted && setAnswer({ query, cause }),
        )
    }, PAUSE)
    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [query, attempt])

  // Only the answer to the text in the box is shown: an older one would offer records the user is no longer asking for.
  const current = answer?.query === query ? answer : null
  const found = current && 'found' in current ? current.found : null
  const reason = current && 'cause' in current ? reasonOf(current.cause) : null
  const shown = open && query !== ''

  const detail = (...parts: (string | null)[]) => parts.filter(Boolean).join(' · ')
  const inactive = (isActive: boolean) => (isActive ? null : intl.formatMessage(message('journal.notActive')))

  /** A kind's hits, and nothing at all for a member who cannot open its screen. */
  function groupOf(kind: SearchKind, records: { id: string; date?: string; title: string; detail: string }[]) {
    const { itemId, label, byDate } = KIND_PLACES[kind]
    const sectionId = sectionOf(menu, itemId)
    if (sectionId === undefined) return { label: message(label), hits: [] as Hit[] }
    const hits = records.map<Hit>((record) => ({
      key: `${kind}:${record.id}`,
      sectionId,
      itemId,
      recordId: byDate ? record.date : record.id,
      title: record.title,
      detail: record.detail,
    }))
    if (found?.more?.includes(kind)) {
      hits.push({ key: `more:${kind}`, sectionId, itemId, recordId: '', title: intl.formatMessage(message('search.all')), detail: '' })
    }
    return { label: message(label), hits }
  }

  const parties = (list: Party[] = []) =>
    list.map((party) => ({ id: party.id, title: party.name, detail: detail(party.taxId, inactive(party.isActive)) }))

  const groups = [
    // Menu places are matched here, so they stand first and wait for no answer.
    {
      label: message('search.menu'),
      hits: menuPlaces(intl, menu, query).map<Hit>((place) => ({ key: `menu:${place.itemId}`, detail: '', ...place })),
    },
    groupOf('customer', parties(found?.customers)),
    groupOf('supplier', parties(found?.suppliers)),
    groupOf(
      'product',
      (found?.products ?? []).map((product) => ({
        id: product.id,
        title: product.name,
        detail: detail(
          product.code,
          inactive(product.isActive),
          product.markedForDeletion ? intl.formatMessage(message('journal.marked')) : null,
        ),
      })),
    ),
    ...DOCUMENT_KINDS.map((kind) =>
      groupOf(
        kind,
        (found?.documents ?? [])
          .filter((document) => document.kind === kind)
          .map((document) => ({
            id: document.id,
            date: document.date,
            title: document.number ?? intl.formatMessage(message('sales.status.draft')),
            detail: detail(formatDate(document.date, format), document.name, document.reference),
          })),
      ),
    ),
  ].filter((group) => group.hits.length > 0)

  const hits = groups.flatMap((group) => group.hits)
  const expanded = shown && hits.length > 0
  const optionId = (index: number) => `${id}-option-${index}`
  const activeId = expanded && active >= 0 && active < hits.length ? optionId(active) : undefined

  useEffect(() => {
    if (activeId) document.getElementById(activeId)?.scrollIntoView?.({ block: 'nearest' })
  }, [activeId])

  function choose(hit: Hit) {
    setText('')
    setAnswer(null)
    setOpen(false)
    setActive(-1)
    // Also puts a phone's keyboard away, which would cover the record.
    input.current?.blur()
    onOpen(hit.sectionId, hit.itemId, hit.recordId)
  }

  // Ctrl+F comes here from anywhere; pressed again in the box it is left to the browser's own find.
  useShellKey((event) => {
    if (!event.ctrlKey || event.altKey || event.metaKey || event.shiftKey || event.code !== 'KeyF') return false
    if (document.activeElement === input.current) return false
    input.current?.focus()
    return true
  })

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) setOpen(true)
      else if (hits.length > 0) {
        const step = event.key === 'ArrowDown' ? 1 : -1
        setActive(active < 0 && step < 0 ? hits.length - 1 : (active + step + hits.length) % hits.length)
      }
    } else if (event.key === 'Enter') {
      if (activeId) {
        event.preventDefault()
        choose(hits[active])
      }
    } else if (event.key === 'Escape') {
      event.preventDefault()
      if (shown) setOpen(false)
      else setText('')
      setActive(-1)
    }
  }

  /** What this member can search: the empty result says it. */
  function nothingFound() {
    const kinds = Object.values(KIND_PLACES).filter((kind) => sectionOf(menu, kind.itemId) !== undefined)
    if (kinds.length === 0) return intl.formatMessage(message('select.empty'))
    // After one letter the menu and the documents were not searched, so it must not say they hold nothing.
    if (query.length < FULL_SEARCH_LENGTH) return intl.formatMessage(message('search.short'))
    const places = kinds.map((kind) => intl.formatMessage(message(kind.label))).join(', ')
    return intl.formatMessage(message('search.empty'), { places })
  }

  let status: string | null = null
  if (!current) status = intl.formatMessage(message('search.searching'))
  else if (found) {
    const records = hits.filter((hit) => !hit.key.startsWith('more:')).length
    status = hits.length === 0 ? nothingFound() : intl.formatMessage(message('search.count'), { count: records })
  }

  let index = 0
  return (
    <div
      className="search"
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false)
      }}
    >
      <input
        ref={input}
        type="text"
        role="combobox"
        className="topbar-search"
        aria-label={intl.formatMessage(message('nav.searchLabel'))}
        aria-autocomplete="list"
        aria-expanded={expanded}
        aria-controls={expanded ? `${id}-list` : undefined}
        aria-activedescendant={activeId}
        placeholder={intl.formatMessage(message(phone ? 'nav.search.phone' : 'nav.search'))}
        autoComplete="off"
        spellCheck={false}
        maxLength={MAX_LENGTH}
        value={text}
        onChange={(event) => {
          setText(event.target.value)
          setOpen(true)
          setActive(-1)
        }}
        onFocus={() => setOpen(true)}
        onClick={() => setOpen(true)}
        onKeyDown={onKeyDown}
      />
      {shown && (
        <div
          className="search-panel"
          // A press inside the list must not take the focus from the box, which would close it before the click lands. The panel's
          // own scrollbar is left alone.
          onMouseDown={(event) => {
            if (event.target !== event.currentTarget) event.preventDefault()
          }}
        >
          {status !== null && (
            <p role="status" className={hits.length > 0 ? 'search-count' : 'search-note'}>
              {status}
            </p>
          )}
          {reason !== null && (
            <div className="search-note">
              <p role="alert" className="error">
                {intl.formatMessage(message('search.failed'), { reason })}
              </p>
              <button
                type="button"
                className="journal-button"
                onClick={() => {
                  setAnswer(null)
                  setAttempt((value) => value + 1)
                  input.current?.focus()
                }}
              >
                {intl.formatMessage(message('journal.retry'))}
              </button>
            </div>
          )}
          {expanded && (
            <div role="listbox" id={`${id}-list`} aria-label={intl.formatMessage(message('search.results'))}>
              {groups.map((group) => (
                <div key={group.label.id} role="group" aria-labelledby={`${id}-${group.label.id}`}>
                  <div id={`${id}-${group.label.id}`} role="presentation" className="search-group-title">
                    {intl.formatMessage(group.label)}
                  </div>
                  {group.hits.map((hit) => {
                    const position = index++
                    return (
                      <div
                        key={hit.key}
                        id={optionId(position)}
                        role="option"
                        aria-selected={position === active}
                        className="search-option"
                        onMouseMove={() => setActive(position)}
                        onClick={() => choose(hit)}
                      >
                        <span className="search-option-title">{hit.title}</span>
                        {hit.detail && <span className="search-option-detail">{hit.detail}</span>}
                      </div>
                    )
                  })}
                </div>
              ))}
            </div>
          )}
        </div>
      )}
    </div>
  )
}
