import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { traceIdOfCause } from '../auth/problem'
import type { FixScreen } from '../components/screenLinks'
import { onePrice, priceLines, ProblemError, type ShortState, type StockShortage, type UnitLine } from '../metadata/api'
import en from '../locales/en.json'
import { priceMoney } from '../catalog/priceText'
import { unitName } from '../catalog/unitName'
import { showTyped } from '../documents/draft'
import { useDisplayFormat } from './displayFormat'
import { formatDate, formatQuantity, formatTrimmedQuantity } from './format'
import { quantityText } from '../reporting/quantityText'
import { holderText } from './holderText'
import { message, type MessageKey } from './locale'
import { plainReason } from './plainReason'

/** The message ids a refusal's code can have, in the order they are tried: the document screens' own, then the record pages'. */
const CODE_KEYS = ['refusal', 'record.refusal'] as const

/** A sentence and what it lists, one item each. */
type Listed = { text: string; items: string[]; next?: string }

/**
 * A refusal in the app language, found by the problem's stable `code`, so the sentence never depends on a server string. The
 * stock shortage and the price rules print their own facts in the company's display format, which the server cannot apply; a
 * price refusal without well-formed facts falls back to the sentence of its code, which names none. Returns null for a problem
 * with no code or a code this bundle has no message for.
 */
function useTranslatedProblem(): (problem: ProblemError, unit?: string | null, currency?: string) => string | Listed | null {
  const intl = useIntl()
  const format = useDisplayFormat()
  const worded = (problem: ProblemError, unit?: string | null, currency?: string): string | Listed | null => {
    const { code, shortage, price, refused, openTransfers, staleLines, unitLines } = problem
    const several = priceLines(problem)
    if (several) {
      return {
        text: intl.formatMessage(message('lineRefusal.several')),
        items: several.map((line) =>
          intl.formatMessage(message('lineRefusal.item'), { line: line.line + 1, reason: worded(onePrice(problem, line.price)) as string }),
        ),
      }
    }

    const taken = holderText(intl, problem)
    if (taken !== null) return taken

    if (unitLines) {
      const words = ({ productName, was, now }: UnitLine) =>
        intl.formatMessage(message('refusalFacts.sales.line_unit_stale'), { product: productName, was: unitName(intl, was), now: unitName(intl, now) })
      if (unitLines.length === 1) return words(unitLines[0])
      return {
        text: intl.formatMessage(message('refusalFacts.sales.line_unit_stale.lead')),
        items: unitLines.map((line) => intl.formatMessage(message('lineRefusal.item'), { line: line.line + 1, reason: words(line) })),
      }
    }

    if (staleLines) {
      return {
        text: intl.formatMessage(message('refusalFacts.sales.credit_stale.lead')),
        items: staleLines.map((line) =>
          intl.formatMessage(
            message(
              line.notGoods
                ? 'refusalFacts.sales.credit_stale.notGoods'
                : line.number
                  ? 'refusalFacts.sales.credit_stale.line'
                  : 'refusalFacts.sales.credit_stale.unnamed',
            ),
            { row: line.row, product: line.productName, number: line.number },
          ),
        ),
      }
    }

    if (code === 'inventory.warehouse_has_open_transfers' && openTransfers) {
      return intl.formatMessage(message('refusalFacts.inventory.warehouse_has_open_transfers'), { documents: openTransfers.join(', ') })
    }

    if (problem.paidBy) {
      const { payments, count } = problem.paidBy
      const more = count - payments.length
      return {
        text: intl.formatMessage(message('refusalFacts.inventory.cancel_paid'), { count }),
        items: payments.map(({ number, date }) =>
          intl.formatMessage(message('refusalFacts.inventory.cancel_paid.payment'), { number, date: formatDate(date, format) }),
        ),
        ...(more > 0 ? { next: intl.formatMessage(message('refusalFacts.inventory.cancel_paid.more'), { count: more }) } : {}),
      }
    }

    if (refused) {
      // A lack of stock is said product by product: one in the same sentence, several listed under its opening.
      if (refused.code === 'inventory.cancel_not_enough_stock') {
        const lead = intl.formatMessage(message('refusalFacts.inventory.cancel_not_enough_stock.lead'))
        const lines = refused.products.map((product) =>
          intl.formatMessage(message('refusalFacts.inventory.cancel_not_enough_stock.line'), {
            product: product.name,
            received: quantityText(intl, format, product.received!, product.unit),
            available: quantityText(intl, format, product.available!, product.unit),
          }),
        )
        return lines.length === 1 ? `${lead} ${lines[0]}` : { text: lead, items: lines }
      }
      return intl.formatMessage(message(`refusalFacts.${refused.code}`), {
        // A product name often holds commas of its own, so a semicolon parts one product from the next.
        products: refused.products
          .map(({ name, counts }) =>
            counts?.length
              ? `${name} (${counts.map((count) => `${count.number}, ${formatDate(count.date, format)}`).join('; ')})`
              : name,
          )
          .join('; '),
      })
    }

    if (shortage) {
      // The server sends no unit with a shortage: a form that knows the line's adds it (GH #967).
      const figure = (quantity: string) =>
        unit ? quantityText(intl, format, quantity, unit) : formatQuantity(quantity, format)
      const stateName = (state: ShortState) =>
        state.id === null ? intl.formatMessage(message('settings.inventory.states.new')) : state.name
      const sale = shortage.sale
      const saleFacts = sale && {
        date: formatDate(sale.date, format),
        warehouse: sale.warehouse,
        hasCustomer: sale.customer ? 'yes' : 'no',
        customer: sale.customer,
      }
      const words = (short: StockShortage) => {
        const goods = short.characteristic
          ? intl.formatMessage(message('series.ofProduct'), { product: short.productName, series: short.characteristic })
          : short.productName
        const said = intl.formatMessage(message(short.sale ? 'stock.shortage.sale' : 'stock.shortage'), {
          ...(short.sale && saleFacts),
          code: short.productCode,
          hasCode: short.productCode ? 'yes' : 'no',
          name: goods,
          hasState: short.state ? 'yes' : 'no',
          state: short.state && stateName(short.state),
          available: figure(short.available),
          requested: figure(short.requested),
        })
        if (!short.otherStates?.length) return said
        const list = short.otherStates.map((other) => `${stateName(other)} ${figure(other.quantity)}`).join('; ')
        return `${said} ${intl.formatMessage(message('stock.elsewhere'), { list })}`
      }
      if (!shortage.all) return words(shortage)
      // Several short lines: listed, the sale named once above them (decision 174).
      return {
        text: intl.formatMessage(message(sale ? 'stock.shortage.several.sale' : 'stock.shortage.several'), saleFacts),
        items: shortage.all.map(words),
      }
    }

    if ((price?.code === 'inventory.counted_since' || price?.code === 'inventory.opened_since') && price.covered) {
      return {
        text: intl.formatMessage(message('refusalFacts.inventory.covered.several')),
        items: price.covered.map((line) =>
          intl.formatMessage(message(`refusalFacts.${line.price.code as 'inventory.counted_since' | 'inventory.opened_since'}`), {
            code: 'productCode' in line.price ? line.price.productCode : undefined,
            name: 'productName' in line.price ? line.price.productName : undefined,
            date: formatDate('countedOn' in line.price ? line.price.countedOn : 'openedOn' in line.price ? line.price.openedOn : '', format),
          }),
        ),
      }
    }

    if (price) {
      // Goods with their series, as the sale's refusals name them.
      const goods = (facts: { productName: string; characteristic: string | null }) =>
        facts.characteristic
          ? intl.formatMessage(message('series.ofProduct'), { product: facts.productName, series: facts.characteristic })
          : facts.productName
      switch (price.code) {
        case 'inventory.sold_before_count':
        case 'inventory.sold_before_opening':
          return intl.formatMessage(message(`refusalFacts.${price.code}`), {
            code: price.productCode,
            name: goods(price),
            kind: price.creditNote ? 'credit' : 'invoice',
            today: price.code === 'inventory.sold_before_count' && price.countedToday ? 'yes' : 'no',
            date: formatDate(price.code === 'inventory.sold_before_count' ? price.countedOn : price.openedOn, format),
            issueDate: formatDate(price.issueDate, format),
          })
        case 'inventory.short_on_date': {
          const figure = (quantity: string) =>
            unit ? quantityText(intl, format, quantity, unit) : formatQuantity(quantity, format)
          return intl.formatMessage(message('refusalFacts.inventory.short_on_date'), {
            code: price.productCode,
            name: goods(price),
            hasState: price.state ? 'yes' : 'no',
            state: price.newState ? intl.formatMessage(message('settings.inventory.states.new')) : price.state,
            onDate: formatDate(price.onDate, format),
            available: figure(price.available),
            requested: figure(price.requested),
            missing: figure(price.missing),
            hasStock: /^-|^0(\.0+)?$/.test(price.available) ? 'no' : 'yes',
            hasFrom: price.enoughFrom ? 'yes' : 'no',
            enoughFrom: price.enoughFrom && formatDate(price.enoughFrom, format),
            issueDate: formatDate(price.issueDate, format),
            receipt: price.receiptByDate ? 'byDate' : 'fromReceipt',
          })
        }
        case 'sales.price_change_not_allowed':
          return intl.formatMessage(message('refusalFacts.sales.price_change_not_allowed'), {
            product: price.productName,
            list: price.listName,
            // A unit price: every decimal the server sent.
            price: showTyped(price.listPrice, format),
          })
        case 'sales.discount_change_not_allowed':
          return intl.formatMessage(message('refusalFacts.sales.discount_change_not_allowed'), {
            product: price.productName,
            code: price.productCode,
          })
        case 'sales.price_list_missing':
          return intl.formatMessage(message('refusal.sales.price_list_missing'))
        case 'sales.price_list_change_not_allowed':
          return intl.formatMessage(message('refusalFacts.sales.price_list_change_not_allowed'), { list: price.listName })
        case 'sales.price_not_in_list':
          return intl.formatMessage(message('refusalFacts.sales.price_not_in_list'), {
            product: price.productName,
            list: price.listName,
            code: price.productCode,
            date: formatDate(price.on, format),
          })
        case 'sales.price_below_minimum':
          return intl.formatMessage(message('refusalFacts.sales.price_below_minimum'), {
            productName: price.productName,
            hasCode: price.productCode ? 'yes' : 'no',
            productCode: price.productCode,
            lowestPrice: showTyped(price.lowestPrice, format),
          })
        case 'inventory.counted_since':
          return intl.formatMessage(message('refusalFacts.inventory.counted_since'), {
            code: price.productCode,
            name: price.productName,
            date: formatDate(price.countedOn, format),
          })
        case 'inventory.opened_since':
          return intl.formatMessage(message('refusalFacts.inventory.opened_since'), {
            code: price.productCode,
            name: price.productName,
            date: formatDate(price.openedOn, format),
          })
        case 'identity.period_closed':
        case 'inventory.cancel_period_closed':
        case 'sales.credit_note_period_closed':
          return intl.formatMessage(message(`refusalFacts.${price.code}`), { date: formatDate(price.closedUntil, format) })
        case 'payments.till_not_enough':
          return intl.formatMessage(
            message(price.available === undefined ? 'refusalFacts.payments.till_not_enough.unseen' : 'refusalFacts.payments.till_not_enough'),
            {
              shop: price.shopName,
              amount: priceMoney(price.amount, price.currency, format),
              available: price.available && priceMoney(price.available, price.currency, format),
            },
          )
        case 'payments.before_start_date':
          return intl.formatMessage(message('refusalFacts.payments.before_start_date'), { date: formatDate(price.startDate, format) })
        case 'payments.start_has_earlier_rows':
        case 'payments.till_earlier_than_company':
          return intl.formatMessage(message(`refusalFacts.${price.code}`), { date: formatDate(price.earliest, format) })
        case 'sales.credit_note_date_before_last':
          return intl.formatMessage(
            message(price.lastNumber ? 'refusalFacts.sales.credit_note_date_before_last.numbered' : 'refusalFacts.sales.credit_note_date_before_last'),
            { date: formatDate(price.lastDate, format), number: price.lastNumber },
          )
        case 'sales.issue_date_before_last':
          return intl.formatMessage(
            message(price.lastNumber ? 'refusalFacts.sales.issue_date_before_last.numbered' : 'refusalFacts.sales.issue_date_before_last'),
            { date: formatDate(price.lastDate, format), number: price.lastNumber },
          )
        case 'sales.exemption_basis_missing':
          return intl.formatMessage(message('refusalFacts.sales.exemption_basis_missing'), { rows: price.rows })
        case 'sales.customer_invalid':
          return intl.formatMessage(message('refusalFacts.sales.customer_invalid'), { name: price.customerName })
        case 'sales.order_quantity_exceeded':
          return intl.formatMessage(message('refusalFacts.sales.order_quantity_exceeded'), {
            product: price.productName,
            holds: formatTrimmedQuantity(price.holds, format),
            left: formatTrimmedQuantity(price.left, format),
          })
        case 'sales.retail_buyer_other_shop':
        case 'sales.retail_buyer_not_offered':
        case 'payments.retail_buyer_no_debt':
        case 'payments.retail_buyer_no_advance':
          return intl.formatMessage(message(`refusalFacts.${price.code}`), { name: price.customerName })
        case 'sales.invoice_customer_off':
          return intl.formatMessage(message('refusalFacts.sales.invoice_customer_off'), {
            name: price.customerName,
            fromOrder: price.fromOrder ? 'yes' : 'no',
          })
        case 'sales.retail_payment_date_invalid':
          return intl.formatMessage(
            message(price.from === price.to ? 'refusalFacts.sales.retail_payment_date_invalid.day' : 'refusalFacts.sales.retail_payment_date_invalid'),
            { from: formatDate(price.from, format), to: formatDate(price.to, format) },
          )
        case 'payments.retail_buyer_full_amount_required':
          return intl.formatMessage(message('refusalFacts.payments.retail_buyer_full_amount_required'), {
            amount: currency ? priceMoney(price.owed, currency, format) : showTyped(price.owed, format),
          })
        case 'sales.sale_date_out_of_range':
          return intl.formatMessage(message('refusalFacts.sales.sale_date_out_of_range'), {
            saleDate: formatDate(price.saleDate, format),
            issueDate: formatDate(price.issueDate, format),
            latestSaleDate: formatDate(price.latestSaleDate, format),
          })
        case 'sales.date_too_far':
          // Every faulty date in its own sentence (decision 174).
          return (['orderDate', 'issueDate', 'saleDate', 'dueDate'] as const)
            .flatMap((field) => {
              const date = price[field]
              if (!date) return []
              return intl.formatMessage(message('refusalFacts.sales.date_too_far'), {
                field,
                date: formatDate(date, format),
                latest: formatDate(price.latestDate, format),
              })
            })
            .join(' ')
        case 'payments.amount_mark':
          return intl.formatMessage(
            message(price.fraction ? 'refusalFacts.payments.amount_mark' : 'refusalFacts.payments.amount_mark.whole'),
            { typed: price.typed, whole: price.whole, fraction: price.fraction ? formatQuantity(price.fraction, format) : '' },
          )
        case 'payments.opening_advance_in_use': {
          // The invoices it paid and the days it was given back: both stand in the way, so both are said.
          const { advance, customer, invoices, givenBackOn = [] } = price
          if (invoices.length + givenBackOn.length === 0) return intl.formatMessage(message('refusal.payments.opening_advance_in_use'))
          return [
            invoices.length > 0 &&
              intl.formatMessage(message('refusalFacts.payments.opening_advance_in_use'), {
                advance,
                customer,
                invoices: invoices.join(', '),
                count: invoices.length,
              }),
            givenBackOn.length > 0 &&
              intl.formatMessage(message('refusalFacts.payments.opening_advance_in_use.givenBack'), {
                advance,
                customer,
                dates: givenBackOn.map((date) => formatDate(date, format)).join(', '),
              }),
          ]
            .filter(Boolean)
            .join(' ')
        }
        case 'payments.opening_advance_other_customer':
          return intl.formatMessage(message('refusalFacts.payments.opening_advance_other_customer'), {
            advance: price.advance,
            customer: price.customer,
            invoice: price.invoice,
            invoiceCustomer: price.invoiceCustomer,
          })
        case 'payments.opening_advance_cash_right':
          return intl.formatMessage(message('refusalFacts.payments.opening_advance_cash_right'), {
            advance: price.advance,
            customer: price.customer,
          })
        case 'payments.opening_advance_exceeds_left': {
          const { advance, customer, invoice } = price
          if (invoice === undefined) {
            // Money given back: the cash it may not be given in is said with the amount.
            const above = intl.formatMessage(message('refusalFacts.payments.opening_advance_exceeds_left.back'), { advance, customer })
            return price.cashRefused
              ? `${above} ${intl.formatMessage(message('refusalFacts.payments.opening_advance_cash_right'), { advance, customer })}`
              : above
          }
          return intl.formatMessage(
            message(
              price.aboveInvoice
                ? 'refusalFacts.payments.opening_advance_exceeds_left.both'
                : 'refusalFacts.payments.opening_advance_exceeds_left',
            ),
            { advance, customer, invoice },
          )
        }
        case 'payments.opening_advance_exceeds_invoice':
          return intl.formatMessage(message('refusalFacts.payments.opening_advance_exceeds_invoice'), {
            advance: price.advance,
            customer: price.customer,
            invoice: price.invoice,
          })
        case 'payments.cash_above_taken':
          return intl.formatMessage(
            message(/^0+(\.0+)?$/.test(price.most) ? 'refusalFacts.payments.cash_above_taken.none' : 'refusalFacts.payments.cash_above_taken'),
            { most: priceMoney(price.most, price.currency, format) },
          )
        case 'ledger.account_unknown':
          return intl.formatMessage(message('refusalFacts.ledger.account_unknown'), { account: price.account })
        case 'sales.price_list_currency':
          return intl.formatMessage(message('refusalFacts.sales.price_list_currency'), {
            listCurrency: price.listCurrency,
            baseCurrency: price.baseCurrency,
          })
        case 'sales.price_date_not_allowed':
          return intl.formatMessage(
            message(price.from === price.to ? 'refusalFacts.sales.price_date_not_allowed.day' : 'refusalFacts.sales.price_date_not_allowed'),
            {
              from: formatDate(price.from, format),
              to: formatDate(price.to, format),
              hasDate: price.date ? 'yes' : 'no',
              date: price.date && formatDate(price.date, format),
            },
          )
      }
    }

    if (code === undefined) return null
    const key = CODE_KEYS.map((prefix) => `${prefix}.${code}`).find((id) => Object.hasOwn(en, id))
    return key === undefined ? null : intl.formatMessage(message(key as MessageKey))
  }
  return worded
}

/**
 * A failure as a document screen shows it (GH #814): the sentence, and apart from it the next step and what support needs.
 * `alone` marks a sentence that is never put inside a longer one.
 */
export type Said = { text: string; items?: string[]; next?: string; reference?: string; alone?: true; screen?: FixScreen }

/** The codes whose refusal is fixed on one settings screen. */
const FIXED_ON: Partial<Record<string, FixScreen>> = { 'sales.seller_tax_id_missing': 'settings.company' }

/**
 * What support needs to find a failure: `code · id` (no code part when the sentence already prints it, or the answer had none),
 * from the problem's validated trace id only. Undefined when the answer carried no valid id. Plain text, never a link.
 */
function supportReference(cause: unknown, codeShown = false): string | undefined {
  const id = traceIdOfCause(cause)
  if (id === undefined) return undefined
  const code = (cause as { code?: unknown }).code
  return typeof code === 'string' && !codeShown ? `${code} · ${id}` : id
}

/** The same at the end of a sentence, ` [code · id]`, for the screens that have one line to say it all. */
export function referenceOf(cause: unknown, codeShown = false): string {
  const reference = supportReference(cause, codeShown)
  return reference === undefined ? '' : ` [${reference}]`
}

export const inlineRefusal = ({ text, reference }: Said): string => (reference === undefined ? text : `${text} [${reference}]`)

/**
 * Refusals that leave open whether the command was done: "The payment was not recorded: …" around one would say the opposite of
 * its own sentence.
 */
const ALONE: ReadonlySet<string> = new Set(['idempotency.key_used'])

/** A failure put inside a longer sentence ("The document was not posted: …"): what goes with it stays apart. */
export const inSentence = (said: Said, sentence: (reason: string) => string): Said =>
  said.alone ? said : { ...said, text: sentence(said.text) }

/** The server's own words and, when it sent one, its code: what a support ticket needs for a refusal this bundle cannot word. */
function untranslated({ message: title, code }: ProblemError, fields: readonly string[]): string {
  return [title, ...fields, ...(code === undefined ? [] : [`(${code})`])].join(' ')
}

/**
 * A refusal's headline: the app's own sentence where the problem's code (or its facts) has one, else the server's English title
 * and the code.
 */
export function useProblemTitle(): (problem: ProblemError) => string {
  const intl = useIntl()
  const translated = useTranslatedProblem()
  return (problem) => {
    const said = translated(problem)
    if (said !== null) return (typeof said === 'string' ? said : [said.text, ...said.items, ...(said.next ? [said.next] : [])].join(' ')) + referenceOf(problem)
    // A 5xx without a code is the framework's: its title can be an exception's name.
    if (problem.status >= 500 && problem.code === undefined) return intl.formatMessage(message('problem.generic')) + referenceOf(problem)
    return untranslated(problem, []) + referenceOf(problem, true)
  }
}

/**
 * The headline of whatever a request threw: a refusal in the app language, a 403 as the missing right (`forbidden` is the
 * screen's own sentence for it), and no answer as just that.
 */
export function useReason(forbidden: MessageKey = 'inventory.forbidden'): (cause: unknown) => string {
  const intl = useIntl()
  const title = useProblemTitle()
  return (cause) => {
    if (cause instanceof ForbiddenError) return intl.formatMessage(message(forbidden))
    return cause instanceof ProblemError ? title(cause) : plainReason(intl, cause)
  }
}

/**
 * A refusal in full: the app's own sentence where there is one, which already says what the field messages would, else the
 * server's title, its field messages and the code. What support needs comes apart from the sentence.
 */
export function useProblemDetail(): (problem: ProblemError, unit?: string | null, currency?: string) => Said {
  const intl = useIntl()
  const translated = useTranslatedProblem()
  return (problem, unit, currency) => {
    const said = translated(problem, unit, currency)
    if (said !== null) {
      const alone = problem.code !== undefined && ALONE.has(problem.code)
      const words = typeof said === 'string' ? { text: said } : said
      const screen = problem.code === undefined ? undefined : FIXED_ON[problem.code]
      return { ...words, reference: supportReference(problem), ...(alone ? { alone } : {}), ...(screen ? { screen } : {}) }
    }
    if (problem.status >= 500 && problem.code === undefined) {
      return { text: intl.formatMessage(message('problem.generic')), reference: supportReference(problem) }
    }
    const fields = Object.values(problem.errors).flat()
    // With field messages the user fixes the input: no reference number beside them.
    return { text: untranslated(problem, fields), reference: fields.length === 0 ? supportReference(problem, true) : undefined }
  }
}
