import { useId } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

type Props = { value: string; disabled: boolean; onChange: (comment: string) => void }

/** The comment of an order or invoice. It stays as typed once the invoice is posted, hence the hint. */
export function CommentField({ value, disabled, onChange }: Props) {
  const intl = useIntl()
  const hint = useId()
  return (
    <div className="comment-field">
      <label>
        {intl.formatMessage(message('form.field.comment'))}
        <textarea
          rows={2}
          maxLength={1000}
          value={value}
          disabled={disabled}
          aria-describedby={hint}
          onChange={(event) => onChange(event.target.value)}
        />
      </label>
      {/* Outside the label, so it describes the field and is not part of its name. */}
      <small id={hint} className="muted">
        {intl.formatMessage(message('form.field.comment.hint'))}
      </small>
    </div>
  )
}
