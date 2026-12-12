import { useEffect, useState, type SubmitEvent } from 'react'
import { Link, useSearchParams } from 'react-router'
import { assistantsApi, type AssistantSummary } from '../../api/assistantsApi'
import {
  conversationsApi,
  conversationStatuses,
  type ConversationStatus,
  type ConversationSummary,
  type Paged,
} from '../../api/conversationsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { ConversationStatusBadge } from './ConversationStatusBadge'

const pageSize = 20

// Each result remembers which query it answers; while a newer query is running, the page shows "loading"
// (derived during render instead of resetting state inside the effect).
type LoadState =
  | { status: 'error'; message: string; query: string }
  | { status: 'success'; result: Paged<ConversationSummary>; query: string }
  | { status: 'loading' }

// /conversations: the business's customer conversations, latest activity first. The filters live in the URL
// (?assistantId=…&status=…&q=…&page=…), so a filtered view survives a reload, can be bookmarked, and Back works.
export function ConversationsListPage() {
  const [params, setParams] = useSearchParams()
  const assistantId = params.get('assistantId') ?? ''
  const status = (params.get('status') ?? '') as ConversationStatus | ''
  const q = params.get('q') ?? ''
  const page = Math.max(1, Number(params.get('page')) || 1)

  const [loaded, setLoaded] = useState<LoadState>({ status: 'loading' })
  const [assistants, setAssistants] = useState<AssistantSummary[]>([])
  const [search, setSearch] = useState(q)
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    assistantsApi
      .list(controller.signal)
      .then(setAssistants)
      .catch(() => {
        // The filter just has fewer options; the list itself reports errors.
      })
    return () => controller.abort()
  }, [])

  const query = JSON.stringify([assistantId, status, q, page, reloadKey])
  const state: LoadState = 'query' in loaded && loaded.query === query ? loaded : { status: 'loading' }

  useEffect(() => {
    const controller = new AbortController()
    conversationsApi
      .list({ assistantId: assistantId || undefined, status: status || undefined, q: q || undefined, page, pageSize }, controller.signal)
      .then((result) => setLoaded({ status: 'success', result, query }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setLoaded({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.', query })
      })
    return () => controller.abort()
  }, [assistantId, status, q, page, query])

  // Changing a filter goes back to page 1 (page 3 of the old results means nothing for the new ones).
  function setFilter(name: string, value: string) {
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (value) next.set(name, value)
      else next.delete(name)
      next.delete('page')
      return next
    })
  }

  function setPage(next: number) {
    setParams((current) => {
      const updated = new URLSearchParams(current)
      updated.set('page', String(next))
      return updated
    })
  }

  function handleSearch(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setFilter('q', search.trim())
  }

  const filtered = Boolean(assistantId || status || q)

  return (
    <section>
      <div className="page-header">
        <h1>Conversations</h1>
      </div>

      <form className="card filters" onSubmit={handleSearch}>
        <label>
          Assistant
          <select value={assistantId} onChange={(e) => setFilter('assistantId', e.target.value)}>
            <option value="">All assistants</option>
            {assistants.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          Status
          <select value={status} onChange={(e) => setFilter('status', e.target.value)}>
            <option value="">Any status</option>
            {conversationStatuses.map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
        </label>
        <label className="grow">
          First message contains
          <input type="search" value={search} maxLength={100} onChange={(e) => setSearch(e.target.value)} />
        </label>
        <button type="submit">Search</button>
      </form>

      {state.status === 'loading' && <Spinner label="Loading conversations…" />}
      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={() => setReloadKey((k) => k + 1)} />}
      {state.status === 'success' && state.result.items.length === 0 && (
        <div className="card empty-state">
          {filtered ? (
            <p>No conversations match these filters.</p>
          ) : (
            <>
              <p>No conversations yet.</p>
              <p className="muted">
                When customers use an active assistant's chat page, their conversations appear here.
              </p>
            </>
          )}
        </div>
      )}
      {state.status === 'success' && state.result.items.length > 0 && (
        <>
          <table className="card table">
            <thead>
              <tr>
                <th>First message</th>
                <th>Assistant</th>
                <th>Status</th>
                <th>Messages</th>
                <th>Last activity</th>
              </tr>
            </thead>
            <tbody>
              {state.result.items.map((c) => (
                <tr key={c.id}>
                  <td>
                    <Link to={`/conversations/${c.id}`}>{c.preview}</Link>
                  </td>
                  <td>{c.assistantName}</td>
                  <td>
                    <ConversationStatusBadge status={c.status} />
                  </td>
                  <td>{c.messageCount}</td>
                  <td className="muted">{new Date(c.lastMessageAtUtc).toLocaleString()}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <Pager result={state.result} onPage={setPage} />
        </>
      )}
    </section>
  )
}

function Pager({ result, onPage }: Readonly<{ result: Paged<ConversationSummary>; onPage: (page: number) => void }>) {
  const pages = Math.max(1, Math.ceil(result.totalCount / result.pageSize))
  const first = (result.page - 1) * result.pageSize + 1
  const last = first + result.items.length - 1
  return (
    <div className="pager">
      <span className="muted">
        {first}–{last} of {result.totalCount}
      </span>
      <button type="button" disabled={result.page <= 1} onClick={() => onPage(result.page - 1)}>
        Previous
      </button>
      <span>
        Page {result.page} of {pages}
      </span>
      <button type="button" disabled={result.page >= pages} onClick={() => onPage(result.page + 1)}>
        Next
      </button>
    </div>
  )
}
