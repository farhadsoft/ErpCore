import { getUnpostedSales, type UnpostedSales } from './api'
import { useCountRead, type CountRead } from './useCountRead'

export type UnpostedCheck = CountRead<UnpostedSales>

/** The unposted invoices and returns that hold a counted product (decision 148). */
export const useUnpostedCheck = (warehouseId: string, productIds: string[], enabled: boolean): UnpostedCheck =>
  useCountRead(getUnpostedSales, warehouseId, productIds, enabled)
