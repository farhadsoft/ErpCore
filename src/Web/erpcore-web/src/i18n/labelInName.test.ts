import { describe, expect, it } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'

/*
 * WCAG 2.5.3 (GH #931): a button's accessible name holds the words printed on it, unbroken, so that somebody who says what
 * they read can press it. axe checks this on the screens the tests draw, in Azerbaijani; this checks the words themselves in
 * all four languages.
 */
const PRINTED_AND_NAMED = [
  ['members.roles.change', 'members.roles.change.label'],
  ['members.scope.title', 'members.scope.choose.label'],
  ['members.limit.title', 'members.limit.choose.label'],
  ['members.resend', 'members.resend.label'],
  ['members.revoke', 'members.revoke.label'],
  ['members.password.renew', 'members.password.renew.label'],
  ['members.disable', 'members.disable.label'],
  ['retail.admin.create', 'retail.admin.createFor'],
  ['studio.options.remove', 'studio.options.removeNumber'],
  ['studio.editOptions', 'studio.editOptionsOf'],
  ['journal.action.open', 'count.unposted.open'],
  ['parties.edit', 'parties.editNamed'],
  ['parties.delete', 'parties.deleteNamed'],
  ['form.line.delete', 'form.line.remove'],
  ['employee.label', 'employee.folded'],
] as const

const words = (text: string) => ` ${text.toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean).join(' ')} `

describe.each(Object.entries({ az, en, pl, uk }))('%s', (_, messages) => {
  it.each(PRINTED_AND_NAMED)('names the "%s" button with its own words', (printed, named) => {
    expect(words(messages[named])).toContain(words(messages[printed]))
  })
})
