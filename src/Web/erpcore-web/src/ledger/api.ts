import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import { jsonRequest, readJson } from '../metadata/api'

/** `GET /api/ledger/trial-balance` as it answers (permission `ledger.read`); amounts stay the decimal strings the server sent. */
export type TrialBalanceRow = {
  code: string
  name: string
  /** The period's turnover. */
  debit: string
  credit: string
  balance: string
  /** Debit positive. */
  openingBalance: string
  closingBalance: string
}

export type TrialBalance = {
  /** One row per account with a journal line in the period or a balance carried into it, ordered by code. */
  rows: TrialBalanceRow[]
  totalDebit: string
  totalCredit: string
  totalOpeningDebit: string
  totalOpeningCredit: string
  totalClosingDebit: string
  totalClosingCredit: string
  /** Documents whose posting to the journal failed and is still open: the figures do not include them. */
  unresolvedPostingFailures: number
  currency: string
}

export function getTrialBalance(range: PeriodRange, signal: AbortSignal): Promise<TrialBalance> {
  return getJson<TrialBalance>(withQuery('/api/ledger/trial-balance', range), signal)
}

export const ACCOUNT_TYPES = ['asset', 'liability', 'equity', 'revenue', 'expense'] as const

export type AccountType = (typeof ACCOUNT_TYPES)[number]

/** An account of the chart, as `/api/ledger/accounts` answers. Reading needs `ledger.read`, changing `ledger.manage`. */
export type Account = {
  id: string
  code: string
  name: string
  type: AccountType
  parentCode: string | null
  isActive: boolean
}

/** The whole chart, ordered by code. */
export function listAccounts(signal: AbortSignal): Promise<Account[]> {
  return getJson<Account[]>('/api/ledger/accounts', signal)
}

export async function createAccount(body: Pick<Account, 'code' | 'name' | 'type' | 'parentCode'>): Promise<Account> {
  return readJson<Account>(await apiFetch('/api/ledger/accounts', jsonRequest(body, 'POST')))
}

/** The code is the account's identity and never changes. */
export async function updateAccount(code: string, body: Pick<Account, 'name' | 'isActive'>): Promise<Account> {
  return readJson<Account>(await apiFetch(`/api/ledger/accounts/${encodeURIComponent(code)}`, jsonRequest(body, 'PUT')))
}

/** How many lines the account card asks for at a time. */
export const CARD_PAGE = 100

/** A line of an account card. `balance` is debit positive and runs from the period's opening balance. */
export type CardRow = { entryId: string; date: string; description: string; debit: string; credit: string; balance: string }

/** One page of a card: everything but `rows` and `offset` is of the whole period. `balance` is the closing balance. */
export type AccountCardReport = {
  code: string
  name: string
  currency: string
  openingBalance: string
  totalDebit: string
  totalCredit: string
  balance: string
  lineCount: number
  offset: number
  unresolvedPostingFailures: number
  rows: CardRow[]
}

export function getAccountCard(code: string, range: PeriodRange, offset: number, signal: AbortSignal): Promise<AccountCardReport> {
  return getJson<AccountCardReport>(
    withQuery(`/api/ledger/accounts/${encodeURIComponent(code)}/entries`, { ...range, offset: offset || null, limit: CARD_PAGE }),
    signal,
  )
}

export type JournalEntry = {
  id: string
  date: string
  description: string
  sourceType: string
  reversesEntryId: string | null
  currency: string
  totalDebit: string
  totalCredit: string
  lines: { lineNo: number; accountCode: string; accountName: string; debit: string; credit: string }[]
}

export function getEntry(id: string, signal: AbortSignal): Promise<JournalEntry> {
  return getJson<JournalEntry>(`/api/ledger/entries/${encodeURIComponent(id)}`, signal)
}

export type PostingFailure = {
  id: string
  sourceType: string
  sourceEventId: string
  errorCode: string
  errorMessage: string
  occurredAt: string
  resolvedAt: string | null
}

export function listPostingFailures(unresolved: boolean, signal: AbortSignal): Promise<PostingFailure[]> {
  return getJson<PostingFailure[]>(`/api/ledger/posting-failures?unresolved=${unresolved}`, signal)
}

/** Documents that should be in the journal and are not, refused ones left out. `total` counts all, `documents` has the oldest 200. */
export type Unposted = {
  total: number
  documents: { sourceType: string; sourceEventId: string; number: string | null; recordedAt: string }[]
}

export function listUnposted(signal: AbortSignal): Promise<Unposted> {
  return getJson<Unposted>('/api/ledger/unposted', signal)
}

/** `failed` ones stay open; `total` is both. */
export type RetryAllResult = { total: number; posted: number; failed: number }

/** Posts every open failure of the company again, not only the ones on screen. Needs `ledger.manage`; calling it twice books nothing twice. */
export async function retryPostingFailures(): Promise<RetryAllResult> {
  return readJson<RetryAllResult>(await apiFetch('/api/ledger/posting-failures/retry', { method: 'POST' }))
}
