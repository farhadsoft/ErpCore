import { apiFetch } from '../auth/apiFetch'
import { failure } from './api'
import type { PaymentMethod } from './payments'

/*
 * Selling at the counter without a named customer (ERPCO-512). A shop is a warehouse that has a retail buyer: a customer card the
 * server owns, whose sales are paid in full at posting.
 */

export type RetailBuyer = {
  id: string
  name: string
  warehouseId: string
  /** False once it is no longer offered to new documents; its old documents keep it. */
  offered: boolean
}

/** The money taken as a retail invoice is posted. */
export type PostPayment = {
  method: PaymentMethod
  /** A decimal string with a dot, never a JSON number. */
  amount: string
  /** `yyyy-MM-dd`; between the invoice's date and the company's today. */
  date: string
}

export async function listRetailBuyers(signal?: AbortSignal): Promise<RetailBuyer[]> {
  const response = await apiFetch('/api/parties/retail-buyers', { signal })
  if (!response.ok) throw await failure(response)
  return (await response.json()) as RetailBuyer[]
}

/** Makes the warehouse a shop, or stops offering its buyer. */
export async function offerRetailBuyer(warehouseId: string, offered: boolean): Promise<void> {
  const response = await apiFetch(`/api/parties/retail-buyers/${encodeURIComponent(warehouseId)}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ offered }),
  })
  if (!response.ok) throw await failure(response)
}

const PREFIXES: Record<string, string> = { AZ: 'Pərakəndə alıcı', UA: 'Роздрібний покупець', PL: 'Klient detaliczny' }

/**
 * The name the server will give a shop's buyer, told to the admin before it exists (RetailBuyerName.cs). It is stored data,
 * in the language of the company's country, so it is not an interface text.
 */
export const retailBuyerName = (country: string, shop: string): string => `${PREFIXES[country] ?? 'Retail buyer'}, ${shop}`

/** The buyer offered for a warehouse, which makes it a shop. */
export const buyerOfShop = (buyers: readonly RetailBuyer[], warehouseId: string): RetailBuyer | undefined =>
  buyers.find((buyer) => buyer.offered && buyer.warehouseId === warehouseId)

export const retailBuyer = (buyers: readonly RetailBuyer[], customerId: string | undefined): RetailBuyer | undefined =>
  buyers.find((buyer) => buyer.id === customerId)

/** A shop's sale to a customer who is not a retail buyer: nothing is taken with the post, so it is a debt (decision 182). */
export const sellsOnCredit = (buyers: readonly RetailBuyer[], warehouseId: string, customerId: string | undefined): boolean =>
  buyerOfShop(buyers, warehouseId) !== undefined && retailBuyer(buyers, customerId) === undefined

/** The shop named in a buyer's name, which the server writes as "<words>, <warehouse>" and renames with the warehouse. */
export const shopOfBuyer = (buyer: RetailBuyer): string => buyer.name.slice(buyer.name.indexOf(', ') + 2)
