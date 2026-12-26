import type { MessageKey } from '../i18n/locale'
import type { Missing } from './draft'

/** The name of each required value, for "Fill in: …". */
export const FIELD_LABELS: Record<Missing['field'], MessageKey> = {
  customer: 'form.field.customer',
  warehouse: 'form.field.warehouse',
  issueDate: 'form.field.issueDate',
  saleDate: 'form.field.saleDate',
  lines: 'form.required.lines',
  product: 'form.line.product',
  quantity: 'form.line.quantity',
  price: 'form.line.price',
  series: 'series.label',
}
