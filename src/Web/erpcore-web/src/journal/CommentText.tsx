/** A comment in a table cell: one line, cut off, the whole text on hover. */
export function CommentText({ text }: { text: string }) {
  return (
    <span className="journal-comment" title={text}>
      {text}
    </span>
  )
}
