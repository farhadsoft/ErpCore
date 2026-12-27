/*
 * The series of a product (plan 58 part B; the API calls them characteristics). A product is kept by series when it carries the
 * mark and the company's switch is on; only then does a line of a document name one.
 */
import { getJson } from '../journal/api'
import { jsonRequest, readJson } from '../metadata/api'
import { apiFetch } from '../auth/apiFetch'
import type { StockPart } from './parts'

export type Series = { id: string; value: string; isActive: boolean; version: number }

export type Tracking = { isTracked: boolean; isSwitchedOn: boolean }

/** A quantity of one series in one warehouse; a decimal string. */
export type SeriesQuantity = { productId: string; warehouseId: string; characteristicId: string; quantity: string }

/** `parts` come with a row that holds stock of a series or in a state other than New. */
export type TotalQuantity = { productId: string; warehouseId: string; quantity: string; parts?: readonly StockPart[] | null }

/** The stock reads take 100 products a request. */
const PAGE = 100

const product = (productId: string) => `/api/catalog/products/${encodeURIComponent(productId)}`

export const getTracking = (productId: string, signal?: AbortSignal) =>
  getJson<Tracking>(`${product(productId)}/characteristic-tracking`, signal)

export const listSeries = (productId: string, signal?: AbortSignal) =>
  getJson<Series[]>(`${product(productId)}/characteristics`, signal)

async function ofProducts<T>(path: string, productIds: readonly string[], signal?: AbortSignal): Promise<T[]> {
  const pages: Promise<T[]>[] = []
  for (let from = 0; from < productIds.length; from += PAGE) {
    const query = new URLSearchParams(productIds.slice(from, from + PAGE).map((id) => ['productId', id]))
    pages.push(getJson<T[]>(`${path}?${query.toString()}`, signal))
  }
  return (await Promise.all(pages)).flat()
}

/** Only what is not zero, and only the warehouses the member works in. */
export const seriesStock = (productIds: readonly string[], signal?: AbortSignal) =>
  ofProducts<SeriesQuantity>('/api/inventory/stock/characteristics', productIds, signal)

/** Only what is not zero, in every warehouse of the company. */
export const totalStock = (productIds: readonly string[], signal?: AbortSignal) =>
  ofProducts<TotalQuantity>('/api/inventory/stock', productIds, signal)

/** Whether the company keeps goods in states of its own besides New: the series quantities count New only. */
export async function hasStockStates(signal?: AbortSignal): Promise<boolean> {
  const states = await getJson<{ isNew: boolean }[]>('/api/inventory/states', signal)
  return states.some((state) => !state.isNew)
}

export async function addSeries(productId: string, value: string): Promise<Series> {
  return readJson<Series>(await apiFetch(`${product(productId)}/characteristics`, jsonRequest({ value }, 'POST')))
}

export async function saveSeries(productId: string, series: Series): Promise<Series> {
  return readJson<Series>(
    await apiFetch(
      `${product(productId)}/characteristics/${encodeURIComponent(series.id)}`,
      jsonRequest({ value: series.value, isActive: series.isActive, version: series.version }, 'PUT'),
    ),
  )
}

export async function setTracking(productId: string, isTracked: boolean): Promise<Tracking> {
  return readJson<Tracking>(await apiFetch(`${product(productId)}/characteristic-tracking`, jsonRequest({ isTracked }, 'PUT')))
}
