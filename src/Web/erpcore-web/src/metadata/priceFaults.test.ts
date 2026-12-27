import { describe, expect, it } from 'vitest'
import { priceFaultsOf } from './api'

const fault = {
  kind: 'already_set',
  message: 'English text',
  row: 3,
  productId: 'p-1',
  productCode: 'M-1',
  productName: 'Süd',
  priceListId: 'retail',
  priceListName: 'Satış',
  date: '2026-12-24',
  price: '12',
  setPrice: '9.5',
  documentId: null,
  documentNumber: null,
  fix: 'line',
}

describe('the faults of a price refusal', () => {
  it('are read with the facts that were sent, and without those that were not', () => {
    expect(priceFaultsOf({ faults: [fault] })).toEqual([
      {
        kind: 'already_set',
        row: 3,
        productCode: 'M-1',
        productName: 'Süd',
        priceListId: 'retail',
        priceListName: 'Satış',
        date: '2026-12-24',
        price: '12',
        setPrice: '9.5',
        fix: 'line',
      },
    ])
  })

  it('are none when one of them cannot be worded, so the plain refusal is shown', () => {
    expect(priceFaultsOf({ faults: [fault, { ...fault, kind: 'something_new' }] })).toBeUndefined()
    expect(priceFaultsOf({ faults: [{ ...fault, setPrice: null }] })).toBeUndefined()
    expect(priceFaultsOf({ faults: [] })).toBeUndefined()
    expect(priceFaultsOf({})).toBeUndefined()
  })
})
