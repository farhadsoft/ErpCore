import type { RecordSummary } from '../metadata/references'

/** A product inside a sentence: its name and code, or `missing` for one the person may not read. */
export function productText(product: RecordSummary | undefined, missing: string): string {
  if (!product?.name) return missing
  return product.code ? `${product.name}, ${product.code}` : product.name
}
