// ─────────────────────────────────────────────────────────────────────────────
// The single place where the frontend makes HTTP calls.
// Components never call fetch() directly. They call typed functions in src/api/*.ts,
// which use this client. Centralising it means that when we add JWT auth (Chunk 2.5)
// we attach the token HERE once, instead of in every component.
// ─────────────────────────────────────────────────────────────────────────────

// Empty in development (relative URLs go through the Vite proxy).
// Set VITE_API_BASE_URL in .env.production if the API is hosted elsewhere.
const baseUrl = import.meta.env.VITE_API_BASE_URL ?? ''

/**
 * Error thrown for any failed API call, so the UI can show one consistent message.
 * `status` is 0 when the server could not be reached at all (API not running, network down).
 */
export class ApiError extends Error {
  readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

/**
 * ASP.NET Core returns errors as "ProblemDetails" JSON (RFC 9457):
 * { "title": "...", "detail": "...", "status": 400 }. Chunk 1.3 makes the backend
 * use this format for ALL errors, so we read it here to get a human-readable message.
 */
interface ProblemDetails {
  title?: string
  detail?: string
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  let response: Response
  try {
    response = await fetch(`${baseUrl}${path}`, {
      ...init,
      headers: { Accept: 'application/json', ...init.headers },
    })
  } catch (error) {
    // An aborted request is not a failure. Let callers recognise and ignore it.
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('Cannot reach the server. Is the backend API running?', 0)
  }

  if (!response.ok) {
    let message = `Request failed (${response.status} ${response.statusText})`
    try {
      const problem = (await response.json()) as ProblemDetails
      message = problem.detail ?? problem.title ?? message
    } catch {
      // Body wasn't JSON (e.g. the Vite proxy's 502 page when the API is down). Keep the default message.
    }
    // The dev proxy answers 502/504 when the backend isn't running. Make that obvious.
    if (response.status === 502 || response.status === 504) {
      message = 'Cannot reach the server. Is the backend API running?'
    }
    throw new ApiError(message, response.status)
  }

  return (await response.json()) as T
}

export const httpClient = {
  get: <T>(path: string, signal?: AbortSignal) => request<T>(path, { method: 'GET', signal }),
}
