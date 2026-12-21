import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { useWindowState } from '../components/windowContext'

/**
 * One answer of a list: its rows, and where the next page starts (`null` when there is none). `capped` says the list stopped at
 * the server's limit with no way to ask for the rest.
 */
export type JournalPage<Row> = { rows: Row[]; next: string | null; capped?: boolean }

type Loaded<Row> = JournalPage<Row> & { key: string; error: string | null; cause?: unknown }

/** The pages walked so far: the last one is on screen, `offset` rows come before it. */
type Trail = { key: string; steps: { cursor: string | null; offset: number }[] }

/** Why a request failed, in words: a 403 reads as "no access", anything else as the problem's headline. */
export function useReason(forbidden: MessageKey): (cause: unknown) => string {
  const intl = useIntl()
  const headline = useProblemTitle()
  return (cause) => {
    if (cause instanceof ForbiddenError) return intl.formatMessage(message(forbidden))
    if (cause instanceof ProblemError) return headline(cause)
    return cause instanceof Error ? cause.message : String(cause)
  }
}

/**
 * One page of a journal's rows, walked forwards and back by cursor. `key` names the request (its filters): a new key starts at
 * the first page again, and an answer to an older request is never shown, so "loading" is simply "no result for the current
 * request yet". `reload` reads the page on screen again. Rows come in the server's order.
 */
export function useJournal<Row>(
  key: string,
  load: (cursor: string | null, signal: AbortSignal) => Promise<JournalPage<Row>>,
  forbidden: MessageKey,
) {
  const intl = useIntl()
  const reason = useReason(forbidden)
  const { visit } = useWindowState()
  const [result, setResult] = useState<Loaded<Row> | null>(null)
  const [trail, setTrail] = useState<Trail>({ key, steps: [{ cursor: null, offset: 0 }] })
  const [reloadTick, setReloadTick] = useState(0)
  // A cursor belongs to the rows it was read from: another filter starts at the first page.
  if (trail.key !== key) setTrail({ key, steps: [{ cursor: null, offset: 0 }] })
  const steps = trail.key === key ? trail.steps : [{ cursor: null, offset: 0 }]
  const { cursor, offset } = steps[steps.length - 1]
  const requestKey = `${key}|${reloadTick}|${steps.length}|${cursor}`
  const current = result?.key === requestKey ? result : null
  const failure = (cause: unknown) => intl.formatMessage(message('journal.error'), { reason: reason(cause) })

  useEffect(() => {
    const abort = new AbortController()
    load(cursor, abort.signal).then(
      (page) => !abort.signal.aborted && setResult({ key: requestKey, ...page, error: null }),
      (cause) =>
        !abort.signal.aborted && setResult({ key: requestKey, rows: [], next: null, error: failure(cause), cause }),
    )
    return () => abort.abort()
    // `load` and `failure` are rebuilt on every render; `requestKey` is what says the request changed. `visit` reads the same
    // request again when its window is shown, with the rows on screen until the answer arrives (GH #477).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestKey, visit])

  return {
    rows: current?.rows ?? [],
    offset,
    capped: current?.capped === true,
    hasPrev: steps.length > 1,
    hasNext: current !== null && current.next !== null,
    error: current?.error ?? null,
    cause: current?.cause,
    loading: current === null,
    reload: () => setReloadTick((tick) => tick + 1),
    prevPage: () => setTrail({ key, steps: steps.slice(0, -1) }),
    nextPage: () => {
      if (!current?.next) return
      setTrail({ key, steps: [...steps, { cursor: current.next, offset: offset + current.rows.length }] })
    },
  }
}

/** How many rows are known to exist: those of the pages walked, with "+" while there are more. */
export function seenCount(journal: { rows: readonly unknown[]; offset: number; hasNext: boolean; capped: boolean }): string {
  return `${journal.offset + journal.rows.length}${journal.hasNext || journal.capped ? '+' : ''}`
}

/** The pager of one page, for a journal that has more than one. */
export function pagerOf(journal: {
  rows: readonly unknown[]
  offset: number
  hasPrev: boolean
  hasNext: boolean
  prevPage: () => void
  nextPage: () => void
}) {
  if (!journal.hasPrev && !journal.hasNext) return undefined
  return {
    range: journal.rows.length > 0 ? `${journal.offset + 1}–${journal.offset + journal.rows.length}` : undefined,
    hasPrev: journal.hasPrev,
    hasNext: journal.hasNext,
    onPrev: journal.prevPage,
    onNext: journal.nextPage,
  }
}

/** A list that grows with "load more" (the audit log), where `useJournal` turns pages. */
export function useGrowingList<Row>(
  key: string,
  load: (cursor: string | null, signal: AbortSignal) => Promise<JournalPage<Row>>,
  forbidden: MessageKey,
) {
  const intl = useIntl()
  const reason = useReason(forbidden)
  const { visit } = useWindowState()
  const [result, setResult] = useState<Loaded<Row> | null>(null)
  const [paging, setPaging] = useState(false)
  const [reloadTick, setReloadTick] = useState(0)
  const controller = useRef<AbortController | null>(null)
  const requestKey = `${key}|${reloadTick}`
  const current = result?.key === requestKey ? result : null
  const failure = (cause: unknown) => intl.formatMessage(message('journal.error'), { reason: reason(cause) })

  useEffect(() => {
    const abort = new AbortController()
    controller.current = abort
    // Read again on return to the window, the list comes back as long as it was, not cut back to its first page.
    const wanted = current?.rows.length ?? 0
    const read = async () => {
      let page = await load(null, abort.signal)
      while (page.next && page.rows.length < wanted && !abort.signal.aborted) {
        const more = await load(page.next, abort.signal)
        page = { rows: page.rows.concat(more.rows), next: more.next }
      }
      return page
    }
    read().then(
      (page) => !abort.signal.aborted && setResult({ key: requestKey, ...page, error: null }),
      (cause) =>
        !abort.signal.aborted && setResult({ key: requestKey, rows: [], next: null, error: failure(cause) }),
    )
    return () => abort.abort()
    // `load` and `failure` are rebuilt on every render; `requestKey` is what says the request changed.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestKey, visit])

  async function loadMore() {
    const cursor = current?.next
    const signal = controller.current?.signal
    if (!cursor || !signal) return
    setPaging(true)
    try {
      const page = await load(cursor, signal)
      if (signal.aborted) return
      setResult((previous) =>
        previous?.key === requestKey
          ? { key: requestKey, rows: previous.rows.concat(page.rows), next: page.next, error: null }
          : previous,
      )
    } catch (cause) {
      if (signal.aborted) return
      const error = failure(cause)
      setResult((previous) => (previous?.key === requestKey ? { ...previous, error } : previous))
    } finally {
      // Also after an abort: a page overtaken by a new filter must not leave the journal loading.
      setPaging(false)
    }
  }

  return {
    rows: current?.rows ?? [],
    hasMore: current !== null && current.next !== null,
    error: current?.error ?? null,
    loading: current === null || paging,
    reload: () => setReloadTick((tick) => tick + 1),
    loadMore: () => void loadMore(),
  }
}

/** `value`, but only after it has stayed the same for `delay` ms: a search box does not ask the server on every key. */
export function useDebounced(value: string, delay = 300): string {
  const [settled, setSettled] = useState(value)

  useEffect(() => {
    // An emptied box settles at once, so the text before it is forgotten rather than sent when typing starts again.
    const timer = setTimeout(() => setSettled(value), value === '' ? 0 : delay)
    return () => clearTimeout(timer)
  }, [value, delay])

  // Clearing the box applies at once.
  return value === '' ? '' : settled
}
