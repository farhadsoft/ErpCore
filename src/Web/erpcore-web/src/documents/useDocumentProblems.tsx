import { useId, useLayoutEffect, useRef, useState, type ReactNode, type RefObject } from 'react'
import type { IntlShape } from 'react-intl'
import { ProblemBox } from '../components/formValidation'
import { ProblemText } from '../components/ProblemText'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import type { Draft, Missing } from './draft'
import type { HeaderField, Refused, RefusedField } from './refusedAt'

/** A field above or beside the lines that a problem can stand on. */
export type HeaderPlace = 'customer' | 'warehouse' | HeaderField

/** One problem of the document: its line in the box, and where its field is. */
export type DocumentProblem = {
  /** Stays with the problem while others are fixed, and has no space: `aria-describedby` splits at one. */
  id: string
  /** `<field>: <problem>`. */
  text: string
  /** The field, inside the form. */
  selector: string
  /** The tab it stands on, for a form with tabs. */
  tab?: 'products' | 'extra'
  /** A server's sentence that stands under a header field too (GH #822). */
  under?: { field: HeaderPlace; words: string }
}

const HEADER_LABELS: Record<HeaderPlace, MessageKey> = {
  customer: 'form.field.customer',
  warehouse: 'form.field.warehouse',
  date: 'form.field.issueDate',
  saleDate: 'form.field.saleDate',
  exemptionBasis: 'form.field.exemptionBasis',
  priceList: 'form.field.priceList',
}

const LINE_LABELS: Record<RefusedField, MessageKey> = {
  productId: 'form.line.product',
  characteristicId: 'series.label',
  quantity: 'form.line.quantity',
  unitPrice: 'form.line.price',
  discountPercent: 'form.line.discount',
}

const LINE_FIELDS = Object.keys(LINE_LABELS) as RefusedField[]

const GAP_HEADERS = { customer: 'customer', warehouse: 'warehouse', issueDate: 'date', saleDate: 'saleDate' } as const
const GAP_CELLS = { product: 'productId', series: 'characteristicId', quantity: 'quantity', price: 'unitPrice' } as const

/** A gap's id: it survives editing, so it stands on the line's key and not on its number. */
export const gapId = (gap: Missing, draft: Draft) => (gap.line === undefined ? gap.field : `${draft.lines[gap.line - 1].key}:${gap.field}`)

/** The line cells a press found empty, to be marked as the refused ones are. */
export function missingCells(missing: readonly Missing[], draft: Draft): Refused[] {
  return missing.flatMap((gap) => {
    if (gap.line === undefined || !(gap.field in GAP_CELLS)) return []
    return [{ field: GAP_CELLS[gap.field as keyof typeof GAP_CELLS], key: draft.lines[gap.line - 1].key, line: gap.line }]
  })
}

function headerSelector(place: HeaderPlace) {
  return `[data-field="${place}"] :is(input, select)`
}

function cellSelector(key: string, field: RefusedField) {
  // The series stands in the product's cell, under the product.
  return field === 'characteristicId'
    ? `tr[data-line="${key}"] [data-field="productId"] [aria-invalid="true"]`
    : `tr[data-line="${key}"] [data-field="${field}"] :is(input, select)`
}

/**
 * Everything wrong with a document, in the order of the page: what a press found empty and still is, then what the server refused
 * and is not yet changed. `header` is the order of the form's own fields.
 */
export function documentProblems(
  intl: IntlShape,
  draft: Draft,
  missing: readonly Missing[],
  refused: readonly Refused[],
  header: readonly HeaderPlace[],
  /** Gaps the member cannot fill, each said in its own sentence and standing on the first of its lines (GH #841). */
  explained: readonly { text: string; line: number }[] = [],
): DocumentProblem[] {
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const said = (label: string, words: string) => `${label}: ${words}`
  const numberOf = (key: string) => draft.lines.findIndex((line) => line.key === key) + 1
  const found: (DocumentProblem & { rank: number })[] = []

  const atHeader = (place: HeaderPlace, words: string, under: boolean) =>
    found.push({
      id: place,
      text: said(t(HEADER_LABELS[place]), words),
      selector: headerSelector(place),
      tab: place === 'exemptionBasis' ? 'extra' : undefined,
      under: under ? { field: place, words } : undefined,
      // The basis stands on the other tab, after the lines.
      rank: place === 'exemptionBasis' ? Number.MAX_SAFE_INTEGER : header.indexOf(place),
    })
  const atCell = (key: string, field: RefusedField, words: string) => {
    const line = numberOf(key)
    if (line === 0) return
    found.push({
      id: `${key}:${field}`,
      text: said(t('form.required.line', { field: t(LINE_LABELS[field]), line }), words),
      selector: cellSelector(key, field),
      tab: 'products',
      rank: header.length + line * LINE_FIELDS.length + LINE_FIELDS.indexOf(field),
    })
  }

  for (const gap of missing) {
    if (gap.field === 'lines') {
      found.push({
        id: 'lines',
        text: t('validation.summary.noLines'),
        // A phone's sale has no line before its goods: the button that adds them is the place.
        selector: 'tr[data-line] [data-field="productId"] input, .line-add button',
        tab: 'products',
        rank: header.length,
      })
    } else if (gap.line === undefined) {
      atHeader(GAP_HEADERS[gap.field as keyof typeof GAP_HEADERS], t('validation.required'), false)
    } else {
      const line = draft.lines[gap.line - 1]
      const field = GAP_CELLS[gap.field as keyof typeof GAP_CELLS]
      // Decision 174: the line's product is named, where it has one and is not itself what is missing.
      const words =
        field !== 'productId' && line.productLabel
          ? t('lineRefusal.named', { product: line.productLabel, reason: t('validation.required') })
          : t('validation.required')
      atCell(line.key, field, words)
    }
  }

  for (const { text, line } of explained) {
    found.push({
      // A line has one such gap, so no two sentences start at the same line.
      id: `held:${draft.lines[line - 1].key}`,
      text,
      // The price of such a member is read-only: the line's product is what they can change.
      selector: cellSelector(draft.lines[line - 1].key, 'productId'),
      tab: 'products',
      rank: header.length + line * LINE_FIELDS.length + LINE_FIELDS.indexOf('unitPrice'),
    })
  }

  for (const one of refused) {
    if (one.said === undefined) continue
    if ('key' in one) {
      if (!found.some((other) => other.id === `${one.key}:${one.field}`)) atCell(one.key, one.field, one.said)
    } else if (!found.some((other) => other.id === one.field)) {
      atHeader(one.field, one.said, true)
    }
  }

  return found.sort((a, b) => a.rank - b.rank)
}

type Mark = { element: HTMLElement; invalid: boolean; describedBy: string }

function unmark(marks: Mark[]) {
  for (const { element, invalid, describedBy } of marks) {
    if (invalid) element.removeAttribute('aria-invalid')
    const rest = (element.getAttribute('aria-describedby') ?? '').split(' ').filter((id) => id !== '' && id !== describedBy)
    if (rest.length > 0) element.setAttribute('aria-describedby', rest.join(' '))
    else element.removeAttribute('aria-describedby')
  }
}

/**
 * The box of a document (GH #822), which is not one form element: `problems` is worked out on each render, so a line leaves the box
 * as its field is fixed. `press` makes the box new and takes the cursor to the first wrong field; a line of the box takes it to
 * its own, opening the field's tab first.
 */
export function useDocumentProblems(
  form: RefObject<HTMLElement | null>,
  problems: DocumentProblem[],
  { busy, heading, note, tab, onTab }: {
    busy: boolean
    heading: string
    note?: Said
    tab?: 'products' | 'extra'
    onTab?: (tab: 'products' | 'extra') => void
  },
) {
  const base = useId()
  const [round, setRound] = useState(0)
  const [, setAsked] = useState(0)
  const wanted = useRef<{ id: string | null } | null>(null)
  const marks = useRef<Mark[]>([])
  const lineId = (problem: DocumentProblem) => `${base}-line-${problem.id}`
  const underId = (field: HeaderPlace) => `${base}-under-${field}`

  // After every render: a field may have been drawn again, on another tab or with another line.
  useLayoutEffect(() => {
    unmark(marks.current)
    marks.current = []
    problems.forEach((problem) => {
      const element = form.current?.querySelector<HTMLElement>(problem.selector)
      if (!element) return
      const describedBy = problem.under ? underId(problem.under.field) : lineId(problem)
      const invalid = element.getAttribute('aria-invalid') !== 'true'
      if (invalid) element.setAttribute('aria-invalid', 'true')
      const described = element.getAttribute('aria-describedby')
      element.setAttribute('aria-describedby', described ? `${described} ${describedBy}` : describedBy)
      marks.current.push({ element, invalid, describedBy })
    })

    const go = wanted.current
    // A field of a form that waits for an answer takes no focus yet.
    if (!go || busy) return
    const problem = go.id === null ? problems[0] : problems.find((one) => one.id === go.id)
    if (problem?.tab && onTab && problem.tab !== tab) {
      onTab(problem.tab)
      return
    }
    wanted.current = null
    const element = problem && form.current?.querySelector<HTMLElement>(problem.selector)
    element?.focus()
    // In the middle, so that neither a phone's keyboard nor the bar at the bottom lies over the field.
    element?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
  })

  return {
    /** Said at a press that found something wrong. */
    raise() {
      wanted.current = { id: null }
      setRound((count) => count + 1)
    },
    /** The text under a header field, where a server's sentence says more than "required". */
    under(field: HeaderPlace): ReactNode {
      const problem = problems.find((one) => one.under?.field === field)
      return problem?.under ? (
        <span id={underId(field)} className="field-error">
          {problem.under.words}
        </span>
      ) : null
    },
    alert: (problems.length > 0 ? (
      <ProblemBox
        key={round}
        heading={heading}
        items={problems.map((problem) => ({ id: lineId(problem), text: problem.text }))}
        onGo={(id) => {
          wanted.current = { id: problems.find((problem) => lineId(problem) === id)?.id ?? null }
          setAsked((times) => times + 1)
        }}
        note={
          note && (note.next || note.reference) ? (
            <ProblemText said={{ text: '', next: note.next, reference: note.reference }} />
          ) : undefined
        }
      />
    ) : null) as ReactNode,
  }
}
