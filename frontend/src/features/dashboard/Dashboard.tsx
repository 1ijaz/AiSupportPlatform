import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { analyticsApi, periodOptions, type AnalyticsOverview, type PeriodDays } from '../../api/analyticsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { ActivityChart } from './ActivityChart'
import { compact, describeChange, share } from './format'

type LoadState =
  | { status: 'error'; message: string; query: string }
  | { status: 'success'; data: AnalyticsOverview; query: string }
  | { status: 'loading' }

// The business's dashboard (Phase 11), on the home page. ONE request (GET /api/analytics/overview) feeds everything, and
// the period filter scopes everything below it, so the numbers always agree. The period lives in the URL (?days=7).
// While a new period loads, the previous figures stay on screen, dimmed: no spinner flash, no layout jump.
export function Dashboard() {
  const [params, setParams] = useSearchParams()
  const days = toPeriod(params.get('days'))
  const [loaded, setLoaded] = useState<LoadState>({ status: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)

  const query = JSON.stringify([days, reloadKey])
  const current = 'query' in loaded && loaded.query === query ? loaded : null
  const shown = loaded.status === 'success' ? loaded.data : null   // the latest figures, possibly of the previous period

  useEffect(() => {
    const controller = new AbortController()
    analyticsApi
      .overview(days, controller.signal)
      .then((data) => setLoaded({ status: 'success', data, query }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setLoaded({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.', query })
      })
    return () => controller.abort()
  }, [days, query])

  function setPeriod(value: string) {
    setParams((existing) => {
      const next = new URLSearchParams(existing)
      next.set('days', value)
      return next
    })
  }

  return (
    <div className="dashboard">
      <div className="filters dashboard-filters">
        <label>
          Period
          <select value={days} onChange={(e) => setPeriod(e.target.value)}>
            {periodOptions.map((d) => (
              <option key={d} value={d}>
                Last {d} days
              </option>
            ))}
          </select>
        </label>
        {shown && (
          <span className="muted small">
            {shown.from} to {shown.to} · updated {new Date(shown.generatedAtUtc).toLocaleTimeString()}
          </span>
        )}
        <button type="button" onClick={() => setReloadKey((k) => k + 1)} disabled={!current}>
          Refresh
        </button>
      </div>

      {current?.status === 'error' && (
        <ErrorMessage message={current.message} onRetry={() => setReloadKey((k) => k + 1)} />
      )}
      {!shown && current?.status !== 'error' && <Spinner label="Loading dashboard…" />}
      {shown && <Overview data={shown} stale={!current} />}
    </div>
  )
}

function Overview({ data, stale }: Readonly<{ data: AnalyticsOverview; stale: boolean }>) {
  const t = data.totals
  const period = `previous ${data.days} days`
  const attention = data.followUps.escalatedConversations + data.followUps.openTickets + data.followUps.pendingRefunds

  return (
    <div className={stale ? 'dashboard-body stale' : 'dashboard-body'} aria-busy={stale}>
      <section className="kpi-row" aria-label="Key figures">
        <StatTile
          label="Conversations"
          value={t.conversations}
          note={`${describeChange(t.conversations, t.conversationsBefore)} vs ${period} (${t.conversationsBefore})`}
        />
        <StatTile
          label="AI replies"
          value={t.aiReplies}
          note={`${describeChange(t.aiReplies, t.aiRepliesBefore)} vs ${period} (${t.aiRepliesBefore})`}
        />
        <StatTile label="Active conversations" value={t.activeConversations} note="A message in the last 24 hours" />
        <StatTile label="Customer messages" value={t.customerMessages} note={`In the last ${data.days} days`} />
      </section>

      <section className="card attention" aria-label="Needs attention">
        <strong>Needs attention</strong>
        {attention === 0 ? (
          <span className="muted">Nothing waiting for a person.</span>
        ) : (
          <ul>
            <AttentionItem count={data.followUps.escalatedConversations} label="escalated conversation" to="/conversations?status=Escalated" />
            <AttentionItem count={data.followUps.openTickets} label="open ticket" to="/tickets?status=Open" />
            <AttentionItem count={data.followUps.pendingRefunds} label="refund waiting for approval" to="/approvals" />
          </ul>
        )}
      </section>

      <ActivityChart daily={data.daily} />

      <div className="dashboard-grid">
        <section className="card" aria-labelledby="outcomes-title">
          <h2 id="outcomes-title" className="card-title">How replies ended</h2>
          {t.aiReplies === 0 ? (
            <p className="muted">No AI replies in this period.</p>
          ) : (
            <ul className="meter-list">
              <Meter icon="✓" label="Completed" tone="good" value={t.completedReplies} total={t.aiReplies} />
              <Meter icon="■" label="Stopped by customer" tone="warning" value={t.stoppedReplies} total={t.aiReplies} />
              <Meter icon="✕" label="Failed (AI unavailable)" tone="critical" value={t.failedReplies} total={t.aiReplies} />
            </ul>
          )}
        </section>

        <section className="card" aria-labelledby="assistants-title">
          <h2 id="assistants-title" className="card-title">Conversations per assistant</h2>
          {data.assistants.length === 0 ? (
            <p className="muted">
              No assistants yet. <Link to="/assistants/new">Create one</Link>.
            </p>
          ) : (
            <AssistantBars assistants={data.assistants} />
          )}
        </section>

        <section className="card" aria-labelledby="tools-title">
          <h2 id="tools-title" className="card-title">Tools used</h2>
          {data.tools.length === 0 ? (
            <p className="muted">No tool calls in this period.</p>
          ) : (
            <table className="table compact-table">
              <thead>
                <tr>
                  <th>Tool</th>
                  <th className="num">Calls</th>
                  <th className="num">Succeeded</th>
                  <th className="num">Avg time</th>
                </tr>
              </thead>
              <tbody>
                {data.tools.map((tool) => (
                  <tr key={tool.name}>
                    <td>{tool.label}</td>
                    <td className="num">{tool.calls}</td>
                    <td className="num">{share(tool.succeeded, tool.calls)}%</td>
                    <td className="num">{(tool.averageDurationMs / 1000).toFixed(1)} s</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="muted small">Includes playground tests. "Succeeded" means the tool did what was asked.</p>
        </section>

        <section className="card" aria-labelledby="knowledge-title">
          <h2 id="knowledge-title" className="card-title">Assistants and knowledge</h2>
          <dl className="info-grid">
            <dt>Assistants</dt>
            <dd>
              {data.knowledge.assistants} ({data.knowledge.activeAssistants} active)
            </dd>
            <dt>Documents</dt>
            <dd>
              {data.knowledge.readyDocuments} ready of {data.knowledge.documents}
              {data.knowledge.processingDocuments > 0 && `, ${data.knowledge.processingDocuments} processing`}
              {data.knowledge.failedDocuments > 0 && `, ${data.knowledge.failedDocuments} failed`}
            </dd>
            <dt>Searchable excerpts</dt>
            <dd>{data.knowledge.chunks.toLocaleString()}</dd>
            <dt>Conversations now</dt>
            <dd>
              {data.conversationStatus.open} open · {data.conversationStatus.resolved} resolved ·{' '}
              {data.conversationStatus.escalated} escalated
            </dd>
          </dl>
        </section>
      </div>
    </div>
  )
}

function StatTile({ label, value, note }: Readonly<{ label: string; value: number; note: string }>) {
  return (
    <div className="card stat-tile">
      <span className="stat-label">{label}</span>
      <span className="stat-value">{compact(value)}</span>
      <span className="muted small">{note}</span>
    </div>
  )
}

function AttentionItem({ count, label, to }: Readonly<{ count: number; label: string; to: string }>) {
  if (count === 0) return null
  return (
    <li>
      <Link to={to}>
        <strong>{count}</strong> {label}
        {count === 1 ? '' : 's'}
      </Link>
    </li>
  )
}

// A meter per outcome: the bar is the share of all replies; the icon + words carry the meaning, the color only repeats it.
function Meter({ icon, label, tone, value, total }: Readonly<{
  icon: string
  label: string
  tone: 'good' | 'warning' | 'critical'
  value: number
  total: number
}>) {
  const percent = share(value, total)
  return (
    <li className="meter-row">
      <span className="meter-name">
        <span className={`status-icon status-${tone}`} aria-hidden="true">
          {icon}
        </span>
        {label}
      </span>
      <span className="meter-track" aria-hidden="true">
        {value > 0 && <span className={`meter-fill status-${tone}`} style={{ width: `${Math.max(percent, 2)}%` }} />}
      </span>
      <span className="meter-figure">
        {value} <span className="muted small">({percent}%)</span>
      </span>
    </li>
  )
}

// Ranked horizontal bars, one hue: assistants compared by conversations started. The figure sits at the bar's tip;
// replies are in the row text, so nothing needs hover.
function AssistantBars({ assistants }: Readonly<{ assistants: AnalyticsOverview['assistants'] }>) {
  const max = Math.max(...assistants.map((a) => a.conversations), 1)
  return (
    <ul className="bar-list">
      {assistants.map((a) => (
        <li key={a.id} className="bar-row">
          <span className="bar-name">
            <Link to={`/assistants/${a.id}`}>{a.name}</Link>
            {!a.isActive && <span className="badge badge-draft">Draft</span>}
            <span className="muted small">{a.aiReplies} AI replies</span>
          </span>
          <span className="bar-track">
            {a.conversations > 0 && (
              <span className="bar-fill series-1-bg" style={{ width: `calc((100% - 3rem) * ${a.conversations / max})` }} />
            )}
            <span className="bar-value">{a.conversations}</span>
          </span>
        </li>
      ))}
    </ul>
  )
}

function toPeriod(value: string | null): PeriodDays {
  const days = Number(value)
  return periodOptions.includes(days as PeriodDays) ? (days as PeriodDays) : 30
}
