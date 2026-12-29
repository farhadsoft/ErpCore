import type { WarehouseName } from '../sales/api'
import type { Role, Scope } from './api'
import { offered } from './ScopeFields'

/**
 * What the warehouse choice of a new user starts at. Whoever handles a till's money and pays none of the company's starts at the
 * chosen warehouses, with the company's only one already ticked: some ticked role may take money or write a shop expense, and none
 * holds `payments.out` or everything (decision 193). Every other case starts at all of them.
 */
export const startingScope = (picked: string[], roles: Role[], warehouses: WarehouseName[] | null): Scope => {
  const listed = offered(warehouses ?? [], [])
  const held = roles.filter((role) => picked.includes(role.name)).flatMap((role) => role.permissions)
  const till = (held.includes('payments.write') || held.includes('payments.shop_expense')) && !held.includes('payments.out') && !held.includes('*') && listed.length > 0
  return { restrictLocations: till, warehouseIds: till && listed.length === 1 ? [listed[0].id] : [] }
}
