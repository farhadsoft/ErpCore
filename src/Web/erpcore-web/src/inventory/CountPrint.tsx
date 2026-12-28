import { useIntl } from 'react-intl'
import { shortUnitName } from '../catalog/unitName'
import { PrintedAt, PrintLines, PrintSheet, PrintSignatures } from '../documents/PrintSheet'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { SeriesText } from '../series/SeriesText'
import type { CompanyHead } from '../settings/useCompanyHead'
import type { CountGoods } from './useCountGoods'

type Props = { goods: readonly CountGoods[]; warehouse: string; date: string; company: CompanyHead; printedAt: Date }

/**
 * The count sheet (drawn in ERPCO-773): the goods of a warehouse with an empty box to write the counted quantity in. The count
 * is blind: the sheet says neither what the program expects nor what anything costs.
 */
export function CountPrint({ goods, warehouse, date, company, printedAt }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = text('sales.missing')

  return (
    <PrintSheet
      className="count-print"
      title={text('count.sheet')}
      number={null}
      date={`${warehouse} · ${formatDate(date, format)}`}
      company={company}
    >
      <p className="print-write">
        {text('count.sheet.countedAt')}:<span />
      </p>
      <PrintLines
        columns={[
          { label: text('form.line.no'), width: 9 },
          { label: text('select.code'), width: 20 },
          { label: text('form.line.product') },
          { label: text('form.line.unit'), width: 14 },
          { label: text('count.counted'), width: 45, byHand: true },
        ]}
        rows={goods.map(({ code, name, unit, series }, index) => [
          index + 1,
          code || missing,
          <>
            {name || missing}
            {series && (
              <>
                {' '}
                <SeriesText name={series} />
              </>
            )}
          </>,
          unit ? shortUnitName(intl, unit) : missing,
          null,
        ])}
        total={intl.formatMessage(message('print.lines'), { n: goods.length })}
        end={
          <>
            <PrintSignatures labels={['count.sheet.counted', 'count.sheet.checked']} />
            <PrintedAt at={printedAt} />
          </>
        }
      />
    </PrintSheet>
  )
}
