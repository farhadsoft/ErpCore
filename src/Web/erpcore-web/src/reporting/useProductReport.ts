import { useEffect, useRef, useState } from 'react'
import { ForbiddenError } from '../auth/apiFetch'
import { useWindowState } from '../components/windowContext'
import { useWarehouses } from '../inventory/useWarehouses'
import { useCompanyToday } from '../today'
import type { ProductPage } from './api'

/** How long typing has to stop before the server is asked. */
const PAUSE = 300

/** The lines of one page, the first and each further one; the button names this many. */
export const PAGE_STEP = 100

/** The most lines the server answers in one page; a window shown again reads what it had, up to this. */
const PAGE_LIMIT = 500

type AnyPage = ProductPage<unknown, unknown>

/** A report on screen: the first answer, which dates the report, and the lines read so far. */
type Shown<R extends AnyPage> = { query: string; report: R; rows: R['rows']; next: string | null; changed: boolean }

/**
 * A report by product: its shop, period and search, and its lines. Long reports come in pages; the totals are the server's and
 * cover every line.
 */
export function useProductReport<R extends AnyPage>(
  get: (query: URLSearchParams, signal?: AbortSignal) => Promise<R>,
  /** What only one of the reports asks with. An empty value is left out. */
  extra: Record<string, string> = {},
) {
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [warehouseId, setWarehouseId] = useState('')
  const [typed, setTyped] = useState('')
  const [search, setSearch] = useState('')
  // The report waits for the company's date; without an answer the server's own defaults apply.
  const [calendarRead, setCalendarRead] = useState(false)
  useCompanyToday((date) => {
    setCalendarRead(true)
    if (!date) return
    setFrom((value) => value || `${date.slice(0, 8)}01`)
    setTo((value) => value || date)
  })
  const [generation, setGeneration] = useState(0)
  const { visit } = useWindowState()
  const warehouses = useWarehouses()
  const [shown, setShown] = useState<Shown<R> | null>(null)
  const [more, setMore] = useState<'idle' | 'loading' | 'failed'>('idle')
  const [error, setError] = useState<{ forbidden: boolean; reason: string; cause: unknown } | null>(null)
  // Which request has been answered: until it is the one asked, the screen says the report is on its way.
  const [answered, setAnswered] = useState('')
  // How many lines are on screen, for a window shown again: it reads as many, not only the first page.
  const onScreen = useRef<{ key: string; lines: number }>({ key: '', lines: 0 })

  const parameters = new URLSearchParams()
  if (from) parameters.set('from', from)
  if (to) parameters.set('to', to)
  if (warehouseId) parameters.set('warehouseId', warehouseId)
  for (const [name, value] of Object.entries(extra)) {
    if (value) parameters.set(name, value)
  }
  if (search) parameters.set('search', search)
  const query = parameters.toString()

  useEffect(() => {
    const timer = setTimeout(() => setSearch(typed.trim()), PAUSE)
    return () => clearTimeout(timer)
  }, [typed])

  const asked = `${generation} ${visit} ${query}`

  useEffect(() => {
    if (!calendarRead) return
    const abort = new AbortController()
    const request = new URLSearchParams(query)
    const key = `${generation} ${query}`
    if (onScreen.current.key === key && onScreen.current.lines > PAGE_STEP) {
      request.set('limit', String(Math.min(onScreen.current.lines, PAGE_LIMIT)))
    }

    get(request, abort.signal).then(
      (report) => {
        if (abort.signal.aborted) return
        onScreen.current = { key, lines: report.rows.length }
        setAnswered(asked)
        setError(null)
        setMore('idle')
        setShown({ query, report, rows: report.rows, next: report.nextCursor, changed: false })
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        setAnswered(asked)
        setError({ forbidden: cause instanceof ForbiddenError, reason: cause instanceof Error ? cause.message : String(cause), cause })
      },
    )
    return () => abort.abort()
  }, [get, query, generation, calendarRead, asked])

  const current = shown?.query === query ? shown : null
  const report = current?.report ?? null

  function generate() {
    setError(null)
    setMore('idle')
    setShown(null)
    setGeneration((value) => value + 1)
  }

  function showMore(base: Shown<R>) {
    const request = new URLSearchParams(base.query)
    request.set('cursor', base.next!)
    request.set('limit', String(PAGE_STEP))
    setMore('loading')
    get(request).then(
      (page) => {
        // The report may have been made again meanwhile: its lines are not these.
        setShown((latest) => {
          if (latest !== base) return latest
          const rows = [...base.rows, ...page.rows]
          onScreen.current = { ...onScreen.current, lines: rows.length }
          const changed =
            base.changed ||
            page.rowCount !== base.report.rowCount ||
            JSON.stringify(page.totals) !== JSON.stringify(base.report.totals)
          return { ...base, rows, next: page.nextCursor, changed }
        })
        setMore('idle')
      },
      () => setMore('failed'),
    )
  }

  return {
    from,
    setFrom,
    to,
    setTo,
    warehouseId,
    setWarehouseId,
    warehouses,
    typed,
    setTyped,
    search,
    setSearch,
    parameters,
    current,
    report,
    more,
    error,
    waiting: answered !== asked,
    generate,
    showMore,
  }
}
