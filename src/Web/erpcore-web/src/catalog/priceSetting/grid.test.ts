import { describe, expect, it } from 'vitest'
import {
  addProducts,
  applyPercent,
  cellKey,
  copyPrices,
  emptyRow,
  inputOf,
  percentCells,
  pinFaults,
  rowFaults,
  withList,
  withoutCells,
  writesAPrice,
  type PriceRow,
} from './grid'

const row = (key: string, productId: string, cells: Record<string, string> = {}): PriceRow => ({
  key,
  productId,
  name: productId,
  unit: 'PCS',
  cells,
})

const product = (productId: string, fromPrice?: string) => ({
  productId,
  code: productId,
  name: productId,
  unitCode: 'PCS',
  fromPrice,
  prices: [],
})

const keys = () => {
  let last = 0
  return () => `new-${++last}`
}

describe('the table of a price setting document (GH #775)', () => {
  it('adds only the products that have no row, drops blank rows and keeps what was typed', () => {
    const rows = addProducts([row('a', 'p-1', { retail: '5' }), emptyRow('b')], [product('p-1'), product('p-2')], keys())

    expect(rows.map((r) => [r.productId, r.cells])).toEqual([
      ['p-1', { retail: '5' }],
      ['p-2', {}],
    ])
  })

  it('copies a price into the column, keeping a typed one only when asked, and adds no product without a source price', () => {
    const rows = [row('a', 'p-1', { retail: '5' }), row('b', 'p-2')]
    const found = [product('p-1', '7'), product('p-2', '8'), product('p-3', '9'), product('p-4')]

    expect(copyPrices(rows, found, 'retail', true, keys()).map((r) => r.cells.retail)).toEqual(['5', '8', '9'])
    expect(copyPrices(rows, found, 'retail', false, keys()).map((r) => r.cells.retail)).toEqual(['7', '8', '9'])
  })

  it('changes the typed price, else the current one, and leaves a cell with neither alone', () => {
    const rows = [row('a', 'p-1', { retail: '10' }), row('b', 'p-2'), row('c', 'p-3')]
    const current = { [cellKey('p-1', 'retail')]: '99', [cellKey('p-2', 'retail')]: '20', [cellKey('p-3', 'retail')]: null }

    const cells = percentCells(rows, current, { listIds: ['retail'], percent: '10', step: '0.01', method: 'arithmetic' })

    expect(cells.map((cell) => [cell.key, cell.now, cell.result])).toEqual([
      ['a', '10', '11.00'],
      ['b', '20', '22.00'],
    ])
    expect(applyPercent(rows, cells).map((r) => r.cells.retail)).toEqual(['11.00', '22.00', undefined])
  })

  it('writes nothing when one result is refused', () => {
    const rows = [row('a', 'p-1', { retail: '10' })]
    const cells = percentCells(rows, {}, { listIds: ['retail'], percent: '-200', step: '0.01', method: 'arithmetic' })

    expect(cells[0].refused).toBe('negative')
    expect(applyPercent(rows, cells)).toBe(rows)
  })

  it('counts a zero as a price only when zeros are written', () => {
    const rows = [row('a', 'p-1', { retail: '0' })]

    expect(writesAPrice(rows, ['retail'], true)).toBe(false)
    expect(writesAPrice(rows, ['retail'], false)).toBe(true)
    expect(writesAPrice([row('a', 'p-1')], ['retail'], false)).toBe(false)
  })

  it('names a bad price, a price without a product and a product twice, by row number', () => {
    const rows = [row('a', 'p-1', { retail: '1.23456' }), row('b', '', { retail: '5' }), emptyRow('c'), row('d', 'p-1')]

    expect(rowFaults(rows, ['retail']).map((fault) => [fault.row, fault.kind])).toEqual([
      [1, 'price'],
      [2, 'product'],
      [4, 'duplicate'],
    ])
  })

  it('sends the filled cells of the columns the document has, with a point, and no row without a product', () => {
    const rows = [row('a', 'p-1', { retail: ' 9,5 ', trade: '', gone: '3' }), emptyRow('b')]

    expect(inputOf({ documentDate: '2026-12-24', comment: '', zeroPricesOff: true }, ['retail', 'trade'], rows, 4)).toEqual({
      documentDate: '2026-12-24',
      comment: '',
      zeroPricesOff: true,
      priceListIds: ['retail', 'trade'],
      lines: [{ productId: 'p-1', cells: [{ priceListId: 'retail', newUnitPrice: '9.5' }] }],
      version: 4,
    })
  })

  it('puts a column back where it was and takes its prices away when it goes', () => {
    expect(withList(['a', 'c'], 'b', 1)).toEqual(['a', 'b', 'c'])
    expect(withList(['a'], 'b', undefined)).toEqual(['a', 'b'])
    expect(withoutCells([row('r', 'p-1', { a: '1', b: '2' })], 'a')[0].cells).toEqual({ b: '2' })
  })
})

describe('a fault the server named is held to its row (decision 174)', () => {
  it('counts only the rows that were sent', () => {
    const rows = [emptyRow('blank'), row('a', 'p-1', { retail: '12' }), row('b', 'p-2', { retail: '-3' })]
    const facts = { productCode: 'p', productName: 'P', priceListId: 'retail', priceListName: 'Satış' }
    const pinned = pinFaults(
      [
        { kind: 'already_set', row: 1, date: '2026-12-24', setPrice: '9', ...facts },
        { kind: 'price_invalid', row: 2, ...facts },
        { kind: 'list_currency', priceListId: 'retail', priceListName: 'Satış' },
      ],
      rows,
    )

    expect(pinned.map((fault) => fault.key)).toEqual(['a', 'b', undefined])
  })
})
