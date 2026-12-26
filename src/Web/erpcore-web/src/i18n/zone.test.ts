import { describe, expect, it } from 'vitest'
import { clockAt, startOfDay, ZONES } from './zone'

const formats = new Map<string, Intl.DateTimeFormat>()

/** What the time zone database says the zone's clock reads; tests may ask `Intl`, the screens do not. */
function database(at: number, timeZone: string) {
  let format = formats.get(timeZone)
  if (!format) {
    format = new Intl.DateTimeFormat('en-US', {
      timeZone,
      hourCycle: 'h23',
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
    })
    formats.set(timeZone, format)
  }
  const parts = format.formatToParts(at)
  const part = (type: string) => Number(parts.find((one) => one.type === type)!.value)
  return { year: part('year'), month: part('month'), day: part('day'), hour: part('hour'), minute: part('minute') }
}

describe('the company clock', () => {
  it('offers the zones of the server', () => {
    expect(ZONES).toEqual(['Asia/Baku', 'Europe/Kyiv', 'Europe/Warsaw', 'Europe/Berlin', 'UTC'])
  })

  // Every half hour around the two turns of the year, and midsummer and midwinter, three years on.
  const moments = [2026, 2027, 2028, 2029].flatMap((year) =>
    [Date.UTC(year, 2, 22), Date.UTC(year, 9, 22), Date.UTC(year, 6, 1), Date.UTC(year, 11, 31)].flatMap((from) =>
      Array.from({ length: 480 }, (_, step) => from + step * 1_800_000),
    ),
  )

  it.each(ZONES)('reads as the time zone database does in %s', (zone) => {
    const differ = moments.filter((at) => JSON.stringify(clockAt(new Date(at), zone)) !== JSON.stringify(database(at, zone)))
    expect(differ.slice(0, 3).map((at) => new Date(at).toISOString())).toEqual([])
  })

  it.each(ZONES)('starts each day at midnight in %s', (zone) => {
    for (const day of ['2027-01-01', '2027-03-28', '2027-03-29', '2027-07-01', '2027-10-31', '2027-11-01']) {
      const [year, month, date] = day.split('-').map(Number)
      expect(database(Date.parse(startOfDay(day, 0, zone)), zone)).toEqual({ year, month, day: date, hour: 0, minute: 0 })
    }
  })

  it('counts days on, over the end of a year', () => {
    expect(startOfDay('2026-12-31', 1, 'Asia/Baku')).toBe('2026-12-31T20:00:00.000Z')
  })
})
