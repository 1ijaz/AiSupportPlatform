import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { assistantsApi, type AssistantSummary } from '../../api/assistantsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'success'; assistants: AssistantSummary[] }

export function AssistantsListPage() {
  const [state, setState] = useState<LoadState>({ status: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    assistantsApi
      .list(controller.signal)
      .then((assistants) => setState({ status: 'success', assistants }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setState({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.' })
      })
    return () => controller.abort()
  }, [reloadKey])

  return (
    <section>
      <div className="page-header">
        <h1>Assistants</h1>
        <Link className="button primary" to="/assistants/new">
          New assistant
        </Link>
      </div>

      {state.status === 'loading' && <Spinner label="Loading assistants…" />}
      {state.status === 'error' && (
        <ErrorMessage
          message={state.message}
          onRetry={() => {
            setState({ status: 'loading' })
            setReloadKey((k) => k + 1)
          }}
        />
      )}
      {state.status === 'success' && state.assistants.length === 0 && (
        <div className="card empty-state">
          <p>No assistants yet.</p>
          <p className="muted">
            An assistant answers your customers' questions. Give it a name, a welcome message and instructions,
            then activate it when it's ready.
          </p>
          <Link to="/assistants/new">Create your first assistant</Link>
        </div>
      )}
      {state.status === 'success' && state.assistants.length > 0 && (
        <table className="card table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Status</th>
              <th>Last updated</th>
            </tr>
          </thead>
          <tbody>
            {state.assistants.map((a) => (
              <tr key={a.id}>
                <td>
                  <Link to={`/assistants/${a.id}`}>{a.name}</Link>
                  {a.description && <div className="muted small">{a.description}</div>}
                </td>
                <td>
                  <StatusBadge active={a.isActive} />
                </td>
                <td className="muted">{new Date(a.updatedAtUtc).toLocaleString()}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}

export function StatusBadge({ active }: Readonly<{ active: boolean }>) {
  return <span className={`badge ${active ? 'badge-active' : 'badge-draft'}`}>{active ? 'Active' : 'Draft'}</span>
}
