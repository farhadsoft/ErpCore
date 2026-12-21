import { describe, expect, it } from 'vitest'
import type { SessionUser } from '../auth/session'
import { menuOf, visibleNavigation } from '../navigation'
import { mostUsed, pinnedWith } from './mostUsed'

/* Home's list follows the member's menu (AC2-15, GH #626): hidden entries are ignored, never deleted. */

const itemsOf = (...permissions: string[]) =>
  menuOf(visibleNavigation({ userId: 'u', email: 'a@example.com', tenantId: 't', permissions } satisfies SessionUser)).items

describe('most used', () => {
  it('leaves out an item the member may not see, counted or pinned', () => {
    const opens = { 'sales.documents': 9, 'sales.customers': 2 }

    expect(mostUsed({ opens, pinned: null }, itemsOf('*'))).toEqual(['sales.documents', 'sales.customers'])
    expect(mostUsed({ opens, pinned: null }, itemsOf('parties.read'))).toEqual(['sales.customers'])
    expect(mostUsed({ opens, pinned: ['sales.documents', 'sales.customers'] }, itemsOf('parties.read'))).toEqual(['sales.customers'])
  })

  it('keeps the hidden entries when the member changes their own list', () => {
    const usage = { opens: {}, pinned: ['sales.documents', 'sales.customers'] }

    expect(pinnedWith([], usage, itemsOf('parties.read'))).toEqual(['sales.documents'])
    expect(pinnedWith(['sales.customers'], usage, itemsOf('parties.read'))).toEqual(['sales.customers', 'sales.documents'])
  })
})
