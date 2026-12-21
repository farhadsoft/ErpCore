import type { RecordPage } from './types'

/**
 * The cursors walked so far: the last entry is the page on screen, and the ones before it are how "previous" gets back without the
 * API having to walk backwards. The first page is the cursor `null`.
 */
export interface Paging {
  cursors: (string | null)[]
}

export function first(): Paging {
  return { cursors: [null] }
}

export function current(paging: Paging): string | null {
  return paging.cursors[paging.cursors.length - 1]
}

/** The page after this one; the same paging when the API says there is nothing more. */
export function next(paging: Paging, nextCursor: string | null): Paging {
  return nextCursor === null
    ? paging
    : { cursors: [...paging.cursors, nextCursor] }
}

/** The page before this one; the first page stays the first page. */
export function prev(paging: Paging): Paging {
  return paging.cursors.length > 1
    ? { cursors: paging.cursors.slice(0, -1) }
    : paging
}

export function canNext(page: RecordPage): boolean {
  return page.nextCursor !== null
}

export function canPrev(paging: Paging): boolean {
  return paging.cursors.length > 1
}
