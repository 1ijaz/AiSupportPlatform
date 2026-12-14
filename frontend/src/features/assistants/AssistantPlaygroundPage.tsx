import { useEffect, useRef, useState, type KeyboardEvent, type SubmitEvent } from 'react'
import { Link, useParams } from 'react-router'
import { assistantsApi, type Assistant } from '../../api/assistantsApi'
import { ApiError } from '../../api/httpClient'
import { chatLimits, playgroundApi, type PlaygroundDone } from '../../api/playgroundApi'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { MessageText } from '../chat/MessageText'
import { SourceList } from '../chat/SourceList'
import { useStreamingChat, waitingText } from '../chat/useStreamingChat'
import { StatusBadge } from './AssistantsListPage'

// "Test my assistant": chat with your own assistant (draft or active) before customers can.
// Replies STREAM in token by token over Server-Sent Events, so you see text after the first token
// instead of waiting for the whole answer, which matters a lot when the model runs on a CPU.
// Under each answer: the knowledge base excerpts it was given (scores; the cited ones highlighted) and speed stats.
export function AssistantPlaygroundPage() {
  const { id } = useParams()
  return <Playground key={id} assistantId={id!} />
}

function Playground({ assistantId }: Readonly<{ assistantId: string }>) {
  const [assistant, setAssistant] = useState<Assistant | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [input, setInput] = useState('')
  const bottomRef = useRef<HTMLDivElement>(null)
  const chat = useStreamingChat<PlaygroundDone>(
    (history, signal) => playgroundApi.stream(assistantId, history, signal),
    messageOf,
  )

  useEffect(() => {
    const controller = new AbortController()
    assistantsApi
      .get(assistantId, controller.signal)
      .then(setAssistant)
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        setLoadError(err instanceof ApiError && err.status === 404 ? 'This assistant does not exist.' : messageOf(err))
      })
    return () => controller.abort()
  }, [assistantId])

  // Keep the newest text in view while it streams in.
  // Block body on purpose (found by testing): an arrow without braces RETURNS scrollIntoView's result,
  // which recent Chrome versions make a Promise, and React treats any returned value as a cleanup function.
  useEffect(() => {
    bottomRef.current?.scrollIntoView({ block: 'end' })
  }, [chat.messages])

  // Takes the text explicitly: on Enter it comes from the textarea itself, because the `input` state may not have
  // re-rendered yet after very fast typing or pasting (found by the browser test).
  function send(text: string) {
    if (!text.trim() || chat.streaming) return
    void chat.send(text)
    setInput('')
  }

  function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    send(input)
  }

  // Enter sends, Shift+Enter makes a new line (the usual chat convention).
  function handleKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      send(event.currentTarget.value)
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
        Private test chat: only you see it, and nothing is saved. Change the instructions or the knowledge base, then
        test again.
      </p>

      <div className="card chat-log" aria-live="polite">
        {/* What a customer would see first. Shown only; the model gets its context from the system prompt. */}
        <div className="bubble bubble-assistant">{assistant.welcomeMessage}</div>
        {chat.messages.map((m) => (
          <div key={m.id} className={`bubble bubble-${m.role}${m.status === 'error' ? ' bubble-error' : ''}`}>
            {m.content ? (
              m.role === 'assistant' ? <MessageText text={m.content} /> : m.content
            ) : (
              m.status === 'streaming' && <span className="typing">{waitingText(m, 'Thinking…')}</span>
            )}
            {m.status === 'streaming' && m.content && <span className="cursor" aria-hidden="true" />}
            {m.status === 'stopped' && <div className="bubble-meta">Stopped.</div>}
            {m.tools && m.tools.length > 0 && (
              <div className="bubble-meta">Tools used: {m.tools.map((t) => t.name ?? t.label).join(', ')}</div>
            )}
            {m.status === 'error' && <div className="bubble-meta">⚠ {m.error}</div>}
            {m.done && (
              <>
                <SourceList
                  emptyText="No document excerpts were used."
                  items={m.done.sources.map((s) => ({
                    key: String(s.number),
                    label: `[${s.number}]`,
                    fileName: s.fileName,
                    detail: `part ${s.chunkIndex + 1} · ${s.score.toFixed(2)}${s.cited ? ' · cited' : ''}`,
                    dimmed: !s.cited,
                  }))}
                />
                <div className="bubble-meta">{formatStats(m.done)}</div>
              </>
            )}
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
        {chat.streaming ? (
          <button type="button" onClick={chat.stop}>
            Stop
          </button>
        ) : (
          <button type="submit" className="primary" disabled={!input.trim()}>
            Send
          </button>
        )}
      </form>
      {chat.messages.length > 0 && !chat.streaming && (
        <button type="button" className="link-button" onClick={chat.clear}>
          Clear conversation
        </button>
      )}
    </section>
  )
}

// e.g. "qwen3.5:2b · 4.2 s · 9.5 tokens/s": speed is THE number to watch for CPU inference.
function formatStats({ model, durationMs, outputTokens }: PlaygroundDone): string {
  const seconds = durationMs / 1000
  const parts = [model ?? 'model', `${seconds.toFixed(1)} s`]
  if (outputTokens && seconds > 0) parts.push(`${(outputTokens / seconds).toFixed(1)} tokens/s`)
  return parts.join(' · ')
}

function messageOf(err: unknown): string {
  return err instanceof ApiError ? err.message : 'Unexpected error.'
}
