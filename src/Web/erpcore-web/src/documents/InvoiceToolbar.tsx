import type { ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { OffToolbar } from '../components/OffToolbar'
import { pinnedBar } from '../components/pinnedBar'
import { SoonButton } from '../components/Soon'
import { usePhone } from '../components/usePhone'
import { message, type MessageKey } from '../i18n/locale'
import { CreateFromMenu, type CreateItem } from './CreateFromMenu'
import { FormButton } from './DocumentChrome'
import { MoreMenu, type MoreItem } from './MoreMenu'

/** Why each button cannot be used now, or null when it can. */
export type InvoiceOff = Record<'post' | 'save' | 'print' | 'preview' | 'mark' | 'create' | 'structure' | 'movements', string | null>

/** What the print button names: a return is not printed as "the invoice" (the menu calls it a return). */
const PRINTS = {
  invoice: { print: 'form.action.print', show: 'form.action.show' },
  return: { print: 'form.action.print.return', show: 'form.action.show.return' },
  price: { print: 'form.action.print.credit', show: 'form.action.show.credit' },
} as const

type Props = {
  title: string
  busy: boolean
  /** False without sales.write: there is no Save and no deletion mark (GH #1178). */
  mayWrite: boolean
  /** False without sales.post, and for a credit note the member may not post (sales.credit, sales.credit_price). */
  mayPost: boolean
  posted: boolean
  marked: boolean
  /** Money waits to be given back under the toolbar: that button is then the only yellow one on a phone. */
  moneyOwed?: boolean
  /** A posted sale still owed, for a member who may record payments: its button is the yellow one (ERPCO-1023). */
  onTakePayment?: () => void
  off: InvoiceOff
  createItems: CreateItem[]
  /** What stands above the post button on a phone: the sum (ERPCO-810) and the employee of the document (ERPCO-548). */
  above?: ReactNode
  onPostClose: () => void
  onPost: () => void
  onSave: () => void
  /** A goods return, a credit note that only lowers a price, or else the invoice. */
  paper?: keyof typeof PRINTS
  onPrint: () => void
  onPreview: () => void
  onMark: () => void
  onStructure: () => void
  onMovements: () => void
  onClose: () => void
}

/**
 * The bar of the invoice form. On a wide screen every button is in one row. On a phone the bar at the foot holds what the
 * document is for now (save and post a draft, print a posted one), "Bağla" stays beside "Daha çox", and the rest is inside
 * that menu, each with its reason when it is off (GH #820). A button that can never be used again is not drawn there.
 */
export function InvoiceToolbar(props: Props) {
  const { title, busy, mayWrite, mayPost, posted, marked, off, createItems } = props
  const paper = PRINTS[props.paper ?? 'invoice']
  const intl = useIntl()
  const phone = usePhone()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const markLabel: MessageKey = marked ? 'journal.action.unmark' : 'journal.action.markDeleted'

  const postClose = mayPost && (
    <FormButton text={text('form.action.postClose')} shortcut="postClose" primary offReason={off.post} busy={busy} onClick={props.onPostClose} />
  )
  const take = props.onTakePayment && (
    <FormButton text={text('form.action.takePayment')} primary busy={busy} onClick={props.onTakePayment} />
  )
  const save = mayWrite && <FormButton text={text('form.action.save')} shortcut="save" offReason={off.save} busy={busy} onClick={props.onSave} />
  // A phone shows the document first, with share, print and download there (GH #895).
  const print = (
    <FormButton
      text={text(phone ? paper.show : paper.print)}
      primary={phone && !props.moneyOwed && !take}
      offReason={off.print}
      busy={busy}
      onClick={props.onPrint}
    />
  )
  // With nothing to offer there is no button at all, not even a dimmed one (GH #919).
  const creates = createItems.length > 0
  const create = creates && <CreateFromMenu offReason={off.create} items={createItems} />
  const close = <FormButton text={text('form.close')} shortcut="close" onClick={props.onClose} />

  if (phone) {
    const mark: MoreItem[] = mayWrite ? [{ id: 'mark', label: markLabel, offReason: off.mark, onChoose: props.onMark }] : []
    const items: MoreItem[] = [
      ...(posted
        ? mark
        : [
            // A marked draft cannot be posted until the mark is off.
            ...(marked || !mayPost ? [] : [{ id: 'post', label: 'journal.action.post' as const, offReason: off.post, onChoose: props.onPost }]),
            { id: 'print', label: paper.print, offReason: off.print, onChoose: props.onPrint },
            { id: 'preview', label: 'form.action.preview' as const, offReason: off.preview, onChoose: props.onPreview },
          ]),
      // In the menu it is always off: what can be made is in the bar at the foot.
      ...(creates && off.create ? [{ id: 'create', label: 'form.action.basedOn' as const, offReason: off.create, onChoose: () => {} }] : []),
      { id: 'structure', label: 'structure.title', offReason: off.structure, onChoose: props.onStructure },
      { id: 'movements', label: 'form.action.more', offReason: off.movements, onChoose: props.onMovements },
      ...(posted ? [] : mark.map((item) => ({ ...item, apart: true }))),
    ]

    return (
      <div className="journal-toolbar list-toolbar phone-toolbar" role="toolbar" aria-label={title}>
        <span className="document-primary" ref={pinnedBar}>
          {posted ? (
            <>
              {take}
              {print}
              {!off.create && create}
            </>
          ) : (
            <>
              {props.above}
              {!marked && postClose}
              {save}
            </>
          )}
        </span>
        <MoreMenu items={items} busy={busy} />
        <span className="journal-toolbar-end">{close}</span>
      </div>
    )
  }

  return (
    <OffToolbar busy={busy} className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
      <span className="document-primary">
        {take}
        {postClose}
        {save}
      </span>
      {mayPost && <FormButton text={text('journal.action.post')} offReason={off.post} busy={busy} onClick={props.onPost} />}
      <span className="journal-separator" aria-hidden="true" />
      {print}
      {!posted && <FormButton text={text('form.action.preview')} offReason={off.preview} busy={busy} onClick={props.onPreview} />}
      {mayWrite && <FormButton text={text(markLabel)} offReason={off.mark} busy={busy} onClick={props.onMark} />}
      <span className="journal-toolbar-end">
        {create}
        {off.structure ? (
          <SoonButton className="journal-button" reason={off.structure}>
            {text('structure.title')}
          </SoonButton>
        ) : (
          <button type="button" className="journal-button" onClick={props.onStructure}>
            {text('structure.title')}
          </button>
        )}
        {off.movements ? (
          <SoonButton className="journal-button" reason={off.movements}>
            {text('form.action.more')}
          </SoonButton>
        ) : (
          <button type="button" className="journal-button" onClick={props.onMovements}>
            {text('form.action.more')}
          </button>
        )}
        {close}
      </span>
    </OffToolbar>
  )
}
