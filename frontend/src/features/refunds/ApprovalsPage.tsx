import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { ApiError } from '../../api/httpClient'
import {
  refundLimits,
  refundsApi,
  refundStatuses,
  refundStatusLabels,
  type Refund,
  type RefundStatus,
} from '../../api/refundsApi'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'

type LoadState =
  | { status: 'error'; message: string; query: string }
  | { status: 'success'; refunds: Refund[]; query: string }
  | { status: 'loading' }

// /approvals: HUMAN IN THE LOOP (10.3). Refunds the assistants requested wait here for a person. Approving or rejecting
// resumes the paused assistant in the background: it carries the decision out and answers the customer in their chat.
// Defaults to the queue (?status=Pending); the filter lives in the URL like on the Tickets page.
export function ApprovalsPage() {
  const [params, setParams] = useSearchParams()
  const status = (params.get('status') ?? 'Pending') as RefundStatus | ''
  const [loaded, setLoaded] = useState<LoadState>({ status: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)
  const [actionError, setActionError] = useState<string | null>(null)
  const [savingId, setSavingId] = useState<string | null>(null)
  const [notes, setNotes] = useState<Record<string, string>>({})

  const query = JSON.stringify([status, reloadKey])
  const state: LoadState = 'query' in loaded && loaded.query === query ? loaded : { status: 'loading' }

  useEffect(() => {
    const controller = new AbortController()
    refundsApi
      .list(status || undefined, controller.signal)
      .then((refunds) => setLoaded({ status: 'success', refunds, query }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setLoaded({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.', query })
      })
    return () => controller.abort()
  }, [status, query])

  function setStatusFilter(value: string) {
    setParams((current) => {
      const next = new URLSearchParams(current)
      next.set('status', value)
      return next
    })
  }

  async function decide(refund: Refund, approve: boolean) {
    const note = (notes[refund.id] ?? '').trim()
    if (!approve && !note) {
      setActionError(`Add a note for ${refund.reference}: the customer is told why it was rejected.`)
      return
    }
    setSavingId(refund.id)
    setActionError(null)
    try {
      await (approve ? refundsApi.approve(refund.id, note) : refundsApi.reject(refund.id, note))
      setReloadKey((k) => k + 1) // it leaves the "waiting" list
    } catch (error) {
      setActionError(error instanceof ApiError ? error.message : 'Could not save the decision.')
      setReloadKey((k) => k + 1) // e.g. 409: someone else decided first; show the current state
    } finally {
      setSavingId(null)
    }
  }

  return (
    <section>
      <div className="page-header">
        <h1>Approvals</h1>
      </div>
      <p className="muted">
        Refunds your assistants requested for customers. Nothing is refunded until you approve; then the assistant
        completes it and tells the customer in their chat. Switch it on per assistant with "Can request refunds".
      </p>

      <div className="card filters">
        <label>
          Status
          <select value={status} onChange={(e) => setStatusFilter(e.target.value)}>
            <option value="">Any status</option>
            {refundStatuses.map((s) => (
              <option key={s} value={s}>
                {refundStatusLabels[s]}
              </option>
            ))}
          </select>
        </label>
        {state.status === 'success' && (
          <button type="button" onClick={() => setReloadKey((k) => k + 1)}>
            Refresh
          </button>
        )}
      </div>
      {actionError && <ErrorMessage message={actionError} />}

      {state.status === 'loading' && <Spinner label="Loading refunds…" />}
      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={() => setReloadKey((k) => k + 1)} />}
      {state.status === 'success' && state.refunds.length === 0 && (
        <div className="card empty-state">
          <p>{status === 'Pending' ? 'Nothing waiting for approval.' : 'No refunds with this status.'}</p>
        </div>
      )}
      {state.status === 'success' && state.refunds.length > 0 && (
        <table className="card table">
          <thead>
            <tr>
              <th>Refund</th>
              <th>Order</th>
              <th>Reason</th>
              <th>Decision</th>
            </tr>
          </thead>
          <tbody>
            {state.refunds.map((r) => (
              <tr key={r.id} data-testid={`refund-${r.reference}`}>
                <td>
                  <strong>{r.reference}</strong>
                  <div className="muted small">{new Date(r.requestedAtUtc).toLocaleString()}</div>
                  <div className="muted small">{r.assistantName ?? 'Deleted assistant'}</div>
                </td>
                <td>
                  <strong>{r.orderNumber}</strong>
                  <div>
                    {r.amount.toFixed(2)} {r.currency}
                  </div>
                  <div className="muted small">{r.customerName ?? 'Unknown customer'}</div>
                </td>
                <td>
                  <div className="ticket-description">{r.reason}</div>
                  {r.conversationId && (
                    <Link className="small" to={`/conversations/${r.conversationId}`}>
                      View conversation
                    </Link>
                  )}
                </td>
                <td>
                  {r.status === 'Pending' ? (
                    <div className="refund-decision">
                      <input
                        type="text"
                        aria-label={`Note for ${r.reference}`}
                        placeholder="Note for the customer (required to reject)"
                        maxLength={refundLimits.note}
                        value={notes[r.id] ?? ''}
                        disabled={savingId === r.id}
                        onChange={(e) => setNotes((current) => ({ ...current, [r.id]: e.target.value }))}
                      />
                      <div className="refund-actions">
                        <button
                          type="button"
                          className="primary"
                          disabled={savingId === r.id}
                          onClick={() => void decide(r, true)}
                        >
                          Approve
                        </button>
                        <button type="button" disabled={savingId === r.id} onClick={() => void decide(r, false)}>
                          Reject
                        </button>
                      </div>
                    </div>
                  ) : (
                    <>
                      <span className={`badge badge-refund-${r.status.toLowerCase()}`}>{refundStatusLabels[r.status]}</span>
                      <div className="muted small">
                        {r.decidedBy}
                        {r.decidedAtUtc && ` · ${new Date(r.decidedAtUtc).toLocaleString()}`}
                      </div>
                      {r.decisionNote && <div className="small">“{r.decisionNote}”</div>}
                      {r.resultNote && <div className="small">{r.resultNote}</div>}
                      <div className="muted small">
                        {r.resumedAtUtc ? 'Customer informed in the chat' : 'Assistant is answering the customer…'}
                      </div>
                    </>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
