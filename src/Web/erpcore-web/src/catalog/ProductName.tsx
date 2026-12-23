import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { RecordSummary } from '../metadata/references'

/** A product in a list or a document: its name, then its code in grey; a dash for one the person may not read. */
export function ProductName({ product }: { product: RecordSummary | undefined }) {
  const intl = useIntl()
  if (!product?.name) return <>{intl.formatMessage(message('sales.missing'))}</>
  return (
    <>
      {product.name}
      {product.code && (
        <>
          {' '}
          <span className="product-code">{product.code}</span>
        </>
      )}
    </>
  )
}
