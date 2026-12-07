// The knowledge base excerpts behind an answer (RAG), so it can be checked. The answer's text refers to them as [1], [2]…
//   playground: every excerpt the model was given, with part and score; the ones the answer cited are highlighted
//   customer chat: only the files the answer cited, with the numbers used in the text
export interface SourceItem {
  key: string
  label: string // "[1]" or "[1, 3]"
  fileName: string
  detail?: string // "part 2 · 0.71"
  dimmed?: boolean // given to the model but not cited
}

export function SourceList({ items, emptyText }: Readonly<{ items: SourceItem[]; emptyText?: string }>) {
  if (items.length === 0) return emptyText ? <div className="sources">{emptyText}</div> : null
  return (
    <div className="sources">
      Sources:
      <ul>
        {items.map((s) => (
          <li key={s.key} className={s.dimmed ? 'dimmed' : undefined}>
            <span className="source-label">{s.label}</span> {s.fileName}
            {s.detail && <span className="score"> · {s.detail}</span>}
          </li>
        ))}
      </ul>
    </div>
  )
}
