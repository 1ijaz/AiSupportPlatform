import { useEffect, useRef, useState, type SubmitEvent } from 'react'
import { documentsApi, type KnowledgeSearchResponse } from '../../api/documentsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage } from '../../components/StatusMessage'

// "What would the assistant find for this question?" Shows the chunks semantic search retrieves, best first, with
// their similarity scores, and marks the ones the assistant would actually give the AI when answering. This is how you check a knowledge base BEFORE the AI answers from it: if the right text
// isn't found here, no model can answer correctly.
export function KnowledgeSearchPanel({ assistantId }: Readonly<{ assistantId: string }>) {
  const [query, setQuery] = useState('')
  const [result, setResult] = useState<KnowledgeSearchResponse | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [searching, setSearching] = useState(false)
  const inFlight = useRef<AbortController | null>(null)

  useEffect(() => () => inFlight.current?.abort(), []) // cancel on unmount

  async function search(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!query.trim()) return
    inFlight.current?.abort() // a newer search replaces an older one
    const controller = new AbortController()
    inFlight.current = controller
    setSearching(true)
    setError(null)
    try {
      setResult(await documentsApi.search(assistantId, query.trim(), 5, controller.signal))
    } catch (err) {
      if (!controller.signal.aborted) setError(err instanceof ApiError ? err.message : 'Unexpected error.')
    } finally {
      if (!controller.signal.aborted) setSearching(false)
    }
  }

  return (
    <section className="card knowledge-search" aria-labelledby="knowledge-search-title">
      <h2 id="knowledge-search-title">Test search</h2>
      <p className="muted small">
        Ask a question the way a customer would. Search matches meaning, not exact words.
      </p>
      <form className="search-form" onSubmit={(e) => void search(e)}>
        <input
          type="search"
          value={query}
          maxLength={500}
          placeholder="e.g. Can I send my shoes back?"
          aria-label="Search question"
          onChange={(e) => setQuery(e.target.value)}
        />
        <button type="submit" className="primary" disabled={searching || !query.trim()}>
          {searching ? 'Searching…' : 'Search'}
        </button>
      </form>

      {error && <ErrorMessage message={error} />}

      {result && !error && (
        <>
          <p className="muted small">{summarize(result)}</p>
          <ol className="search-results">
            {result.results.map((r) => (
              <li key={r.chunkId} className={r.usedForAnswers ? 'used' : undefined}>
                <div className="search-result-header">
                  <strong>{r.fileName}</strong>
                  <span className="muted small">chunk {r.chunkIndex + 1}</span>
                  {r.usedForAnswers && <span className="badge badge-ready">used for answers</span>}
                  <span className="score" title="Cosine similarity between the question and this chunk">
                    {r.score.toFixed(3)}
                  </span>
                </div>
                <p className="search-result-text">{r.text}</p>
              </li>
            ))}
          </ol>
        </>
      )}
    </section>
  )
}

function summarize(result: KnowledgeSearchResponse): string {
  const count = result.results.length
  if (count === 0) return 'No matching text found.'
  const used = result.results.filter((r) => r.usedForAnswers).length
  return (
    `${count} best match${count === 1 ? '' : 'es'} in ${result.durationMs} ms. ` +
    `${used} would be used for answers (top ${result.topK}, score at least ${result.minScore}).`
  )
}
