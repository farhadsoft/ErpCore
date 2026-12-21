import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../../locales/az.json'
import { ProblemError } from '../../metadata/api'
import { EmptyState, LoadError, NoPermission, Skeleton } from '.'

const show = (node: ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az}>
      {node}
    </IntlProvider>,
  )

afterEach(cleanup)

describe('shared states (ERPCO-333)', () => {
  it('offers a retry after a failed read, with the code and time and nothing from the server', () => {
    const retry = vi.fn()
    show(<LoadError text="Siyahı yüklənmədi" cause={new ProblemError(500, 'boom', 'db.timeout', {})} onRetry={retry} />)

    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))

    expect(retry).toHaveBeenCalledOnce()
    const details = document.querySelector('.state-details')!.textContent
    expect(details).toContain('db.timeout')
    expect(details).not.toContain('boom')
  })

  it('names a request that got no answer as a network failure', () => {
    show(<LoadError text="x" cause={new TypeError('Failed to fetch')} />)

    expect(document.querySelector('.state-details')!.textContent).toContain('NETWORK')
    expect(document.body.textContent).not.toContain('Failed to fetch')
  })

  it('says there is no permission, with no retry unless one is given', () => {
    show(<NoPermission text="İcazə yoxdur." />)

    expect(screen.getByRole('alert').textContent).toBe('İcazə yoxdur.')
    expect(screen.getByText(az['state.forbidden.title'])).toBeTruthy()
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('tells a screen reader that rows are on their way', () => {
    show(<Skeleton />)

    expect(screen.getByRole('status').textContent).toBe(az['sales.list.loading'])
  })

  it('shows what an empty list means and what to do about it', () => {
    show(
      <EmptyState title="Sənəd yoxdur" hint="İlkini yaradın">
        <button type="button">Yarat</button>
      </EmptyState>,
    )

    expect(screen.getByText('İlkini yaradın')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Yarat' })).toBeTruthy()
  })
})
