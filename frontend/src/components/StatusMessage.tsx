// Shared loading / error UI so every page handles these states the same way.
// This matters a lot once AI calls arrive: a local model on CPU can take several
// seconds to respond, and Ollama may simply not be running.

export function Spinner({ label = 'Loading…' }: { label?: string }) {
  return (
    <p className="status status-loading" role="status">
      <span className="spinner" aria-hidden="true" /> {label}
    </p>
  )
}

export function ErrorMessage({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div className="status status-error" role="alert">
      <span>{message}</span>
      {onRetry && (
        <button type="button" onClick={onRetry}>
          Retry
        </button>
      )}
    </div>
  )
}
