import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router";
import { ApiError } from "../../api/httpClient";
import {
  ticketsApi,
  ticketStatuses,
  ticketStatusLabels,
  type Ticket,
  type TicketStatus,
} from "../../api/ticketsApi";
import { ErrorMessage, Spinner } from "../../components/StatusMessage";

// Each result remembers which query it answers, so a newer query shows "loading" (derived, not set in the effect).
type LoadState =
  | { status: "error"; message: string; query: string }
  | { status: "success"; tickets: Ticket[]; query: string }
  | { status: "loading" };

// /tickets: problems the assistants handed to a person (create_support_ticket tool), newest first. The status filter
// lives in the URL (?status=Open). The team replies by email; here they track the work.
export function TicketsPage() {
  const [params, setParams] = useSearchParams();
  const status = (params.get("status") ?? "") as TicketStatus | "";
  const [loaded, setLoaded] = useState<LoadState>({ status: "loading" });
  const [reloadKey, setReloadKey] = useState(0);
  const [actionError, setActionError] = useState<string | null>(null);
  const [savingId, setSavingId] = useState<string | null>(null);

  const query = JSON.stringify([status, reloadKey]);
  const state: LoadState =
    "query" in loaded && loaded.query === query
      ? loaded
      : { status: "loading" };

  useEffect(() => {
    const controller = new AbortController();
    ticketsApi
      .list(status || undefined, controller.signal)
      .then((tickets) => setLoaded({ status: "success", tickets, query }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        setLoaded({
          status: "error",
          message:
            error instanceof ApiError ? error.message : "Unexpected error.",
          query,
        });
      });
    return () => controller.abort();
  }, [status, query]);

  function setStatusFilter(value: string) {
    setParams((current) => {
      const next = new URLSearchParams(current);
      if (value) next.set("status", value);
      else next.delete("status");
      return next;
    });
  }

  async function changeStatus(ticket: Ticket, next: TicketStatus) {
    setSavingId(ticket.id);
    setActionError(null);
    try {
      await ticketsApi.changeStatus(ticket.id, next);
      setReloadKey((k) => k + 1); // the ticket may leave the filtered list
    } catch (error) {
      setActionError(
        error instanceof ApiError
          ? error.message
          : "Could not change the status.",
      );
    } finally {
      setSavingId(null);
    }
  }

  return (
    <section>
      <div className="page-header">
        <h1>Tickets</h1>
      </div>
      <p className="muted">
        Problems your assistants handed to your team: the customer was told the
        reference and that you will reply by email. Switch it on per assistant
        with "Can create support tickets".
      </p>

      <div className="card filters">
        <label>
          Status
          <select
            value={status}
            onChange={(e) => setStatusFilter(e.target.value)}
          >
            <option value="">Any status</option>
            {ticketStatuses.map((s) => (
              <option key={s} value={s}>
                {ticketStatusLabels[s]}
              </option>
            ))}
          </select>
        </label>
      </div>
      {actionError && <ErrorMessage message={actionError} />}

      {state.status === "loading" && <Spinner label="Loading tickets…" />}
      {state.status === "error" && (
        <ErrorMessage
          message={state.message}
          onRetry={() => setReloadKey((k) => k + 1)}
        />
      )}
      {state.status === "success" && state.tickets.length === 0 && (
        <div className="card empty-state">
          <p>{status ? "No tickets with this status." : "No tickets yet."}</p>
        </div>
      )}
      {state.status === "success" && state.tickets.length > 0 && (
        <table className="card table">
          <thead>
            <tr>
              <th>Ticket</th>
              <th>Customer</th>
              <th>Problem</th>
              <th>Status</th>
            </tr>
          </thead>
          <tbody>
            {state.tickets.map((t) => (
              <tr key={t.id}>
                <td>
                  <strong>{t.reference}</strong>
                  <div className="muted small">
                    {new Date(t.createdAtUtc).toLocaleString()}
                  </div>
                  <div className="muted small">
                    {t.channel === "Playground" ? (
                      <span className="badge badge-test">Test</span>
                    ) : null}{" "}
                    {t.assistantName ?? "Deleted assistant"}
                  </div>
                </td>
                <td>
                  {t.customerName}
                  <div className="muted small">
                    <a
                      href={`mailto:${t.customerEmail}?subject=${encodeURIComponent(`${t.reference}: ${t.subject}`)}`}
                    >
                      {t.customerEmail}
                    </a>
                  </div>
                </td>
                <td>
                  <strong>{t.subject}</strong>
                  <div className="ticket-description">{t.description}</div>
                  {t.conversationId && (
                    <Link
                      className="small"
                      to={`/conversations/${t.conversationId}`}
                    >
                      View conversation
                    </Link>
                  )}
                </td>
                <td>
                  <select
                    aria-label={`Status of ${t.reference}`}
                    value={t.status}
                    disabled={savingId === t.id}
                    onChange={(e) =>
                      void changeStatus(t, e.target.value as TicketStatus)
                    }
                  >
                    {ticketStatuses.map((s) => (
                      <option key={s} value={s}>
                        {ticketStatusLabels[s]}
                      </option>
                    ))}
                  </select>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
