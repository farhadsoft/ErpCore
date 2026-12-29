import type { IntlShape } from 'react-intl'
import { apiFetch } from '../auth/apiFetch'
import { message } from '../i18n/locale'
import { jsonRequest, readJson } from '../metadata/api'

/* Who else carries an article, and the company's switch that refuses it (decision 188). */

export type ArticleHolder = { id: string; code: string; name: string; markedForDeletion: boolean }
/** `products` is the first few of `total`. */
export type SameArticle = { uniqueArticle: boolean; total: number; products: ArticleHolder[] }
export type DoubleArticle = { article: string; total: number; products: ArticleHolder[] }
export type ArticleSettings = { uniqueArticle: boolean }

export async function findSameArticle(article: string, except?: string, signal?: AbortSignal): Promise<SameArticle> {
  const params = new URLSearchParams({ article })
  if (except) params.set('except', except)
  return readJson<SameArticle>(await apiFetch(`/api/catalog/products/same-article?${params.toString()}`, { signal }))
}

export async function getArticleSettings(signal?: AbortSignal): Promise<ArticleSettings> {
  return readJson<ArticleSettings>(await apiFetch('/api/catalog/settings/article', { signal }))
}

export async function saveArticleSettings(settings: ArticleSettings): Promise<ArticleSettings> {
  return readJson<ArticleSettings>(await apiFetch('/api/catalog/settings/article', jsonRequest(settings, 'PUT')))
}

/** "KOD, Name", said to be marked for deletion where it is. */
export function holderName(intl: IntlShape, { code, name, markedForDeletion }: ArticleHolder): string {
  const product = `${code}, ${name}`
  return markedForDeletion ? intl.formatMessage(message('product.article.marked'), { product }) : product
}

/** The products named in one sentence, and how many more there are. */
export function holderList(intl: IntlShape, products: ArticleHolder[], total: number): string {
  const named = products.map((product) => holderName(intl, product))
  if (total > products.length) named.push(intl.formatMessage(message('product.article.more'), { count: total - products.length }))
  return named.join('; ')
}
