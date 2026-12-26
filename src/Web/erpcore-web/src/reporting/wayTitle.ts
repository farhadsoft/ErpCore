import type { MessageKey } from '../i18n/locale'
import type { WayDirection } from './api'

/** How a line of goods on the way is named; the message takes the warehouse as {name}. */
export const WAY_TITLE: Record<WayDirection, MessageKey> = {
  to: 'reports.stock.way.to',
  back: 'reports.stock.way.back',
}
