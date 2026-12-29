import type { MethodFigures } from './api'
import { addDecimals } from './decimal'

/* The money of a date by method, as the screen and the paper show it. */

export const METHODS = ['cash', 'card', 'bank'] as const

export const COLUMNS = [
  ['in', 'dayTotal.moneyIn'],
  ['back', 'dayTotal.returned'],
  ['undone', 'dayTotal.undone'],
  ['result', 'dayTotal.result'],
] as const

export type Amounts = Record<(typeof COLUMNS)[number][0], string | null>

export const amountsOf = (figures: MethodFigures): Amounts => ({
  in: figures.in,
  back: figures.back,
  undone: figures.undone.amount,
  result: figures.result,
})

export const sumOf = (figures: readonly MethodFigures[]): Amounts => ({
  in: addDecimals(figures.map((each) => each.in)),
  back: addDecimals(figures.map((each) => each.back)),
  undone: addDecimals(figures.map((each) => each.undone.amount)),
  result: addDecimals(figures.map((each) => each.result)),
})

export const isZero = (amount: string) => /^-?[0.]+$/.test(amount)
