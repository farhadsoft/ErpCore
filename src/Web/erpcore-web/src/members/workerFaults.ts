import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { Member, NewWorker, WorkerFault } from './api'
import type { NewLimit } from './newLimit'
import { percentOf } from './percentOf'
import { roleName } from './roleName'

/* The rules of a new worker that the screen can check by itself, so that one correction is enough (decision 174). The server
   checks all of them again, and more. */

/** The one form of a user name: the server folds it the same way (`SignInNames.Fold`). */
export const foldName = (typed: string) => typed.trim().replaceAll('İ', 'i').replaceAll('ı', 'i').toLowerCase()

const ALLOWED = /[a-z0-9._-]/

/** The member who already has this user name in this company; the list holds disabled workers too, whose names stay taken. */
const holderOf = (name: string, members: Member[]) =>
  members.find((member) => member.worker && member.email.split('@')[0] === name)

/** A name like the taken one that is still free: `kassir1` gives `kassir2`, or the next after it. */
function freeName(name: string, members: Member[]): string {
  const [, stem, digits] = /^(.*?)(\d*)$/.exec(name)!
  let n = digits === '' ? 1 : Number(digits)
  let candidate: string
  do candidate = `${stem}${++n}`
  while (holderOf(candidate, members))
  return candidate
}

/** `limit` is null when the ticked roles cannot sell, so no lowest price is asked. */
export function workerFaults(worker: NewWorker, members: Member[], limit: NewLimit | null = null): WorkerFault[] {
  const faults: WorkerFault[] = []
  if (worker.personName.trim() === '') faults.push({ field: 'personName', code: 'identity.person_name_empty' })
  const name = foldName(worker.userName)
  const wrong = [...new Set(name)].filter((character) => !ALLOWED.test(character))
  if (wrong.length > 0) faults.push({ field: 'userName', code: 'identity.user_name_character', value: wrong.join(', ') })
  if (name.length < 3 || name.length > 32) faults.push({ field: 'userName', code: 'identity.user_name_length' })
  else if (holderOf(name, members)) faults.push({ field: 'userName', code: 'identity.user_name_taken', value: name })
  if (worker.roles.length === 0) faults.push({ field: 'roles', code: 'identity.roles_empty' })
  if (worker.restrictLocations && !worker.warehouseIds?.length) faults.push({ field: 'warehouseIds', code: 'warehouse_none' })
  if (limit && limit.mode === null) faults.push({ field: 'sellingLimit', code: 'limit_none' })
  if (limit?.mode === 'limit') {
    if (limit.list === '') faults.push({ field: 'priceListId', code: 'price_list_none' })
    if (percentOf(limit.discount) === null) faults.push({ field: 'maxDiscountPercent', code: 'identity.max_discount_invalid' })
  }
  return faults
}

const WORDS: Partial<Record<string, MessageKey>> = {
  'identity.person_name_empty': 'members.worker.fault.personNameEmpty',
  'identity.person_name_length': 'members.worker.fault.personNameLength',
  'identity.person_name_characters': 'members.worker.fault.personNameCharacters',
  'identity.user_name_character': 'members.worker.fault.userNameCharacter',
  'identity.user_name_length': 'members.worker.fault.userNameLength',
  'identity.user_name_taken': 'members.worker.fault.userNameTaken',
  'identity.roles_empty': 'members.worker.fault.rolesEmpty',
  'identity.role_not_found': 'members.worker.fault.roleNotFound',
  'identity.role_needs_email': 'members.worker.fault.roleNeedsEmail',
  'identity.cannot_grant_unheld_permission': 'members.worker.fault.cannotGrant',
  'identity.warehouse_not_found': 'members.worker.fault.warehouseGone',
  warehouse_none: 'members.worker.fault.warehouseNone',
  limit_none: 'members.worker.fault.limitNone',
  price_list_none: 'members.worker.fault.priceListNone',
  'identity.max_discount_invalid': 'members.worker.fault.discount',
  'identity.price_list_not_found': 'members.worker.fault.priceListGone',
  'identity.worker_daily_limit': 'members.worker.fault.dailyLimit',
  'identity.worker_limit': 'members.worker.fault.limit',
}

/** One fault in the user's language, naming the field and what to do; an unknown code shows the server's sentence. */
export function faultText(intl: IntlShape, fault: WorkerFault, members: Member[], sent: string[]): string {
  const value = fault.value ?? ''
  // The server says the taken name; who holds it and a free one are known here.
  if (fault.code === 'identity.user_name_taken') {
    const person = holderOf(value, members)?.worker?.personName
    const values = { name: value, other: freeName(value, members) }
    return person
      ? intl.formatMessage(message('members.worker.fault.userNameTakenBy'), { ...values, person })
      : intl.formatMessage(message('members.worker.fault.userNameTaken'), values)
  }

  const all = value.split(', ')
  // A space between quote marks reads as nothing, so it is named in words.
  const space = fault.code === 'identity.user_name_character' && all.some((character) => /^\s$/.test(character))
  const characters = all
    .filter((character) => !/^\s$/.test(character))
    .map((character) => intl.formatMessage(message('members.worker.quoted'), { text: character }))
    .join(', ')
  if (space)
    return characters === ''
      ? intl.formatMessage(message('members.worker.fault.userNameSpace'))
      : intl.formatMessage(message('members.worker.fault.userNameSpaceAnd'), { characters })

  const key = Object.hasOwn(WORDS, fault.code) ? WORDS[fault.code] : undefined
  if (!key) return fault.message ?? fault.code
  return intl.formatMessage(message(key), {
    characters,
    role: roleName(intl, value),
    // The server does not say which role: these are the ones that were sent (decision 174).
    roles: sent.map((name) => roleName(intl, name)).join(', '),
  })
}
