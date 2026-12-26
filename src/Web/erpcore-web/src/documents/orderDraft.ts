import type { OrderDetail, OrderInput } from '../sales/orders'
import type { SeriesBook } from '../series/useSeries'
import { blankDraft, inputOf, missingFields, newLineKey, seriesOfLine, type Draft, type Missing } from './draft'

/*
 * An order is edited with the invoice form's draft: its date is the draft's issue date, its warehouse is optional, and it has no
 * sale date, due date or exemption basis.
 */

export function orderDraft(order: OrderDetail | null, today = '', warehouseId = ''): Draft {
  const blank = blankDraft(today)
  // Only a new order is prefilled: a stored one without a warehouse stays without one.
  if (!order) return { ...blank, warehouseId, saleDate: '' }
  return {
    ...blank,
    customerId: order.customerId,
    customerLabel: order.customerName ?? '',
    issueDate: order.orderDate,
    warehouseId: order.warehouseId ?? '',
    comment: order.comment ?? '',
    priceListId: order.priceListId ?? '',
    saleDate: '',
    lines: order.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      lastProductId: line.productId,
      productLabel: line.productName ?? '',
      stored: line.unitCode ? { productId: line.productId, unitCode: line.unitCode } : null,
      quantity: line.quantity,
      unitPrice: line.unitPrice,
      discountPercent: line.discountPercent,
      server: null,
      ...seriesOfLine(line),
    })),
  }
}

export function orderInput(draft: Draft, version?: number, book?: SeriesBook): OrderInput {
  return {
    customerId: draft.customerId,
    orderDate: draft.issueDate,
    ...(draft.warehouseId ? { warehouseId: draft.warehouseId } : {}),
    ...(draft.comment.trim() ? { comment: draft.comment.trim() } : {}),
    lines: inputOf(draft, undefined, book).lines,
    ...(version === undefined ? {} : { version }),
    ...(draft.priceListId ? { priceListId: draft.priceListId } : {}),
  }
}

export function missingInOrder(draft: Draft, book?: SeriesBook): Missing[] {
  return missingFields(draft, book).filter((gap) => gap.field !== 'warehouse' && gap.field !== 'saleDate')
}
