import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

/** The roles every company starts with (`StarterRoles`). Their stored names are English and are what the server is sent. */
const STARTER_ROLES: Record<string, MessageKey> = {
  Admin: 'members.role.admin',
  Accountant: 'members.role.accountant',
  Cashier: 'members.role.cashier',
  'Shop expenses': 'members.role.shopExpenses',
  Sales: 'members.role.sales',
  'Shop manager': 'members.role.shopManager',
  Warehouse: 'members.role.warehouse',
  'Price editor': 'members.role.priceEditor',
}

/** A role as the screen names it: a starter role in the user's language, a role the company made under its own name. */
export function roleName(intl: IntlShape, name: string): string {
  return Object.hasOwn(STARTER_ROLES, name) ? intl.formatMessage(message(STARTER_ROLES[name])) : name
}

/**
 * One line saying what a starter role may do; null for a role the company made, which only its maker can describe. A company made
 * before decision 193 keeps a `Cashier` that writes shop expenses, so its line is chosen by what the role holds.
 */
export function roleHint(intl: IntlShape, { name, permissions }: { name: string; permissions: string[] }): string | null {
  if (name === 'Cashier' && permissions.includes('payments.shop_expense')) {
    return intl.formatMessage(message('members.role.cashier.tillExpensesHint'))
  }
  return Object.hasOwn(STARTER_ROLES, name) ? intl.formatMessage(message(`${STARTER_ROLES[name]}.hint` as MessageKey)) : null
}
