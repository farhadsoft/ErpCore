import type { PeriodChoice } from './period'

/**
 * What a link from the month end page asks a list or a report to open on, instead of its own default. It travels as the window's
 * record, so it has a mark of its own: a record without it is a document's or a shop's id, or a day, as before.
 */
export type ListLink = {
  /** The first and last day of the period; `from` left out is "from the beginning". */
  from?: string
  to?: string
  /** A report as at this day; the payments' "money on orders" tab, on this day. */
  asOf?: string
  held?: string
  /** Drafts only. */
  drafts?: true
  /** The money moved between tills, of the month before this one. */
  lastMonth?: true
}

const MARK = 'list:'

export const listLink = (link: ListLink): string => MARK + JSON.stringify(link)

export function readListLink(recordId: string | undefined): ListLink | undefined {
  return recordId?.startsWith(MARK) ? (JSON.parse(recordId.slice(MARK.length)) as ListLink) : undefined
}

/** The period a link asks a journal for; undefined keeps the journal's own. */
export function linkedPeriod(link: ListLink | undefined): PeriodChoice | undefined {
  return link?.to ? { kind: 'range', from: link.from ?? '', to: link.to } : undefined
}
