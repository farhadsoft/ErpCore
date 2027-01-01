import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listLink } from '../journal/listLink'
import type { OpenBeforeClosing } from './openBeforeClosing'

/**
 * The question before the books are closed with work still open (decision 224): what is open, how many, and a way to each. It never
 * refuses: the administrator has the last word, and No has the focus.
 */
export function StillOpenDialog({
  day,
  open,
  onOpen,
  onConfirm,
  onCancel,
}: {
  day: string
  open: OpenBeforeClosing
  /** Leads to a screen; the question is closed first and nothing is saved. */
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void
  onConfirm: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)

  const link = (name: MessageKey, sectionId: string, itemId: string, recordId?: string) => (
    <button
      key={itemId}
      type="button"
      className="link-button"
      onClick={() => {
        onCancel()
        onOpen(sectionId, itemId, recordId)
      }}
    >
      {t(name)}
    </button>
  )
  const drafts = listLink({ to: day, drafts: true })
  const monthEnd = () => link('nav.item.monthEnd', 'reports', 'reports.monthEnd', listLink({ to: day }))
  const month = `${t(`dashboard.month.${day.slice(5, 7)}` as MessageKey)} ${day.slice(0, 4)}`

  const lines = [
    {
      n: open.differences,
      text: t('settings.company.closedUntil.openDifferences', { month, n: open.differences }),
      links: monthEnd,
    },
    {
      n: open.salesDrafts,
      text: t('monthEnd.salesDrafts', { n: open.salesDrafts }),
      links: () => [
        link('nav.item.salesDocuments', 'sales', 'sales.documents', drafts),
        link('nav.item.returns', 'sales', 'sales.returns', drafts),
      ],
    },
    {
      n: open.stockDrafts,
      text: t('monthEnd.stockDrafts', { n: open.stockDrafts }),
      links: () => [
        link('nav.item.goodsReceipt', 'warehouse', 'warehouse.receipt', drafts),
        link('nav.item.transfer', 'warehouse', 'warehouse.transfer', drafts),
      ],
    },
    {
      n: open.counts,
      text: t('monthEnd.openCounts', { n: open.counts }),
      links: () => link('nav.item.stocktaking', 'warehouse', 'warehouse.stocktaking', drafts),
    },
    {
      n: open.missing,
      text: t('monthEnd.missing', { n: open.missing }),
      links: () => link('nav.item.postingFailures', 'reports', 'reports.postingFailures'),
    },
  ].filter((line) => line.n > 0)

  return (
    <ConfirmDialog
      title={t('settings.company.closedUntil.openTitle', { date: formatDate(day, format) })}
      list={
        <>
          {lines.length > 0 && (
            <ul className="closing-open">
              {lines.map((line) => (
                <li key={line.text}>
                  <span>{line.text}</span>
                  <span className="month-end-parts">{line.links()}</span>
                </li>
              ))}
            </ul>
          )}
          {open.unchecked && (
            <p className="closing-unchecked">
              <span>{t('settings.company.closedUntil.unchecked')}</span>
              {can(user, 'ledger.read') && <span className="month-end-parts">{monthEnd()}</span>}
            </p>
          )}
        </>
      }
      message={t('settings.company.closedUntil.openAsk', { date: formatDate(day, format) })}
      confirmLabel={t('journal.confirm.yes')}
      cancelLabel={t('journal.confirm.no')}
      evenAnswers
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  )
}
