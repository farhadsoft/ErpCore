import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import type { PeriodRange } from '../journal/period'
import { readProblem } from '../metadata/api'

/* What the company spends (`/api/payments`). An expense is never changed or deleted: a wrong one gets a second, opposite row. */

/** An expense is paid from a till or from the bank; the company has no card of its own here. */
export type ExpenseMethod = 'cash' | 'bank'

export type Expense = {
  id: string
  number: string
  date: string
  /** The article's code, and the name a company's own article had that day; null for the five the screen translates. */
  category: string
  categoryName: string | null
  method: ExpenseMethod
  /** An undo carries a minus. */
  amount: string
  currency: string
  warehouseId: string | null
  warehouseName: string | null
  comment: string | null
  reversesId: string | null
  reversedById: string | null
  reason: string | null
  /** Whether the accounting entry is made. */
  books: 'posted' | 'pending' | 'failed'
  createdBy: string | null
}

/** The endpoint has no paging; the totals are the server's, over every row of the answer. */
export type ExpenseList = {
  rows: Expense[]
  totals: { category: string; categoryName: string | null; amount: string }[]
  total: string
  currency: string
}

/** What an expense can be for, as the window offers it. */
export type ArticleChoice = { code: string; name: string | null }

export type Article = ArticleChoice & { id: string; builtIn: boolean; active: boolean; forShops: boolean }

export type ExpenseFilter = { warehouseId: string; category: string; method: ExpenseMethod | '' }

export const listExpenses = (range: PeriodRange, filter: ExpenseFilter, signal: AbortSignal) =>
  getJson<ExpenseList>(withQuery('/api/payments/expenses', { ...range, ...filter }), signal)

/** Today's cash expenses of the member's own shop. */
export const listShopExpenses = (signal: AbortSignal) => getJson<ExpenseList>('/api/payments/shop-expenses', signal)

export const listArticles = async (signal?: AbortSignal) =>
  (await getJson<{ rows: Article[] }>('/api/payments/expense-articles', signal)).rows

export const listShopArticles = async (signal?: AbortSignal) =>
  (await getJson<{ rows: ArticleChoice[] }>('/api/payments/shop-expenses/articles', signal)).rows

async function send<T>(method: 'POST' | 'PUT', url: string, body: unknown, idempotencyKey?: string): Promise<T> {
  const response = await apiFetch(url, {
    method,
    headers: { 'Content-Type': 'application/json', ...(idempotencyKey && { 'Idempotency-Key': idempotencyKey }) },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as T
}

export type ExpenseInput = {
  category: string
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  /** The shop whose till paid. */
  warehouseId?: string
  comment?: string
}

export const createExpense = (input: ExpenseInput & { date: string; method: ExpenseMethod }, idempotencyKey: string) =>
  send<Expense>('POST', '/api/payments/expenses', input, idempotencyKey)

/** Paid now, in cash, from the member's own shop: the server sets the date and the method itself. */
export const createShopExpense = (input: ExpenseInput, idempotencyKey: string) =>
  send<Expense>('POST', '/api/payments/shop-expenses', input, idempotencyKey)

/** Adds the opposite row and answers it. */
export const reverseExpense = (id: string, input: { date: string; reason: string }, idempotencyKey: string) =>
  send<Expense>('POST', `/api/payments/expenses/${encodeURIComponent(id)}/reverse`, input, idempotencyKey)

/** A new article when `id` is null. One of the five keeps its name, so its change carries none. */
export const saveArticle = (id: string | null, input: { name?: string; active: boolean; forShops: boolean }) =>
  id === null
    ? send<Article>('POST', '/api/payments/expense-articles', { name: input.name, forShops: input.forShops })
    : send<Article>('PUT', `/api/payments/expense-articles/${encodeURIComponent(id)}`, input)
