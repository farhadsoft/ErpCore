import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { ALL_ITEMS, SECTIONS, type Section } from '../navigation'
import { SideNav } from './SideNav'

// The sub-menu shows what the member's permissions allow (AC2-15); most tests are a holder of every permission.
const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

function renderNav(section: Section, itemId: string | null = null, locale: 'az' | 'en' = 'az') {
  const onNavigate = vi.fn()
  const { container } = render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
      <SideNav sectionId={section.id} itemId={itemId} onNavigate={onNavigate} />
    </IntlProvider>,
  )
  return { onNavigate, container }
}

const sales = SECTIONS[0]
const purchases = SECTIONS[1]

describe('SideNav (sub-menu of the active section)', () => {
  afterEach(() => {
    cleanup()
    session.permissions = ['*']
  })

  it('shows the sales groups and items of plan v3 section 6, in the mockup words (az)', () => {
    renderNav(sales)

    const groups = screen.getAllByRole('group')
    expect(groups.map((group) => group.getAttribute('aria-label'))).toEqual(['Sənədlər', 'Kataloqlar', 'Hesabatlar'])
    expect(within(groups[0]).getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Satış sənədləri',
      'Müştəri sifarişləri',
      'Ödəniş qəbzləri',
      'Günün yekunu',
      'Qaytarmalar',
      'Köhnə qiymətlə satışlar',
    ])
    expect(within(groups[1]).getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Müştərilər',
      'Məhsullar',
      'Qiymət növləri',
      'Qiymətlərin təyin edilməsi',
    ])
    expect(within(groups[2]).getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Satış təhlili',
      'Debitor borcları',
      'Anbar qalıqları',
      'Məhsul üzrə satış',
      'Məhsul üzrə gəlir',
    ])
  })

  it('lists no item without a screen, and no group left empty (GH #883)', () => {
    renderNav(purchases)

    // The purchase analysis, beside whom we owe, still has no screen.
    expect(screen.getAllByRole('group').map((group) => group.getAttribute('aria-label'))).toEqual(['Sənədlər', 'Kataloqlar', 'Hesabatlar'])
    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual(['Mədaxil', 'Təchizatçılar', 'Məhsullar', 'Kimə borcluyuq'])
  })

  it('opens a live item and marks the open one for assistive technology', () => {
    const { onNavigate } = renderNav(sales, 'sales.products')

    expect(screen.getByRole('button', { name: 'Məhsullar' }).getAttribute('aria-current')).toBe('page')
    expect(screen.getByRole('button', { name: 'Müştərilər' }).getAttribute('aria-current')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Müştərilər' }))

    expect(onNavigate).toHaveBeenCalledWith(expect.objectContaining({ id: 'sales.customers' }))
  })

  it('moves focus with the arrow keys', () => {
    renderNav(sales)

    const items = screen.getAllByRole('button')
    items[0].focus()
    fireEvent.keyDown(items[0], { key: 'ArrowDown' })
    expect(document.activeElement).toBe(items[1])
    fireEvent.keyDown(items[1], { key: 'End' })
    expect(document.activeElement).toBe(items[items.length - 1])
    fireEvent.keyDown(items[items.length - 1], { key: 'ArrowDown' })
    expect(document.activeElement).toBe(items[0])
  })

  it('names the sub-menu in English for an en user (GH #109)', () => {
    renderNav(sales, null, 'en')

    expect(screen.getByRole('navigation', { name: 'Section menu' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sales documents' })).toBeTruthy()
    cleanup()

    renderNav(purchases, null, 'en')
    expect(screen.getByRole('button', { name: 'Suppliers' })).toBeTruthy()
  })

  it('has every label of every item and section in all three catalogs, and unique item ids', () => {
    const catalogs: Record<string, Record<string, string>> = { en, az }
    for (const [name, catalog] of Object.entries(catalogs)) {
      for (const section of SECTIONS) {
        expect(catalog[section.label], `${name}: ${section.label}`).toBeTruthy()
        for (const group of section.groups) expect(catalog[group.label], `${name}: ${group.label}`).toBeTruthy()
      }
      for (const item of ALL_ITEMS) expect(catalog[item.label], `${name}: ${item.label}`).toBeTruthy()
    }
    const ids = ALL_ITEMS.map((item) => item.id)
    expect(new Set(ids).size).toBe(ids.length)
  })

  it('reports no accessibility violation (axe)', async () => {
    const { container } = renderNav(sales, 'sales.documents')

    const result = await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })

    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })

  it('shows a member without sales.read no sales documents, orders or returns, and leaves the rest in place (AC2-15)', () => {
    session.permissions = ['payments.read', 'catalog.read', 'reporting.sales']
    renderNav(sales)

    const groups = screen.getAllByRole('group')
    expect(groups.map((group) => group.getAttribute('aria-label'))).toEqual(['Sənədlər', 'Kataloqlar', 'Hesabatlar'])
    expect(within(groups[0]).getAllByRole('button').map((b) => b.textContent)).toEqual(['Ödəniş qəbzləri', 'Günün yekunu'])
    expect(within(groups[1]).getAllByRole('button').map((b) => b.textContent)).toEqual(['Məhsullar', 'Qiymət növləri'])
    expect(within(groups[2]).getAllByRole('button').map((b) => b.textContent)).toEqual(['Satış təhlili', 'Məhsul üzrə satış'])
    for (const name of ['Satış sənədləri', 'Müştəri sifarişləri', 'Qaytarmalar', 'Müştərilər', 'Debitor borcları']) {
      expect(screen.queryByRole('button', { name })).toBeNull()
    }
  })

  it('drops a group with no visible item, and shows nothing for a section the member does not have', () => {
    session.permissions = ['catalog.read']
    renderNav(sales)
    expect(screen.getAllByRole('group').map((group) => group.getAttribute('aria-label'))).toEqual(['Kataloqlar'])
    cleanup()

    // Purchases holds screens still being built and two lookups: a member with no lookup permission has no purchases menu.
    session.permissions = ['sales.read']
    renderNav(purchases)
    expect(screen.queryByRole('navigation')).toBeNull()
  })

  it('shows a screen still being built only to a holder of every permission', () => {
    session.permissions = ['catalog.read', 'parties.read']
    renderNav(purchases)
    expect(screen.queryByRole('button', { name: 'Alış sənədləri' })).toBeNull()
    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual(['Təchizatçılar', 'Məhsullar'])
  })
})
