import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import type { ReceivablesReport } from './api'

/** What customers still have of the advances from before ErpCore, under the debts it is not taken off. */
export function OldAdvances({ advances, currency }: { advances: ReceivablesReport['oldAdvances']; currency: string }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <section aria-labelledby="old-advances-title">
      <h3 id="old-advances-title">{t('reports.oldAdvances.title')}</h3>
      <p className="muted">{t('reports.oldAdvances.note')}</p>
      <table role="table" data-cards aria-labelledby="old-advances-title">
        <thead role="rowgroup">
          <tr role="row">
            <th role="columnheader" data-card="title">
              {t('reports.column.customer')}
            </th>
            <th role="columnheader" className="amount" data-card="aside">
              {t('opening.advance.left')}
            </th>
          </tr>
        </thead>
        <tbody role="rowgroup">
          {[
            ...advances.rows.map((row) => ({ id: row.customerId, name: row.customerName, amount: row.amount })),
            { id: 'total', name: t('reports.total'), amount: advances.total },
          ].map((row) => (
            <tr key={row.id} role="row" className={row.id === 'total' ? 'total' : undefined}>
              <td role="cell" data-card="title">
                {row.name}
              </td>
              <td role="cell" className="amount" data-card="aside">
                <MoneyText amount={row.amount} currency={currency} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  )
}
