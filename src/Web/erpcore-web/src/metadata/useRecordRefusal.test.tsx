import { renderHook } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { ForbiddenError } from '../auth/apiFetch'
import az from '../locales/az.json'
import { useRecordRefusal } from './useRecordRefusal'

const inAz = ({ children }: { children: ReactNode }) => (
  <IntlProvider locale="az" messages={az}>
    {children}
  </IntlProvider>
)

describe('useRecordRefusal', () => {
  it('words a coded 403 in the app language (GH #356)', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })

    expect(result.current.text(new ForbiddenError("You do not have the permission 'metadata.records.write'.", 'metadata.forbidden'))).toBe(
      az['record.refusal.metadata.forbidden'],
    )
    expect(result.current.text(new ForbiddenError('Company access denied', 'tenancy.membership_inactive'))).toBe(
      az['record.refusal.tenancy.membership_inactive'],
    )
  })

  it('keeps the host’s words for a 403 without a code', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })

    expect(result.current.text(new ForbiddenError('Access denied'))).toBe('Access denied')
  })
})
