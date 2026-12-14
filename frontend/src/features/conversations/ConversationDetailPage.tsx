import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import {
  conversationsApi,
  type ConversationActivity,
  type ConversationDetail,
  type ConversationMessage,
  type ConversationStatus,
} from '../../api/conversationsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { MessageText } from '../chat/MessageText'
import { SourceList } from '../chat/SourceList'
import { ConversationStatusBadge } from './ConversationStatusBadge'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string; notFound: boolean }
  | { status: 'success'; conversation: ConversationDetail }

// /conversations/:id: one customer conversation as the business sees it: the transcript, how each reply ended
// (completed, stopped by the customer, failed), and the knowledge base excerpts behind each answer with their scores.
export function ConversationDetailPage() {
  const { id } = useParams()
  return <ConversationDetailView key={id} id={id!} />
}

function ConversationDetailView({ id }: Readonly<{ id: string }>) {
  const navigate = useNavigate()
  const [state, setState] = useState<LoadState>({ status: 'loading' })
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    conversationsApi
      .get(id, controller.signal)
      .then((conversation) => setState({ status: 'success', conversation }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        const notFound = error instanceof ApiError && error.status === 404
        setState({
          status: 'error',
          notFound,
          message: notFound
            ? 'This conversation does not exist (it may have been deleted).'
            : error instanceof ApiError
              ? error.message
              : 'Unexpected error.',
        })
      })
    return () => controller.abort()
  }, [id, reloadKey])

  async function changeStatus(status: ConversationStatus) {
    setBusy(true)
    setActionError(null)
    try {
      const updated = await conversationsApi.changeStatus(id, status)
      // Reload for StatusChangedAtUtc (and any messages the customer sent meanwhile).
      setState((s) => (s.status === 'success' ? { ...s, conversation: { ...s.conversation, status: updated.status } } : s))
      setReloadKey((k) => k + 1)
    } catch (error) {
      setActionError(error instanceof ApiError ? error.message : 'Could not change the status.')
    } finally {
      setBusy(false)
    }
  }

  async function remove() {
    if (!window.confirm('Delete this conversation? The customer will no longer see it. This cannot be undone.')) return
    setBusy(true)
    setActionError(null)
    try {
      await conversationsApi.delete(id)
      navigate('/conversations', { replace: true })
    } catch (error) {
      setActionError(error instanceof ApiError ? error.message : 'Could not delete the conversation.')
      setBusy(false)
    }
  }

  if (state.status === 'loading') return <Spinner label="Loading conversation…" />
  if (state.status === 'error')
    return (
      <section>
        <ErrorMessage
          message={state.message}
          onRetry={state.notFound ? undefined : () => setReloadKey((k) => k + 1)}
        />
        <Link to="/conversations">Back to conversations</Link>
      </section>
    )

  const c = state.conversation
  return (
    <section className="conversation-detail">
      <p>
        <Link to="/conversations">← Conversations</Link>
      </p>
      <div className="page-header">
        <h1>Conversation</h1>
        <ConversationStatusBadge status={c.status} />
      </div>
      <p className="muted">
        With <Link to={`/assistants/${c.assistantId}`}>{c.assistantName}</Link> · started{' '}
        {new Date(c.startedAtUtc).toLocaleString()} · {c.messageCount} messages
        {c.statusChangedAtUtc && <> · status changed {new Date(c.statusChangedAtUtc).toLocaleString()}</>}
      </p>

      <div className="actions">
        {c.status !== 'Resolved' && (
          <button type="button" className="primary" disabled={busy} onClick={() => void changeStatus('Resolved')}>
            Mark resolved
          </button>
        )}
        {c.status !== 'Escalated' && (
          <button type="button" disabled={busy} onClick={() => void changeStatus('Escalated')}>
            Escalate
          </button>
        )}
        {c.status !== 'Open' && (
          <button type="button" disabled={busy} onClick={() => void changeStatus('Open')}>
            Reopen
          </button>
        )}
        <button type="button" className="danger" disabled={busy} onClick={() => void remove()}>
          Delete
        </button>
      </div>
      {actionError && <ErrorMessage message={actionError} />}

      <ActivityPanel id={id} reloadKey={reloadKey} />

      <div className="card transcript" aria-label="Transcript">
        {c.messages.map((m) => (
          <Message key={m.id} message={m} />
        ))}
      </div>
    </section>
  )
}

const outcomeText: Record<string, string> = {
  Stopped: 'Stopped by the customer (or they left) before the answer was complete.',
  Failed: 'The AI failed while answering; the customer saw an error.',
}

function Message({ message: m }: Readonly<{ message: ConversationMessage }>) {
  const customer = m.role === 'Customer'
  return (
    <div className={`bubble ${customer ? 'bubble-user' : 'bubble-assistant'}${m.outcome === 'Failed' ? ' bubble-error' : ''}`}>
      {m.content ? customer ? m.content : <MessageText text={m.content} /> : <span className="typing">(no text)</span>}
      {m.outcome && outcomeText[m.outcome] && <div className="bubble-meta">{outcomeText[m.outcome]}</div>}
      {!customer && (
        <SourceList
          items={m.sources.map((s) => ({
            key: `${s.number}`,
            label: `[${s.number}]`,
            fileName: s.fileName,
            detail: `part ${s.chunkIndex + 1} · ${s.score.toFixed(2)}`,
          }))}
        />
      )}
      <div className="bubble-meta">
        {customer ? 'Customer' : 'Assistant'} · {new Date(m.createdAtUtc).toLocaleTimeString()}
      </div>
    </div>
  )
}

const toolOutcomeText: Record<string, string> = {
  Succeeded: 'Done',
  NotVerified: 'Not verified',
  Blocked: 'Blocked',
  InvalidArguments: 'Details missing',
  Repeated: 'Repeated',
  Failed: 'Failed',
  AwaitingApproval: 'Awaiting approval',
}

// 9.4: what the assistant DID in this conversation: the tool calls from the audit log (customer emails masked) and the
// support ticket it created. Hidden when there's nothing to show, or if it can't load (the transcript matters more).
function ActivityPanel({ id, reloadKey }: Readonly<{ id: string; reloadKey: number }>) {
  const [loaded, setLoaded] = useState<{ key: string; activity: ConversationActivity } | null>(null)
  const key = `${id}:${reloadKey}`

  useEffect(() => {
    const controller = new AbortController()
    conversationsApi
      .activity(id, controller.signal)
      .then((activity) => setLoaded({ key: `${id}:${reloadKey}`, activity }))
      .catch(() => {
        // Optional panel: stays hidden.
      })
    return () => controller.abort()
  }, [id, reloadKey])

  const activity = loaded?.key === key ? loaded.activity : null
  if (!activity || (activity.toolCalls.length === 0 && !activity.ticket)) return null

  return (
    <div className="card activity" aria-label="Assistant activity">
      <h2>Assistant activity</h2>
      {activity.ticket && (
        <p>
          Support ticket <strong>{activity.ticket.reference}</strong> ({activity.ticket.status}): {activity.ticket.subject}{' '}
          · <Link to="/tickets">Tickets</Link>
        </p>
      )}
      <ul className="activity-list">
        {activity.toolCalls.map((t) => (
          <li key={t.id}>
            <span className="muted small">{new Date(t.createdAtUtc).toLocaleTimeString()}</span> <strong>{t.label}</strong>{' '}
            <span className={`badge badge-outcome-${t.outcome.toLowerCase()}`}>{toolOutcomeText[t.outcome] ?? t.outcome}</span>
            {t.summary && <span> · {t.summary}</span>}
            <div className="muted small">
              <code>{t.toolName}</code> <code>{t.arguments}</code> · {t.durationMs} ms
            </div>
          </li>
        ))}
      </ul>
    </div>
  )
}
