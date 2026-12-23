import { describe, expect, it } from 'vitest'
import {
  formatAmount,
  formatDate,
  formatDateTime,
  formatMoney,
  formatMoneyParts,
  formatPercent,
  formatQuantity,
  formatTrimmedQuantity,
  parseDatePattern,
  type DisplayFormat,
} from './format'
import { PRESETS } from './presets'

/*
 * The one shared formatter (ADR-0012): golden strings for each preset, one test per choice proving the output follows the
 * setting, and the float probe. Spaces in amounts are U+00A0 and the negative sign is U+2212, written as escapes so they show.
 */

const N = '\u00a0'
const M = '\u2212'

function withFormat(change: (format: DisplayFormat) => void, base: DisplayFormat = PRESETS.en): DisplayFormat {
  const format = structuredClone(base)
  change(format)
  return format
}

describe('presets print the owner\u2019s strings', () => {
  const golden: [string, string, string][] = [
    // [amount, en, az and uk]
    ['12480.00', `AZN${N}12,480.00`, `12${N}480,00${N}₼`],
    ['-12480.00', `${M}AZN${N}12,480.00`, `${M}12${N}480,00${N}₼`],
    ['0.00', `AZN${N}0.00`, `0,00${N}₼`],
    ['-0.00', `AZN${N}0.00`, `0,00${N}₼`],
    ['12.5', `AZN${N}12.50`, `12,50${N}₼`],
    ['0.0125', `AZN${N}0.0125`, `0,0125${N}₼`],
    ['12345678901234567.89', `AZN${N}12,345,678,901,234,567.89`, `12${N}345${N}678${N}901${N}234${N}567,89${N}₼`],
  ]

  for (const [amount, en, comma] of golden) {
    it(`prints ${amount} AZN in each preset`, () => {
      expect(formatMoney(amount, 'AZN', PRESETS.en)).toBe(en)
      expect(formatMoney(amount, 'AZN', PRESETS.az)).toBe(comma)
      expect(formatMoney(amount, 'AZN', PRESETS.uk)).toBe(comma)
    })
  }

  it('never lets a digit pass through a float', () => {
    // 9007199254740993 is 2^53 + 1: a float turns it into ...992.
    for (const format of Object.values(PRESETS)) {
      expect(formatMoney('9007199254740993.10', 'AZN', format).replace(/\D/g, '')).toBe('900719925474099310')
    }
    expect(formatMoney('9007199254740993.10', 'AZN', PRESETS.en)).toBe(`AZN${N}9,007,199,254,740,993.10`)
  })

  it('prints UAH and PLN with their signs in az, uk and pl, and any other currency as its ISO code', () => {
    expect(formatMoney('12480.00', 'UAH', PRESETS.uk)).toBe(`12${N}480,00${N}₴`)
    expect(formatMoney('12480.00', 'UAH', PRESETS.az)).toBe(`12${N}480,00${N}₴`)
    expect(formatMoney('12480.00', 'PLN', PRESETS.pl)).toBe(`12${N}480,00${N}zł`)
    expect(formatMoney('12480.00', 'AZN', PRESETS.pl)).toBe(`12${N}480,00${N}₼`)
    expect(formatMoney('12480.00', 'USD', PRESETS.az)).toBe(`12${N}480,00${N}USD`)
    expect(formatMoney('12480.00', 'UAH', PRESETS.en)).toBe(`UAH${N}12,480.00`)
  })

  it('prints quantities and percents as sent, with the number separators', () => {
    expect(formatQuantity('1234.500', PRESETS.en)).toBe('1,234.500')
    expect(formatQuantity('1234.500', PRESETS.az)).toBe(`1${N}234,500`)
    expect(formatPercent('18', PRESETS.en)).toBe('18%')
    expect(formatPercent('18.5', PRESETS.en)).toBe('18.5%')
    expect(formatPercent('18.5', PRESETS.az)).toBe('18,5%')
  })

  it('prints a stock quantity without idle zeros and never rounds it (GH #967)', () => {
    const cases: [string, string, string][] = [
      // [wire, en, az]
      ['100.0000', '100', '100'],
      ['2.5000', '2.5', '2,5'],
      ['0.0125', '0.0125', '0,0125'],
      ['0.0001', '0.0001', '0,0001'],
      ['0.0000', '0', '0'],
      ['-0.0000', '0', '0'],
      ['-2.0000', `${M}2`, `${M}2`],
      ['12500.0000', '12,500', `12${N}500`],
      ['1234.5000', '1,234.5', `1${N}234,5`],
      ['100', '100', '100'],
    ]
    for (const [wire, en, az] of cases) {
      expect([wire, formatTrimmedQuantity(wire, PRESETS.en), formatTrimmedQuantity(wire, PRESETS.az)]).toEqual([wire, en, az])
    }
    expect(formatTrimmedQuantity('NaN', PRESETS.az)).toBe('NaN')
    // Unit costs, prices and percentages keep what was sent.
    expect(formatQuantity('3.2000', PRESETS.en)).toBe('3.2000')
    expect(formatPercent('18.00', PRESETS.en)).toBe('18.00%')
  })

  it('prints dates as main did: ISO for en, dd.MM.yyyy for az and uk', () => {
    expect(formatDate('2026-12-11', PRESETS.en)).toBe('2026-12-11')
    expect(formatDate('2026-12-11', PRESETS.az)).toBe('11.12.2026')
    expect(formatDate('2026-12-11', PRESETS.uk)).toBe('11.12.2026')
  })

  it('leaves a value that is not a decimal or a date alone', () => {
    expect(formatMoney('n/a', 'AZN', PRESETS.az)).toBe('n/a')
    expect(formatMoney('1e5', 'AZN', PRESETS.az)).toBe('1e5')
    expect(formatQuantity('NaN', PRESETS.az)).toBe('NaN')
    expect(formatDate('soon', PRESETS.az)).toBe('soon')
    expect(formatDate('2026-12-01T10:00:00Z', PRESETS.az)).toBe('2026-12-01T10:00:00Z')
    expect(formatDateTime('never', PRESETS.az)).toBe('never')
  })

  it('prints an empty amount as zero rather than a bare separator', () => {
    expect(formatMoney('', 'AZN', PRESETS.az)).toBe(`0,00${N}₼`)
  })
})

describe('every choice changes the output', () => {
  const amount = '-12480.00'

  it('decimal separator', () => {
    expect(formatMoney('1.50', '', withFormat((f) => (f.number = { decimal: ',', group: '.' })))).toBe('1,50')
  })

  it('thousands separator, each of them', () => {
    const shown = (['', ',', '.', "'", N] as const).map((group) =>
      formatAmount('12480.00', withFormat((f) => (f.number = { decimal: group === ',' ? '.' : ',', group }))),
    )
    expect(shown).toEqual(['12480,00', '12,480.00', '12.480,00', "12'480,00", `12${N}480,00`])
  })

  it('money decimals: auto keeps what was sent, a number rounds on screen', () => {
    const decimals = (value: DisplayFormat['money']['decimals']) => withFormat((f) => (f.money.decimals = value))
    expect(formatAmount('12.3456', decimals('auto'))).toBe('12.3456')
    expect(formatAmount('12.3456', decimals(0))).toBe('12')
    expect(formatAmount('12.3456', decimals(1))).toBe('12.3')
    expect(formatAmount('12.3456', decimals(2))).toBe('12.35')
    expect(formatAmount('12.3456', decimals(3))).toBe('12.346')
    expect(formatAmount('12.3456', decimals(4))).toBe('12.3456')
  })

  it('rounds half away from zero on the decimal string, carrying through nines', () => {
    const two = withFormat((f) => (f.money.decimals = 2), PRESETS.az)
    expect(formatAmount('1234.565', two)).toBe(`1${N}234,57`)
    expect(formatAmount('-1234.565', two)).toBe(`${M}1${N}234,57`)
    expect(formatAmount('999.995', two)).toBe(`1${N}000,00`)
    expect(formatAmount('1234.564', two)).toBe(`1${N}234,56`)
    // A negative that rounds to zero shows no sign.
    expect(formatAmount('-0.004', two)).toBe('0,00')
  })

  it('currency as symbol or code, before or after, with or without a gap', () => {
    expect(formatMoney('1.00', 'AZN', withFormat((f) => (f.money.currency = 'symbol')))).toBe(`₼${N}1.00`)
    expect(formatMoney('1.00', 'AZN', withFormat((f) => (f.money.position = 'after')))).toBe(`1.00${N}AZN`)
    expect(formatMoney('1.00', 'AZN', withFormat((f) => (f.money.gap = 'none')))).toBe('AZN1.00')
  })

  it('prints the sign of the currencies it knows (AZN, UAH, PLN) and the ISO code of any other', () => {
    const symbol = withFormat((f) => (f.money.currency = 'symbol'))
    expect(formatMoney('1.00', 'UAH', symbol)).toBe(`₴${N}1.00`)
    expect(formatMoney('1.00', 'PLN', symbol)).toBe(`zł${N}1.00`)
    expect(formatMoney('1.00', 'USD', symbol)).toBe(`USD${N}1.00`)
  })

  it('negative as true minus, hyphen or parentheses', () => {
    const negative = (value: DisplayFormat['money']['negative']) => withFormat((f) => (f.money.negative = value))
    expect(formatMoney(amount, 'AZN', negative('minus'))).toBe(`${M}AZN${N}12,480.00`)
    expect(formatMoney(amount, 'AZN', negative('hyphen'))).toBe(`-AZN${N}12,480.00`)
    expect(formatMoney(amount, 'AZN', negative('parentheses'))).toBe(`(AZN${N}12,480.00)`)
  })

  it('percent gap', () => {
    expect(formatPercent('18', withFormat((f) => (f.percent.gap = 'space')))).toBe(`18${N}%`)
  })

  it('date pattern: order, separator, leading zeros and a two-digit year', () => {
    const pattern = (value: string) => withFormat((f) => (f.date.pattern = value))
    expect(formatDate('2026-03-05', pattern('dd.MM.yyyy'))).toBe('05.03.2026')
    expect(formatDate('2026-03-05', pattern('MM/dd/yyyy'))).toBe('03/05/2026')
    expect(formatDate('2026-03-05', pattern('d.M.yy'))).toBe('5.3.26')
    expect(formatDate('2026-03-05', pattern('yyyy MM dd'))).toBe('2026 03 05')
  })

  it('refuses a date pattern that does not name day, month and year once each', () => {
    for (const bad of ['dd.dd.yyyy', 'dd.MM', 'dd.MM-yyyy', 'yyy.MM.dd', 'dd,MM,yyyy', 'Day MM yyyy']) {
      expect(parseDatePattern(bad), bad).toBeNull()
      expect(formatDate('2026-03-05', withFormat((f) => (f.date.pattern = bad)))).toBe('2026-03-05')
    }
  })

  it('time in 24 h or 12 h, in the browser\u2019s zone', () => {
    const instant = new Date(2026, 11, 11, 14, 5).toISOString()
    expect(formatDateTime(instant, PRESETS.az)).toBe('11.12.2026 14:05')
    expect(formatDateTime(instant, withFormat((f) => (f.date.hours = 12)))).toBe(`2026-12-11 2:05${N}PM`)
    const midnight = new Date(2026, 11, 11, 0, 7).toISOString()
    expect(formatDateTime(midnight, withFormat((f) => (f.date.hours = 12)))).toBe(`2026-12-11 12:07${N}AM`)
  })
})

describe('formatMoneyParts', () => {
  it('joins to exactly what formatMoney prints, for every preset and negative style', () => {
    const formats = [
      ...Object.values(PRESETS),
      withFormat((f) => (f.money.negative = 'parentheses')),
      withFormat((f) => (f.money.negative = 'hyphen'), PRESETS.az),
    ]
    for (const format of formats) {
      for (const value of ['12480.00', '-12480.00', '0.0125', '-0.00', '']) {
        const joined = formatMoneyParts(value, 'AZN', format)
          .parts.map((part) => part.value)
          .join('')
        expect(joined).toBe(formatMoney(value, 'AZN', format))
      }
    }
  })

  it('marks a negative in parentheses for a hidden minus, and nothing else', () => {
    const parentheses = withFormat((f) => (f.money.negative = 'parentheses'))
    expect(formatMoneyParts('-1.00', 'AZN', parentheses).hiddenMinus).toBe(true)
    expect(formatMoneyParts('1.00', 'AZN', parentheses).hiddenMinus).toBe(false)
    expect(formatMoneyParts('-1.00', 'AZN', PRESETS.en).hiddenMinus).toBe(false)
  })
})
