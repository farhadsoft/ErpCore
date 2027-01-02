import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../../auth/AuthProvider'
import { can } from '../../auth/session'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { useDocuments } from '../../components/documentWindows'
import { ExportLinks } from '../../components/ExportLinks'
import { useFailureText } from '../../documents/useFailureText'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { formatDate } from '../../i18n/format'
import { message, type MessageKey } from '../../i18n/locale'
import type { Said } from '../../i18n/useProblemTitle'
import { CommentText } from '../../journal/CommentText'
import { PeriodPopover } from '../../journal/JournalFilters'
import type { JournalActions } from '../../journal/JournalToolbar'
import { JournalView, type JournalColumn } from '../../journal/JournalView'
import { periodRange, previousQuarterStart, type PeriodChoice } from '../../journal/period'
import type { RowState } from '../../journal/StatusMark'
import { seenCount, useJournal } from '../../journal/useJournal'
import { useMemberNames } from '../../journal/useMemberNames'
import { useCompanyToday } from '../../today'
import { deletePriceDocument, listPriceDocuments, type PriceDocumentRow, type PriceDocumentStatus } from './api'
import { PriceFileLoad } from './PriceFileLoad'
import { PRICE_FILE } from './priceFileApi'

export const STATE_OF: Record<PriceDocumentStatus, RowState> = { draft: 'draft', posted: 'posted', unposted: 'cancelled' }

const STATUS: ReadonlyArray<readonly [PriceDocumentStatus, MessageKey]> = [
  ['draft', 'sales.status.draft'],
  ['posted', 'sales.status.posted'],
  ['unposted', 'journal.status.cancelled'],
]

export function PriceSettingJournal({
  onOpen,
  onCreate,
  onCopy,
}: {
  onOpen: (id: string) => void
  onCreate: () => void
  onCopy: (id: string) => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const names = useMemberNames(true)
  const failureText = useFailureText()
  const { user } = useAuth()
  const documents = useDocuments()
  const mayLoad = can(user, 'catalog.write')
  const mayDownload = can(user, 'catalog.read') && can(user, 'reporting.export')
  const [importing, setImporting] = useState(false)
  // `null` is the list's own period: from the previous quarter with no end, because prices are prepared ahead and a document
  // dated tomorrow or last month must not drop out of it (ERPCO-1089, decision 230).
  const [chosen, setChosen] = useState<PeriodChoice | null>(null)
  const today = useCompanyToday()
  const period: PeriodChoice = chosen ?? { kind: 'range', from: previousQuarterStart(today), to: '' }
  const [status, setStatus] = useState<PriceDocumentStatus | ''>('')
  const [selected, setSelected] = useState<string | null>(null)
  const [deleting, setDeleting] = useState<PriceDocumentRow | null>(null)
  const [deleteError, setDeleteError] = useState<Said | null>(null)
  const range = periodRange(period, today)

  // The server answers the whole period at once, so the status is filtered here.
  const journal = useJournal<PriceDocumentRow>(
    JSON.stringify([range]),
    (_, signal) =>
      listPriceDocuments(range.from ?? undefined, range.to ?? undefined, signal).then((rows) => ({ rows, next: null })),
    'journal.forbidden',
  )
  const rows = status === '' ? journal.rows : journal.rows.filter((row) => row.status === status)
  const current = rows.find((row) => row.id === selected)
  const missing = t('sales.missing')
  const numberOf = (row: PriceDocumentRow) => row.number ?? t('sales.status.draft')
  const nameOf = (row: PriceDocumentRow) => row.number ?? `${t('sales.status.draft')} · ${formatDate(row.documentDate, format)}`

  const off = { kind: 'off', reason: t('journal.reason.select') } as const
  function askDelete(row: PriceDocumentRow) {
    const document = `${t('nav.document.kind.priceDocument')}, ${formatDate(row.documentDate, format)}`
    if (!documents.holdsBack('priceDocument', row.id, document)) setDeleting(row)
  }
  const actions: JournalActions = {
    create: { kind: 'live', onClick: onCreate },
    ...(mayLoad && { importFile: { kind: 'live' as const, onClick: () => setImporting(true) } }),
    open: current ? { kind: 'live', onClick: () => onOpen(current.id) } : off,
    copy: current ? { kind: 'live', label: 'priceSetting.copy', onClick: () => onCopy(current.id) } : off,
    markDeleted:
      current?.status === 'draft'
        ? { kind: 'live', label: 'priceSetting.delete', deletesDraft: true, onClick: () => askDelete(current) }
        : {
            kind: 'off',
            deletesDraft: true,
            label: 'priceSetting.delete',
            reason: current ? t('priceSetting.delete.onlyDraft') : t('journal.reason.select'),
          },
  }

  async function remove(row: PriceDocumentRow) {
    setDeleting(null)
    setDeleteError(null)
    try {
      await deletePriceDocument(row.id)
      setSelected(null)
      documents.gone('priceDocument', row.id)
    } catch (cause) {
      setDeleteError(failureText(cause))
    }
    journal.reload()
  }

  const columns: JournalColumn<PriceDocumentRow>[] = [
    { label: 'journal.column.number', cell: numberOf },
    { label: 'journal.column.date', cell: (row) => formatDate(row.documentDate, format) },
    { label: 'priceSetting.priceTypes', numeric: true, card: 'skip', cell: (row) => row.listCount },
    { label: 'priceSetting.column.products', numeric: true, card: 'skip', cell: (row) => row.productCount },
    { label: 'journal.column.responsible', card: 'skip', cell: (row) => (row.createdBy && names.get(row.createdBy)) || missing },
    { label: 'journal.column.comment', cell: (row) => (row.comment ? <CommentText text={row.comment} /> : missing) },
  ]

  const filtered = status !== '' || chosen !== null

  return (
    <>
      <JournalView
        title="nav.item.priceSetting"
        count="journal.count.documents"
        seen={status === '' ? seenCount(journal) : String(rows.length)}
        actions={actions}
        selected={current && nameOf(current)}
        filters={
          <>
            <PeriodPopover value={period} onChange={setChosen} />
            <label>
              {t('journal.filter.status')}
              <select value={status} onChange={(event) => setStatus(event.target.value as PriceDocumentStatus | '')}>
                <option value="">{t('journal.filter.statusAll')}</option>
                {STATUS.map(([value, key]) => (
                  <option key={value} value={value}>
                    {t(key)}
                  </option>
                ))}
              </select>
            </label>
          </>
        }
        exports={
          mayDownload && (
            <span className="exports" role="group" aria-label={t('priceSetting.file.download')}>
              <span className="muted">{t('priceSetting.file.download')}</span>
              <ExportLinks href={(kind) => `${PRICE_FILE}?format=${kind}`} />
            </span>
          )
        }
        columns={columns}
        rows={rows}
        rowKey={(row) => row.id}
        state={{ of: (row) => STATE_OF[row.status], legend: ['draft', 'posted', 'cancelled'] }}
        selection={{ key: selected, onSelect: (row) => setSelected(row.id), onDrop: () => setSelected(null), onOpen: (row) => onOpen(row.id) }}
        actionError={deleteError?.text}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        filtered={filtered}
        onClear={() => {
          setChosen(null)
          setStatus('')
        }}
        hint="journal.hint.open"
      />
      {importing && (
        <PriceFileLoad
          onClose={(unsure) => {
            setImporting(false)
            // A load that got no answer may have left a draft in the list.
            if (unsure) journal.reload()
          }}
          // The journal stays mounted under the draft's window, so the dialog has to go.
          onLoaded={(id) => {
            setImporting(false)
            onOpen(id)
          }}
        />
      )}
      {deleting && (
        <ConfirmDialog
          title={t('priceSetting.delete.title')}
          details={[
            [t('journal.column.date'), formatDate(deleting.documentDate, format)],
            [t('journal.column.comment'), deleting.comment],
          ]}
          message={t('priceSetting.delete.message')}
          confirmLabel={t('journal.confirm.yes')}
          cancelLabel={t('journal.confirm.no')}
          onConfirm={() => void remove(deleting)}
          onCancel={() => setDeleting(null)}
        />
      )}
    </>
  )
}
