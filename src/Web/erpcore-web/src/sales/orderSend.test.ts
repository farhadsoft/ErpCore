import { afterEach, describe, expect, it, vi } from 'vitest'
import { inStock, listTransferable, movedByLine, sourceStock } from './orderSend'

afterEach(() => vi.unstubAllGlobals())

const row = (productId: string, moved: string, inTransit: string, characteristicId?: string) => ({
  productId,
  productName: productId,
  characteristicId,
  quantity: '10',
  moved,
  inTransit,
  leftToSend: '0',
})

function fetching(answer: (url: URL) => unknown) {
  const urls: URL[] = []
  vi.stubGlobal('fetch', (input: RequestInfo | URL) => {
    const url = new URL(String(input), 'http://localhost')
    urls.push(url)
    return Promise.resolve(new Response(JSON.stringify(answer(url)), { status: 200 }))
  })
  return urls
}

describe('what a transfer of an order says about its goods', () => {
  it('spreads what moved over the lines of one product in order, and leaves a line it says nothing about', () => {
    const lines = [
      { productId: 'p-1', quantity: '4' },
      { productId: 'p-1', quantity: '6' },
      { productId: 'p-2', quantity: '3' },
    ]
    expect(movedByLine(lines, [row('p-1', '5', '2')])).toEqual([
      { moved: '4', inTransit: '0' },
      { moved: '1', inTransit: '2' },
      null,
    ])
  })

  it('reads the stock of one series as its part, and of goods without a series as the part without one', () => {
    const balance = {
      productId: 'p-1',
      quantity: '9',
      // Part without a series, part of one series, and part that is not New and so is not sent.
      parts: [
        { characteristicId: 's-1', quantity: '7' },
        { quantity: '2' },
        { stateId: 'st-1', characteristicId: 's-1', quantity: '4' },
      ],
    }
    expect(inStock(balance, 's-1')).toBe('7')
    expect(inStock(balance, '')).toBe('2')
    expect(inStock({ productId: 'p-1', quantity: '9' }, '')).toBe('9')
    expect(inStock(undefined, '')).toBe('0')
  })

  it('asks for the stock of many products a hundred at a time', async () => {
    const urls = fetching(() => [])
    await sourceStock('w-1', Array.from({ length: 150 }, (_, index) => `p-${index}`), new AbortController().signal)
    expect(urls.map((url) => url.searchParams.getAll('productId').length)).toEqual([100, 50])
  })

  it('reads every page of the orders waiting to be sent', async () => {
    const urls = fetching((url) =>
      Array.from({ length: url.searchParams.has('cursor') ? 1 : 200 }, (_, index) => ({ id: `o-${index}`, lines: [] })),
    )
    expect(await listTransferable()).toHaveLength(201)
    expect(urls[1].searchParams.get('cursor')).toBe('o-199')
  })
})
