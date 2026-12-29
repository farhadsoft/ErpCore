import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { holderName, type ArticleHolder } from './articles'

/** The products that carry an article, one to a line, each a link to its own window where one can be opened. */
export function ArticleHolders({ products, total, onOpen }: { products: ArticleHolder[]; total: number; onOpen?: (id: string) => void }) {
  const intl = useIntl()
  return (
    <span className="article-holders">
      {products.map((product) => (
        <span key={product.id}>
          {onOpen ? (
            <button type="button" className="link-button" onClick={() => onOpen(product.id)}>
              {holderName(intl, product)}
            </button>
          ) : (
            holderName(intl, product)
          )}
        </span>
      ))}
      {total > products.length && <span>{intl.formatMessage(message('product.article.more'), { count: total - products.length })}</span>}
    </span>
  )
}
