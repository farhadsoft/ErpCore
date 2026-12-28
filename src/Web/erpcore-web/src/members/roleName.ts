import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

/** The roles every company starts with (`StarterRoles`). Their stored names are English and are what the server is sent. */
const STARTER_ROLES: Record<string, MessageKey> = {
  Admin: 'members.role.admin',
  Accountant: 'members.role.accountant',
  Cashier: 'members.role.cashier',
  Sales: 'members.role.sales',
  'Shop manager': 'members.role.shopManager',
  Warehouse: 'members.role.warehouse',
}

/** A role as the screen names it: a starter role in the user's language, a role the company made under its own name. */
export function roleName(intl: IntlShape, name: string): string {
  return Object.hasOwn(STARTER_ROLES, name) ? intl.formatMessage(message(STARTER_ROLES[name])) : name
}

/** One line saying what a starter role may do; null for a role the company made, which only its maker can describe. */
export function roleHint(intl: IntlShape, name: string): string | null {
  return Object.hasOwn(STARTER_ROLES, name) ? intl.formatMessage(message(`${STARTER_ROLES[name]}.hint` as MessageKey)) : null
}
