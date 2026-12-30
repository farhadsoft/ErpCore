import { useIntl } from 'react-intl'
import { ChevronRight } from '../components/icons'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import type { TillList } from '../tills/api'

/** What should be in every till now, each on a line that chooses it (ERPCO-940). */
export function AllTills({ list, phone, onChoose }: { list: TillList; phone: boolean; onChoose: (warehouseId: string) => void }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  // A closed shop or the cash of no shop is named only while money was recorded in it.
  const rows = list.rows.filter((row) => row.hasMoney || (row.warehouseId !== null && row.active))

  return (
    <>
      <div className="day-all-tills">
        <h3>{t('dayTotal.inTills')}</h3>
        {list.total !== null && (
          <p className="day-till-lead">
            <MoneyText amount={list.total} currency={list.currency} />
          </p>
        )}
        <ul>
          {rows.map((row) => {
            const name = row.name ?? t('till.noShop')
            const line = (
              <>
                <span>{row.active ? name : intl.formatMessage(message('till.closed'), { name })}</span>
                <strong>
                  <MoneyText amount={row.balance} currency={list.currency} />
                </strong>
              </>
            )
            const id = row.warehouseId
            return (
              <li key={id ?? ''}>
                {id === null ? (
                  <div>{line}</div>
                ) : (
                  <button type="button" onClick={() => onChoose(id)}>
                    {line}
                    <ChevronRight />
                  </button>
                )}
              </li>
            )
          })}
        </ul>
      </div>
      {phone && <p className="day-note day-aside">{t('dayTotal.tillsHint')}</p>}
    </>
  )
}
