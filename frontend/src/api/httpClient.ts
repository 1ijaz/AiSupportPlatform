// ─────────────────────────────────────────────────────────────────────────────
// The single place where the frontend makes HTTP calls.
// Components never call fetch() directly. They call typed functions in src/api/*.ts,
// which use this client. That's why adding JWT auth (Chunk 2.5) only touched THIS file:
// the token is attached here once, instead of in every component.
// ─────────────────────────────────────────────────────────────────────────────

// Empty in development (relative URLs go through the Vite proxy).
// Set VITE_API_BASE_URL in .env.production if the API is hosted elsewhere.
const baseUrl = import.meta.env.VITE_API_BASE_URL ?? ''

/**
 * Error thrown for any failed API call, so the UI can show one consistent message.
 * `status` is 0 when the server could not be reached at all (API not running, network down).
 * `fieldErrors` holds per-field validation messages from a 400 ValidationProblemDetails,
 * keyed by field name in camelCase (e.g. { email: ["This email is already registered."] }).
 */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string[]>

  constructor(message: string, status: number, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

/**
 * ASP.NET Core returns errors as "ProblemDetails" JSON (RFC 9457):
 * { "title": "...", "detail": "...", "status": 400 }. Validation failures add
 * "errors": { "Email": ["..."] } (ValidationProblemDetails).
 */
interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

// ── Auth hooks, wired up by AuthProvider ────────────────────────────────────
// The client doesn't import the auth module (that would be a circular dependency).
// Instead AuthProvider registers two callbacks here: where to get the token, and
// what to do when the server says the token is no longer valid.
let getAccessToken: () => string | null = () => null
let onUnauthorized: () => void = () => {}

export function configureAuth(options: { getAccessToken: () => string | null; onUnauthorized: () => void }) {
  getAccessToken = options.getAccessToken
  onUnauthorized = options.onUnauthorized
}

// Sends a request and turns every failure into ApiError. Shared by JSON calls and the SSE stream.
async function send(path: string, init: RequestInit = {}, accept = 'application/json'): Promise<Response> {
  const token = getAccessToken()
  const headers = new Headers(init.headers)
  headers.set('Accept', accept)
  // JSON bodies are strings. For FormData (file uploads) we must NOT set Content-Type: the browser sets
  // "multipart/form-data; boundary=..." itself, and the boundary is what separates the parts.
  if (typeof init.body === 'string') headers.set('Content-Type', 'application/json')
  // "Bearer <token>" is how the JwtBearer middleware on the server finds the token.
  if (token) headers.set('Authorization', `Bearer ${token}`)

  let response: Response
  try {
    response = await fetch(`${baseUrl}${path}`, { ...init, headers })
  } catch (error) {
    // An aborted request is not a failure. Let callers recognise and ignore it.
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('Cannot reach the server. Is the backend API running?', 0)
  }

  // We SENT a token and the server rejected it: expired, or signed with an old key.
  // (A 401 without a token, e.g. wrong password on login, is handled by the caller instead.)
  if (response.status === 401 && token) onUnauthorized()

  if (!response.ok) {
    let message = `Request failed (${response.status} ${response.statusText})`
    let fieldErrors: Record<string, string[]> = {}
    try {
      const problem = (await response.json()) as ProblemDetails
      message = problem.detail ?? problem.title ?? message
      fieldErrors = camelCaseKeys(problem.errors ?? {})
    } catch {
      // Body wasn't JSON (e.g. the Vite proxy's 502 page when the API is down). Keep the default message.
    }
    // The dev proxy answers 502/504 when the backend isn't running. Make that obvious.
    if (response.status === 502 || response.status === 504) {
      message = 'Cannot reach the server. Is the backend API running?'
    }
    throw new ApiError(message, response.status, fieldErrors)
  }

  return response
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await send(path, init)
  // 204 No Content (e.g. after DELETE) has no body to parse.
  if (response.status === 204) return undefined as T
  return (await response.json()) as T
}

/**
 * POSTs JSON and reads the response as SERVER-SENT EVENTS, yielding each event's parsed JSON payload
 * as soon as it arrives. (The browser's EventSource can't do this: it only supports GET, without a body
 * or an Authorization header.)
 *
 * SSE wire format: events are separated by a blank line; each has one or more "data: ..." lines.
 * Network chunks don't respect event boundaries, so we buffer and only parse complete events.
 * Errors BEFORE the stream starts (404, 503...) throw ApiError like any other call.
 */
async function* postStream<TEvent>(path: string, body: unknown, signal?: AbortSignal): AsyncGenerator<TEvent> {
  // Accept BOTH: the event stream on success, ProblemDetails JSON when it fails before streaming (404, 503).
  const response = await send(
    path,
    { method: 'POST', body: JSON.stringify(body), signal },
    'text/event-stream, application/problem+json',
  )
  if (!response.body) throw new ApiError('The server returned an empty stream.', response.status)

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  let buffer = ''
  try {
    while (true) {
      const { value, done } = await reader.read()
      if (done) break
      buffer += value.replaceAll('\r\n', '\n')

      let boundary: number
      while ((boundary = buffer.indexOf('\n\n')) >= 0) {
        const rawEvent = buffer.slice(0, boundary)
        buffer = buffer.slice(boundary + 2)
        const data = rawEvent
          .split('\n')
          .filter((line) => line.startsWith('data:'))
          .map((line) => line.slice(5).trimStart())
          .join('\n')
        if (data) yield JSON.parse(data) as TEvent
      }
    }
  } finally {
    // Runs on normal end, on error, and when the consumer stops early (e.g. the user pressed Stop).
    reader.releaseLock()
  }
}

// Server field names are PascalCase ("Email"); our form fields are camelCase ("email").
function camelCaseKeys(errors: Record<string, string[]>): Record<string, string[]> {
  return Object.fromEntries(
    Object.entries(errors).map(([key, value]) => [key.charAt(0).toLowerCase() + key.slice(1), value]),
  )
}

export const httpClient = {
  get: <T>(path: string, signal?: AbortSignal, headers?: HeadersInit) =>
    request<T>(path, { method: 'GET', signal, headers }),
  post: <T>(path: string, body: unknown, signal?: AbortSignal) =>
    request<T>(path, { method: 'POST', body: JSON.stringify(body), signal }),
  put: <T>(path: string, body: unknown, signal?: AbortSignal) =>
    request<T>(path, { method: 'PUT', body: JSON.stringify(body), signal }),
  delete: (path: string, signal?: AbortSignal) => request<void>(path, { method: 'DELETE', signal }),
  postForm: <T>(path: string, form: FormData, signal?: AbortSignal) =>
    request<T>(path, { method: 'POST', body: form, signal }),
  postStream,
}
