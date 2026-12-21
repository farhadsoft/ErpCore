import { describe, expect, it } from 'vitest'
import { activeReconciliation, type Reconciliation } from './api'

function reconciliation(overrides: Partial<Reconciliation> = {}): Reconciliation {
  return {
    matches: true,
    subLedger: '0.00',
    ledger: '0.00',
    difference: '0.00',
    pendingPostings: 0,
    unresolvedFailures: 0,
    notPostedToLedger: '0.00',
    currency: 'PLN',
    note: null,
    ...overrides,
  }
}

describe('activeReconciliation', () => {
  const sales = reconciliation({ pendingPostings: 1 })
  const stock = reconciliation({ pendingPostings: 2 })
  const receivables = reconciliation({ pendingPostings: 3 })
  const reports = {
    sales: { reconciliation: sales },
    stock: { reconciliation: stock },
    receivables: { reconciliation: receivables },
  }

  it('shows the reconciliation of the active tab, not of whichever report loaded first', () => {
    expect(activeReconciliation('stock', reports)).toBe(stock)
    expect(activeReconciliation('sales', reports)).toBe(sales)
    expect(activeReconciliation('receivables', reports)).toBe(receivables)
  })

  it('says nothing while the active tab has no report, even when the others have one', () => {
    expect(activeReconciliation('receivables', { sales: reports.sales, stock: reports.stock })).toBeNull()
    expect(activeReconciliation('sales', {})).toBeNull()
  })
})
