import { useState } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { useWindowState } from '../components/windowContext'
import { PrintNotices } from '../documents/PrintNotices'
import { usePrintSheet, type PaperState } from '../documents/usePrintSheet'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { message, type MessageKey } from '../i18n/locale'
import { useCompanyHead } from '../settings/useCompanyHead'
import { useCompanyDate } from '../today'
import { CountPrint } from './CountPrint'
import { useCountGoods } from './useCountGoods'

/** Asks which warehouse is counted, and prints its count sheet. Nothing is saved. */
export function CountSheetDialog({ warehouse: chosen, onClose }: { warehouse?: { id: string; name: string }; onClose: () => void }) {
  const intl = useIntl()
  const { shown } = useWindowState()
  const text = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const [warehouse, setWarehouse] = useState(chosen ?? { id: '', name: '' })
  const { goods, state: read, readAgain } = useCountGoods(warehouse.id)
  const date = useCompanyDate()
  const company = useCompanyHead()
  const state: PaperState =
    read === 'failed' || date.error ? 'failed' : read === 'ready' && date.today && company ? 'ready' : 'loading'
  const empty = read === 'ready' && goods.length === 0
  const job = usePrintSheet({
    enabled: warehouse.id !== '' && !empty,
    state,
    readAgain: () => {
      if (read === 'failed') readAgain()
      if (date.error) date.retry()
    },
  })

  // In a window that is not on screen the dialog waits (GH #477).
  if (!shown) return null

  return (
    <>
      <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && onClose()}>
        <Modal className="modal">
          <Dialog className="modal-dialog count-sheet">
            <Heading slot="title">{text('count.sheet')}</Heading>
            <p className="muted">{text('count.sheet.about')}</p>
            <div className="field">
              <span>{text('form.field.warehouse')}</span>
              <WarehouseSelect
                ariaLabel={text('form.field.warehouse')}
                value={warehouse.id}
                label={warehouse.name}
                activeOnly
                inputProps={{ placeholder: text('form.select.warehouse') }}
                onChange={(id, name) => setWarehouse({ id, name })}
              />
            </div>
            {empty && <p role="status">{text('count.sheet.empty', { warehouse: warehouse.name })}</p>}
            <PrintNotices job={job} />
            <div className="modal-actions">
              <Button className="journal-button primary" isDisabled={!warehouse.id || empty || job.waiting} onPress={job.print}>
                {text('reports.print')}
              </Button>
              <Button className="journal-button" onPress={onClose}>
                {text('form.close')}
              </Button>
            </div>
          </Dialog>
        </Modal>
      </ModalOverlay>
      {job.printedAt && state === 'ready' && company && (
        <CountPrint goods={goods} warehouse={warehouse.name} date={date.today} company={company} printedAt={job.printedAt} />
      )}
    </>
  )
}
