import type { LimitInput } from './api'
import { percentOf } from './percentOf'

/** The price limit on the new worker's form. Nothing is chosen until the administrator chooses (decision 193). */
export type NewLimit = {
  mode: 'limit' | 'none' | null
  /** Empty until chosen; `default` is the company's default list, whichever that is; else the id of a list. */
  list: string
  discount: string
}

export const NO_CHOICE: NewLimit = { mode: null, list: '', discount: '' }

/** What the choice sends: nothing for "no limit", and a percent that is not one as typed, for the check that names it. */
export const limitSent = (limit: NewLimit): LimitInput | undefined =>
  limit.mode === 'limit'
    ? { priceListId: limit.list === 'default' ? null : limit.list, maxDiscountPercent: percentOf(limit.discount) ?? limit.discount }
    : undefined
