import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { apiFetch } from '../auth/apiFetch'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { readJson } from '../metadata/api'
import { useShellKey } from './shellKeys'

type Party = { id: string; name: string; taxId: string | null; isActive: boolean }

/** `GET /api/search`: a kind the caller may not read is absent, at most five hits of each. */
type SearchResponse = {
  query: string
  customers?: Party[]
  suppliers?: Party[]
  products?: { id: string; code: string; name: string; isActive: boolean; markedForDeletion?: boolean }[]
  documents?: { id: string; kind: 'invoice' | 'credit_note'; number: string; issueDate: string; buyerName: string | null }[]
}

/** The record a hit stands for. */
export type SearchTarget = { kind: 'customer' | 'supplier' | 'product' | 'invoice' | 'credit_note'; id: string }

type Hit = { target: SearchTarget; title: string; detail: string }

type Answer = { query: string; found: SearchResponse } | { query: string; reason: string }

/** How long typing has to pause before the server is asked. */
const PAUSE = 200

/** The server refuses a longer text. */
const MAX_LENGTH = 100

/**
 * The top bar's search: a combobox whose list groups the hits by kind. The arrows move through them, Enter or a click
 * opens one, Escape closes the list and then empties the box.
 */
export function SearchBox({ onOpen }: { onOpen: (target: SearchTarget) => void }) {
  const intl = useIntl()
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
            !controller.signal.aborted && setAnswer({ query, reason: cause instanceof Error ? cause.message : String(cause) }),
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
  const reason = current && 'reason' in current ? current.reason : null
  const shown = open && query !== ''

  const detail = (...parts: (string | null)[]) => parts.filter(Boolean).join(' · ')
  const inactive = (isActive: boolean) => (isActive ? null : intl.formatMessage(message('journal.notActive')))
  const parties = (kind: 'customer' | 'supplier', list: Party[] = []): Hit[] =>
    list.map((party) => ({
      target: { kind, id: party.id },
      title: party.name,
      detail: detail(party.taxId, inactive(party.isActive)),
    }))

  const groups = [
    { label: message('nav.item.customers'), hits: parties('customer', found?.customers) },
    { label: message('nav.item.suppliers'), hits: parties('supplier', found?.suppliers) },
    {
      label: message('nav.item.products'),
      hits: (found?.products ?? []).map<Hit>((product) => ({
        target: { kind: 'product', id: product.id },
        title: product.name,
        detail: detail(
          product.code,
          inactive(product.isActive),
          product.markedForDeletion ? intl.formatMessage(message('journal.marked')) : null,
        ),
      })),
    },
    {
      label: message('nav.group.documents'),
      hits: (found?.documents ?? []).map<Hit>((document) => ({
        target: { kind: document.kind, id: document.id },
        title: document.number,
        detail: detail(
          intl.formatMessage(message(document.kind === 'credit_note' ? 'sales.kind.creditNote' : 'sales.kind.invoice')),
          formatDate(document.issueDate, format),
          document.buyerName,
        ),
      })),
    },
  ].filter((group) => group.hits.length > 0)

  const hits = groups.flatMap((group) => group.hits)
  const expanded = shown && hits.length > 0
  const optionId = (index: number) => `${id}-option-${index}`
  const activeId = expanded && active >= 0 && active < hits.length ? optionId(active) : undefined

  useEffect(() => {
    if (activeId) document.getElementById(activeId)?.scrollIntoView?.({ block: 'nearest' })
  }, [activeId])

  function choose(target: SearchTarget) {
    setText('')
    setAnswer(null)
    setOpen(false)
    setActive(-1)
    // Also puts a phone's keyboard away, which would cover the record.
    input.current?.blur()
    onOpen(target)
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
        choose(hits[active].target)
      }
    } else if (event.key === 'Escape') {
      event.preventDefault()
      if (shown) setOpen(false)
      else setText('')
      setActive(-1)
    }
  }

  let status: string | null = null
  if (!current) status = intl.formatMessage(message('search.searching'))
  else if (found) {
    status = hits.length === 0 ? intl.formatMessage(message('select.empty')) : intl.formatMessage(message('search.count'), { count: hits.length })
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
        placeholder={intl.formatMessage(message('nav.search'))}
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
                        key={hit.target.id}
                        id={optionId(position)}
                        role="option"
                        aria-selected={position === active}
                        className="search-option"
                        onMouseMove={() => setActive(position)}
                        onClick={() => choose(hit.target)}
                      >
                        <span className="search-option-title">{hit.title}</span>
                        <span className="search-option-detail">{hit.detail}</span>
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
