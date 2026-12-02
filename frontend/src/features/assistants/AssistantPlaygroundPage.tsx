import { useEffect, useRef, useState, type KeyboardEvent, type SubmitEvent } from 'react'
import { Link, useParams } from 'react-router'
import { assistantsApi, type Assistant } from '../../api/assistantsApi'
import { ApiError } from '../../api/httpClient'
import { chatLimits, playgroundApi, type ChatTurn } from '../../api/playgroundApi'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { StatusBadge } from './AssistantsListPage'

interface Stats {
  model: string | null
  durationMs: number
  outputTokens: number | null
}

interface UiMessage {
  id: number
  role: 'user' | 'assistant'
  content: string
  // Assistant messages only: streaming → done | stopped | error
  status?: 'streaming' | 'done' | 'stopped' | 'error'
  error?: string
  stats?: Stats
}

// "Test my assistant": chat with your own assistant (draft or active) before customers can.
// Replies STREAM in token by token over Server-Sent Events, so you see text after the first token
// instead of waiting for the whole answer, which matters a lot when the model runs on a CPU.
export function AssistantPlaygroundPage() {
  const { id } = useParams()
  return <Playground key={id} assistantId={id!} />
}

function Playground({ assistantId }: Readonly<{ assistantId: string }>) {
  const [assistant, setAssistant] = useState<Assistant | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [messages, setMessages] = useState<UiMessage[]>([])
  const [input, setInput] = useState('')
  const [streaming, setStreaming] = useState(false)
  const abortRef = useRef<AbortController | null>(null)
  const nextId = useRef(1)
  const bottomRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const controller = new AbortController()
    assistantsApi
      .get(assistantId, controller.signal)
      .then(setAssistant)
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        setLoadError(err instanceof ApiError && err.status === 404 ? 'This assistant does not exist.' : messageOf(err))
      })
    return () => {
      controller.abort()
      abortRef.current?.abort() // leaving the page stops a running answer
    }
  }, [assistantId])

  // Keep the newest text in view while it streams in.
  // Block body on purpose (found by testing): an arrow without braces RETURNS scrollIntoView's result,
  // which recent Chrome versions make a Promise, and React treats any returned value as a cleanup function.
  useEffect(() => {
    bottomRef.current?.scrollIntoView({ block: 'end' })
  }, [messages])

  const update = (id: number, change: (m: UiMessage) => UiMessage) =>
    setMessages((all) => all.map((m) => (m.id === id ? change(m) : m)))

  async function send(text: string) {
    const content = text.trim()
    if (!content || streaming) return

    const userMessage: UiMessage = { id: nextId.current++, role: 'user', content }
    const replyId = nextId.current++
    // The model is stateless: send the conversation so far (successful turns only) plus the new message,
    // capped to the server's limit. Failed/empty replies would only confuse it.
    const history: ChatTurn[] = [...messages, userMessage]
      .filter((m) => m.role === 'user' || (m.status !== 'error' && m.content))
      .map((m) => ({ role: m.role, content: m.content }))
      .slice(-chatLimits.maxMessages)

    setMessages((all) => [...all, userMessage, { id: replyId, role: 'assistant', content: '', status: 'streaming' }])
    setInput('')
    setStreaming(true)
    const controller = new AbortController()
    abortRef.current = controller

    try {
      for await (const event of playgroundApi.stream(assistantId, history, controller.signal)) {
        if (event.type === 'delta') update(replyId, (m) => ({ ...m, content: m.content + event.text }))
        else if (event.type === 'done')
          update(replyId, (m) => ({
            ...m,
            status: 'done',
            stats: { model: event.model, durationMs: event.durationMs, outputTokens: event.outputTokens },
          }))
        else update(replyId, (m) => ({ ...m, status: 'error', error: event.message }))
      }
    } catch (err) {
      if (controller.signal.aborted) update(replyId, (m) => ({ ...m, status: 'stopped' }))
      // 503 "AI service unavailable" (Ollama not running, model missing) arrives here as ApiError.
      else update(replyId, (m) => ({ ...m, status: 'error', error: messageOf(err) }))
    } finally {
      setStreaming(false)
      abortRef.current = null
    }
  }

  function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    void send(input)
  }

  // Enter sends, Shift+Enter makes a new line (the usual chat convention).
  function handleKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      void send(input)
    }
  }

  if (loadError)
    return (
      <section>
        <ErrorMessage message={loadError} />
        <p>
          <Link to="/assistants">Back to assistants</Link>
        </p>
      </section>
    )
  if (!assistant) return <Spinner label="Loading assistant…" />

  return (
    <section className="playground">
      <p>
        <Link to={`/assistants/${assistant.id}`}>← {assistant.name}</Link>
      </p>
      <div className="page-header start">
        <h1>Test “{assistant.name}”</h1>
        <StatusBadge active={assistant.isActive} />
      </div>
      <p className="muted small">
        Private test chat: only you see it, and nothing is saved. Change the instructions in the editor, then test
        again.
      </p>

      <div className="card chat-log" aria-live="polite">
        {/* What a customer would see first. Shown only; the model gets its context from the system prompt. */}
        <div className="bubble bubble-assistant">{assistant.welcomeMessage}</div>
        {messages.map((m) => (
          <div key={m.id} className={`bubble bubble-${m.role}${m.status === 'error' ? ' bubble-error' : ''}`}>
            {m.content || (m.status === 'streaming' ? <span className="typing">Thinking…</span> : null)}
            {m.status === 'streaming' && m.content && <span className="cursor" aria-hidden="true" />}
            {m.status === 'stopped' && <div className="bubble-meta">Stopped.</div>}
            {m.status === 'error' && <div className="bubble-meta">⚠ {m.error}</div>}
            {m.status === 'done' && m.stats && <div className="bubble-meta">{formatStats(m.stats)}</div>}
          </div>
        ))}
        <div ref={bottomRef} />
      </div>

      <form className="chat-input" onSubmit={handleSubmit}>
        <textarea
          rows={2}
          value={input}
          maxLength={chatLimits.maxMessageLength}
          placeholder="Ask something a customer might ask…  (Enter to send, Shift+Enter for a new line)"
          aria-label="Message"
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={handleKeyDown}
        />
        {streaming ? (
          <button type="button" onClick={() => abortRef.current?.abort()}>
            Stop
          </button>
        ) : (
          <button type="submit" className="primary" disabled={!input.trim()}>
            Send
          </button>
        )}
      </form>
      {messages.length > 0 && !streaming && (
        <button type="button" className="link-button" onClick={() => setMessages([])}>
          Clear conversation
        </button>
      )}
    </section>
  )
}

// e.g. "qwen3.5:2b · 4.2 s · 9.5 tokens/s": speed is THE number to watch for CPU inference.
function formatStats({ model, durationMs, outputTokens }: Stats): string {
  const seconds = durationMs / 1000
  const parts = [model ?? 'model', `${seconds.toFixed(1)} s`]
  if (outputTokens && seconds > 0) parts.push(`${(outputTokens / seconds).toFixed(1)} tokens/s`)
  return parts.join(' · ')
}

function messageOf(err: unknown): string {
  return err instanceof ApiError ? err.message : 'Unexpected error.'
}
