import { useState } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { usePhone } from '../components/usePhone'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { difference, isZero } from '../series/series'

/** A line of the count as it is named in text: the product, its code and what is said of its series. */
export type CountName = { key: string; name: string; code: string | null; series: string | null }

export type CountedLine = CountName & { unit: string | null; counted: string; expected: string }

/** The code and the series under a product's name. */
export function CountSub({ code, series }: { code: string | null; series: string | null }) {
  const said = [code, series].filter(Boolean)
  return said.length > 0 ? <span className="count-sub">{said.join(' · ')}</span> : null
}

/**
 * What the question before a count is posted says (ERPCO-805): the lines that differ from the books, and how many were not
 * counted. No cost and no money. A click on a line goes to its quantity.
 */
export function CountDifferences({
  lines,
  uncounted,
  onLine,
}: {
  lines: CountedLine[]
  uncounted: CountName[]
  onLine: (key: string) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const [listed, setListed] = useState(false)
  const say = (key: MessageKey, values?: Record<string, number>) => intl.formatMessage(message(key), values)
  const differ = lines.flatMap((line) => {
    const by = difference(line.counted, line.expected)
    return isZero(by) ? [] : [{ ...line, by }]
  })
  const shown = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const signed = (by: string, unit: string | null) =>
    `${by.startsWith('-') ? '' : '+'}${shown(by)}${unit ? `\u00a0${unitName(intl, unit)}` : ''}`
  const product = (line: CountName) => (
    <>
      <button type="button" className="link-button count-line-name" onClick={() => onLine(line.key)}>
        {line.name}
      </button>
      <CountSub code={line.code} series={line.series} />
    </>
  )

  return (
    // Focusable, so the arrow keys can scroll a long list.
    <div className="post-lines count-differences" role="group" aria-label={say('confirm.post.list')} tabIndex={0}>
      {differ.length === 0 && <p className="count-facts">{say('count.ask.same')}</p>}
      <p className={differ.length === 0 ? undefined : 'count-facts'}>
        {say('count.ask.facts', { counted: lines.length, match: lines.length - differ.length, differ: differ.length })}
      </p>
      {differ.length > 0 &&
        (phone ? (
          <ul className="count-blocks">
            {differ.map((line) => (
              <li key={line.key}>
                {product(line)}
                <dl>
                  <div>
                    <dt>{say('count.expected')}</dt>
                    <dd>{shown(line.expected)}</dd>
                  </div>
                  <div>
                    <dt>{say('count.counted')}</dt>
                    <dd>{shown(line.counted)}</dd>
                  </div>
                  <div>
                    <dt>{say('count.difference')}</dt>
                    <dd>
                      <strong>{signed(line.by, line.unit)}</strong>
                    </dd>
                  </div>
                </dl>
              </li>
            ))}
          </ul>
        ) : (
          <table>
            <thead>
              <tr>
                <th>{say('form.line.product')}</th>
                <th className="amount">{say('count.expected')}</th>
                <th className="amount">{say('count.counted')}</th>
                <th className="amount">{say('count.difference')}</th>
              </tr>
            </thead>
            <tbody>
              {differ.map((line) => (
                <tr key={line.key}>
                  <td>{product(line)}</td>
                  <td className="amount">{shown(line.expected)}</td>
                  <td className="amount">{shown(line.counted)}</td>
                  <td className="amount">
                    <strong>{signed(line.by, line.unit)}</strong>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
      {uncounted.length > 0 && (
        <>
          <p className="count-uncounted">
            <span>
              {intl.formatMessage(message('count.ask.uncounted'), { count: <strong>{uncounted.length}</strong> })}
            </span>
            <button type="button" className="link-button" aria-expanded={listed} onClick={() => setListed(!listed)}>
              {say('count.ask.show')}
            </button>
          </p>
          {listed && (
            <ul className="count-blocks">
              {uncounted.map((line) => (
                <li key={line.key}>{product(line)}</li>
              ))}
            </ul>
          )}
        </>
      )}
    </div>
  )
}
