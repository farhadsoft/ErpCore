import { cleanup, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ReferencePicker } from './ReferencePicker'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-picker', permissions: ['*'] } }),
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('ReferencePicker refusals (GH #353)', () => {
  it('words a known code in az when the target cannot be read', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () =>
        new Response(JSON.stringify({ title: "No entity is named 'warehouse'.", code: 'metadata.entity_not_found' }), {
          status: 404,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    )

    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <ReferencePicker
          field={{ name: 'warehouse', type: 'reference', label: { en: 'Warehouse' }, reference: 'warehouse' }}
          locale="az"
        />
      </IntlProvider>,
    )

    expect(await screen.findByText('Belə qeyd növü yoxdur.')).toBeTruthy()
  })
})
