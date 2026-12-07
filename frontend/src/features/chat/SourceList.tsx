// The knowledge base excerpts an answer was based on (RAG). Shows where an answer came from, so it can be checked.
// The playground passes full sources (part and score, for tuning); the public chat only gets numbers and file names.
export interface SourceView {
  number: number
  fileName: string
  chunkIndex?: number
  score?: number
}

export function SourceList({ sources, emptyText }: Readonly<{ sources: SourceView[]; emptyText?: string }>) {
  if (sources.length === 0) return emptyText ? <div className="sources">{emptyText}</div> : null
  return (
    <div className="sources">
      Sources:
      <ol>
        {sources.map((s) => (
          <li key={s.number}>
            {s.fileName}
            {s.chunkIndex !== undefined && <span> (part {s.chunkIndex + 1})</span>}
            {s.score !== undefined && <span className="score"> · {s.score.toFixed(2)}</span>}
          </li>
        ))}
      </ol>
    </div>
  )
}
