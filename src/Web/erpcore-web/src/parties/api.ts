import { apiFetch } from '../auth/apiFetch'
import { jsonRequest, readJson } from '../metadata/api'

export const ADDRESS_KINDS = ['registered', 'delivery', 'billing'] as const
export type AddressKind = (typeof ADDRESS_KINDS)[number]

export interface AddressInput {
  kind: AddressKind
  line1: string
  line2: string | null
  city: string
  postalCode: string
  country: string
  isPrimary: boolean
}

export interface Address extends AddressInput {
  id: string
}

export interface ContactInput {
  name: string
  /** The person's job title, not a permission role. */
  role: string | null
  email: string | null
  phone: string | null
}

export interface Contact extends ContactInput {
  id: string
}

/** The part of a party the record form does not hold. Every write answers with it again. */
export interface PartyDetail {
  isCustomer?: boolean
  isSupplier?: boolean
  addresses: Address[]
  contacts: Contact[]
}

type Child = 'addresses' | 'contacts'

export type PartyRole = 'customer' | 'supplier'

/** The roles and the two lists of a party answer; a list the body does not carry reads as empty. */
async function detail(response: Response): Promise<PartyDetail> {
  const { isCustomer, isSupplier, addresses, contacts } = await readJson<Partial<PartyDetail>>(response)
  return { isCustomer, isSupplier, addresses: addresses ?? [], contacts: contacts ?? [] }
}

/** A customer's or a supplier's record id is its party id. */
export async function getParty(id: string, signal?: AbortSignal): Promise<PartyDetail> {
  return detail(await apiFetch(`/api/parties/${id}`, { signal }))
}

/** Makes a customer a supplier too, or the reverse. It counts a new version of the party. */
export async function grantRole(partyId: string, role: PartyRole): Promise<PartyDetail> {
  return detail(await apiFetch(`/api/parties/${partyId}/roles`, jsonRequest({ role }, 'POST')))
}

/** Adds the row, or replaces the one with `id`. */
export async function saveChild(partyId: string, child: Child, id: string | undefined, input: AddressInput | ContactInput): Promise<PartyDetail> {
  const path = `/api/parties/${partyId}/${child}`
  return detail(await apiFetch(id ? `${path}/${id}` : path, jsonRequest(input, id ? 'PUT' : 'POST')))
}

export async function deleteChild(partyId: string, child: Child, id: string): Promise<PartyDetail> {
  return detail(await apiFetch(`/api/parties/${partyId}/${child}/${id}`, { method: 'DELETE' }))
}
