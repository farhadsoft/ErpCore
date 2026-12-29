import { useRef, useState, type FocusEvent, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { message, type MessageKey } from '../i18n/locale'
import { ArticleHolders } from './ArticleHolders'
import { findSameArticle, type SameArticle } from './articles'

/**
 * The warning about an article another product already carries, on a product's form (decision 188): said under the field when it
 * is left, and asked about before a save that types it anew. Where the company refuses such a save, the server says so itself.
 */
export function useArticleCheck({
  active,
  except,
  stored,
  refused,
  onOpen,
}: {
  /** Whether the form is a product's. */
  active: boolean
  /** The product on the form, once it is saved. */
  except?: string
  /** The article the product holds now: saving it unchanged asks nothing. */
  stored: string
  /** Whether the field shows the server's refusal of the last save, which already says the article is taken. */
  refused: boolean
  /** Opens another product's window; without it the products are only named. */
  onOpen?: (id: string) => void
}) {
  const intl = useIntl()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const [found, setFound] = useState<{ article: string; same: SameArticle } | null>(null)
  // The article of the last save: a refusal on the field is about this one, not about one typed since.
  const [sent, setSent] = useState('')
  const [checking, setChecking] = useState(false)
  const [asking, setAsking] = useState<{ same: SameArticle; go: () => void } | null>(null)
  // The latest question: an answer to an earlier one, or about an article typed over since, is not shown.
  const latest = useRef(0)
  // A save already being checked: a second click or Ctrl+S would otherwise save the product twice.
  const pending = useRef(false)

  async function look(article: string): Promise<SameArticle | null> {
    const mine = ++latest.current
    // A check that cannot be made does not stand in the way of saving: the server holds the rule where the company has one.
    const same = article.trim() === '' ? null : await findSameArticle(article, except).catch(() => null)
    if (mine === latest.current) setFound(same && same.total > 0 ? { article: article.trim(), same } : null)
    return same
  }

  /** Runs `go` at once, unless the article typed is another product's and the company only warns: then it asks first. */
  async function beforeSave(article: unknown, go: () => void) {
    if (pending.current) return
    const typed = typeof article === 'string' ? article.trim() : ''
    setSent(typed)
    if (!active || typed === '' || typed === stored.trim()) return go()
    pending.current = true
    setChecking(true)
    const same = await look(typed)
    pending.current = false
    setChecking(false)
    if (same && same.total > 0 && !same.uniqueArticle) setAsking({ same, go })
    else go()
  }

  const articleInput = (target: EventTarget) =>
    active && target instanceof HTMLInputElement && target.name === 'article' ? target : null

  const repeats = refused && found !== null && found.article === sent

  return {
    checking,
    beforeSave,
    /** Goes on an element around the form. */
    watch: {
      onBlur: (event: FocusEvent) => {
        const input = articleInput(event.target)
        if (input) void look(input.value)
      },
      onChange: (event: FormEvent) => {
        if (!articleInput(event.target)) return
        latest.current++
        setFound(null)
      },
    },
    // Under a refusal only the links are left (ERPCO-786): the field has said the rest, and names alone would say it twice.
    note: found && (!repeats || onOpen) && (
      <p className="field-warning" role="status">
        {!repeats && `${t('product.article.taken')} `}
        <ArticleHolders products={found.same.products} total={found.same.total} onOpen={onOpen} />
      </p>
    ),
    dialog: asking && (
      <ConfirmDialog
        title={t('product.article.taken.title')}
        message={<ArticleHolders products={asking.same.products} total={asking.same.total} />}
        confirmLabel={t('product.article.saveAnyway')}
        cancelLabel={t('product.article.back')}
        onConfirm={() => {
          setAsking(null)
          asking.go()
        }}
        onCancel={() => setAsking(null)}
      />
    ),
  }
}
