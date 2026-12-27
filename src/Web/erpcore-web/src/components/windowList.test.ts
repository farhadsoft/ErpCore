import { createIntl } from 'react-intl'
import { describe, expect, it } from 'vitest'
import az from '../locales/az.json'
import { menuOf, visibleNavigation } from '../navigation'
import type { SessionUser } from '../auth/session'
import { documentNames } from './windowNames'
import {
  afterClosing,
  documentWindow,
  freeSerial,
  visibleWindows,
  windowKey,
  withWindow,
  type DocumentWindow,
  type OpenWindow,
} from './windows'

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

const invoice = (patch: Partial<DocumentWindow> = {}): DocumentWindow => ({
  type: 'invoice',
  opening: { type: 'invoice', id: null },
  id: null,
  opener: null,
  serial: 1,
  name: {},
  ...patch,
})
const screenWindow: OpenWindow = { key: 'sales:::', sectionId: 'sales', itemId: 'sales.documents' }
const other: OpenWindow = { key: 'records:customer::', sectionId: 'sales', itemId: 'sales.customers' }
const opened = (key: string, patch: Partial<DocumentWindow> = {}): OpenWindow => ({
  key,
  sectionId: 'sales',
  itemId: 'sales.documents',
  document: invoice(patch),
})

describe('the window of a document (decision 175)', () => {
  it('is found by its type and stored id, never by another type', () => {
    const all = [screenWindow, opened('document:1', { id: 'i-1' })]

    expect(documentWindow(all, 'invoice', 'i-1')?.key).toBe('document:1')
    expect(documentWindow(all, 'order', 'i-1')).toBeUndefined()
    expect(documentWindow(all, 'invoice', 'i-2')).toBeUndefined()
  })

  it('numbers a new document with the smallest number no open new one holds', () => {
    expect(freeSerial([], 'invoice')).toBe(1)
    expect(freeSerial([opened('document:1'), opened('document:2', { serial: 2 })], 'invoice')).toBe(3)
    expect(freeSerial([opened('document:2', { serial: 2 })], 'invoice')).toBe(1)
    // A saved one has its number as title, so it holds none.
    expect(freeSerial([opened('document:1', { id: 'i-1' })], 'invoice')).toBe(1)
  })

  it('closes to the window it was opened from, else to the one before it, else to Home', () => {
    const second = opened('document:2', { opener: screenWindow.key })

    expect(afterClosing([screenWindow, other, second], second)).toBe(screenWindow)
    expect(afterClosing([other, second], second)).toBe(other)
    expect(afterClosing([other, opened('document:3', { opener: null })], opened('document:3', { opener: null }))).toBeUndefined()
    expect(afterClosing([screenWindow, other], other)).toBe(screenWindow)
    expect(afterClosing([screenWindow], screenWindow)).toBeUndefined()
  })

  it('goes by its number, and until it has one by who it is with', () => {
    const intl = createIntl({ locale: 'az', messages: az })

    expect(documentNames(intl, invoice({ id: 'i-1', name: { number: 'SF/2026/0012', party: 'Abşeron Ticarət MMC' } }))).toEqual({
      title: 'SF/2026/0012',
      tooltip: 'Satış qaiməsi SF/2026/0012',
      detail: 'Satış qaiməsi · Abşeron Ticarət MMC',
    })
    expect(documentNames(intl, invoice({ id: 'i-1', name: { party: 'Şirvan Metal MMC' } }))).toEqual({
      title: 'Qaimə: Şirvan Metal MMC',
      tooltip: 'Qaimə: Şirvan Metal MMC',
      detail: 'Satış qaiməsi, qaralama',
    })
    expect(documentNames(intl, invoice({ serial: 2, name: { date: '26.12.2026' } }))).toEqual({
      title: 'Yeni qaimə 2',
      tooltip: 'Yeni qaimə 2',
      detail: 'Satış qaiməsi · 26.12.2026',
    })
  })
})
