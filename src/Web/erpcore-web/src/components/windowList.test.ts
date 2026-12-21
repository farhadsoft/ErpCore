import { describe, expect, it } from 'vitest'
import { menuOf, visibleNavigation } from '../navigation'
import type { SessionUser } from '../auth/session'
import { visibleWindows, windowKey, withWindow, type OpenWindow } from './windows'

/* The open-windows list follows the member's menu (AC2-15, GH #626): an item the member may not see has no window. */

const itemsOf = (...permissions: string[]) =>
  menuOf(visibleNavigation({ userId: 'u', email: 'a@example.com', tenantId: 't', permissions } satisfies SessionUser)).items

describe('the open-windows list', () => {
  it('names no window for an item outside the member\'s menu', () => {
    expect(windowKey(itemsOf('*'), 'sales.documents')).toBe('sales:::')
    expect(windowKey(itemsOf('catalog.read'), 'sales.documents')).toBeUndefined()
  })

  it('opens no window for an item the member may not see', () => {
    expect(withWindow([], itemsOf('catalog.read'), 'sales', 'sales.documents')).toEqual([])
    expect(withWindow([], itemsOf('sales.read'), 'sales', 'sales.documents')).toHaveLength(1)
  })

  it('ignores the window of a hidden item without dropping it from the list', () => {
    const documents: OpenWindow = { key: 'sales:::', sectionId: 'sales', itemId: 'sales.documents' }
    const customers: OpenWindow = { key: 'records:customer::', sectionId: 'sales', itemId: 'sales.customers' }
    const all = [documents, customers]

    expect(visibleWindows(all, itemsOf('parties.read'))).toEqual([customers])
    expect(visibleWindows(all, itemsOf('*'))).toEqual(all)
    expect(all).toEqual([documents, customers])
  })
})
