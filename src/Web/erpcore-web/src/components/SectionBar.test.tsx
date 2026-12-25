import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { SectionBar } from './SectionBar'

// The menu shows what the member's permissions allow (AC2-15); most tests are a holder of every permission.
const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

function renderBar(sectionId: string | null = 'sales', locale: 'az' | 'en' = 'az') {
  const onPick = vi.fn()
  const onHome = vi.fn()
  const view = render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
      <SectionBar sectionId={sectionId} onPick={onPick} onHome={onHome} />
    </IntlProvider>,
  )
  return { onPick, onHome, ...view }
}

describe('SectionBar', () => {
  afterEach(() => {
    cleanup()
    session.permissions = ['*']
  })

  it('has home and the sections that have a screen, in the design order and words (az)', () => {
    renderBar()

    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Əsas',
      'Satış',
      'Alış',
      'Anbar',
      'Pul vəsaitləri',
      'Hesabatlar',
      'Tənzimləmələr',
    ])
    expect(screen.getByRole('navigation', { name: 'Bölmələr' })).toBeTruthy()
  })

  it('names the sections in English for an en user', () => {
    renderBar('sales', 'en')

    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Home',
      'Sales',
      'Purchases',
      'Warehouse',
      'Cash and bank',
      'Reports',
      'Settings',
    ])
  })

  it('marks the active section, and home on the dashboard', () => {
    const { rerender } = renderBar('purchases')
    expect(screen.getByRole('button', { name: 'Alış' }).getAttribute('aria-current')).toBe('page')
    expect(screen.getByRole('button', { name: 'Satış' }).getAttribute('aria-current')).toBeNull()

    rerender(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <SectionBar sectionId={null} onPick={vi.fn()} onHome={vi.fn()} />
      </IntlProvider>,
    )
    expect(document.querySelector('[aria-current]')?.textContent).toBe('Əsas')
  })

  it('reports the picked section, and moves between sections with the arrow keys', () => {
    const { onPick, onHome } = renderBar()

    fireEvent.click(screen.getByRole('button', { name: 'Anbar' }))
    expect(onPick).toHaveBeenCalledWith(expect.objectContaining({ id: 'warehouse' }))
    fireEvent.click(screen.getByRole('button', { name: 'Əsas' }))
    expect(onHome).toHaveBeenCalledOnce()

    const buttons = screen.getAllByRole('button')
    buttons[0].focus()
    fireEvent.keyDown(buttons[0], { key: 'ArrowRight' })
    expect(document.activeElement).toBe(buttons[1])
    fireEvent.keyDown(buttons[1], { key: 'ArrowLeft' })
    fireEvent.keyDown(buttons[0], { key: 'ArrowLeft' })
    expect(document.activeElement).toBe(buttons[6])
  })

  it('opens a section with Alt+digit, but leaves a character typed with Option to the text field', () => {
    const { onPick } = renderBar()
    const field = document.body.appendChild(document.createElement('input'))

    // German Mac layout: Option+5 types "[". The event must stay uncancelled, or the character never arrives.
    expect(fireEvent.keyDown(field, { altKey: true, code: 'Digit5', key: '[' })).toBe(true)
    expect(onPick).not.toHaveBeenCalled()

    expect(fireEvent.keyDown(field, { altKey: true, code: 'Digit5', key: '5' })).toBe(false)
    expect(fireEvent.keyDown(document.body, { altKey: true, code: 'Digit2', key: '™' })).toBe(false)
    expect(onPick.mock.calls.map(([section]) => section.id)).toEqual(['reports', 'purchases'])
    field.remove()
  })

  it('reports no accessibility violation (axe)', async () => {
    const { container } = renderBar()

    const result = await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })

    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })

  it('shows only the sections a member may use, and Alt+digit follows that list (AC2-15)', () => {
    session.permissions = ['reporting.stock', 'inventory.read']
    const { onPick } = renderBar('warehouse')

    // Satış holds the stock report, Anbar the stock report and the lookups of inventory, Hesabatlar the stock report.
    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual(['Əsas', 'Satış', 'Anbar', 'Hesabatlar'])
    expect(screen.queryByRole('button', { name: 'Alış' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Tənzimləmələr' })).toBeNull()

    fireEvent.keyDown(document.body, { altKey: true, code: 'Digit2', key: '2' })
    expect(onPick.mock.calls.map(([section]) => section.id)).toEqual(['warehouse'])
    expect(fireEvent.keyDown(document.body, { altKey: true, code: 'Digit5', key: '5' })).toBe(true)
  })

  it('has only Home for a member with no permission to see anything', () => {
    session.permissions = []
    renderBar(null)

    expect(screen.getAllByRole('button').map((b) => b.textContent)).toEqual(['Əsas'])
  })
})
