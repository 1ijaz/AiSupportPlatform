import { useEffect, useRef, useState, type KeyboardEvent, type SubmitEvent } from 'react'
import { useParams } from 'react-router'
import { ApiError } from '../../api/httpClient'
import { chatLimits } from '../../api/playgroundApi'
import { publicChatApi, type PublicAssistant, type PublicChatDone } from '../../api/publicChatApi'
import { Spinner } from '../../components/StatusMessage'
import { SourceList } from './SourceList'
import { useStreamingChat } from './useStreamingChat'

// The page CUSTOMERS see: /chat/:publicKey. Standalone (no admin header or sign-in), so a business can share the link
// or, later, embed it as a widget. It talks to the anonymous public chat API; nothing about the business's setup
// (instructions, model, scores) reaches this page.
export function CustomerChatPage() {
  const { publicKey } = useParams()
  return <CustomerChat key={publicKey} publicKey={publicKey!} />
}

function CustomerChat({ publicKey }: Readonly<{ publicKey: string }>) {
  const [assistant, setAssistant] = useState<PublicAssistant | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [input, setInput] = useState('')
  const bottomRef = useRef<HTMLDivElement>(null)
  const inputRef = useRef<HTMLTextAreaElement>(null)
  const chat = useStreamingChat<PublicChatDone>(
    (history, signal) => publicChatApi.stream(publicKey, history, signal),
    describeError,
  )

  useEffect(() => {
    const controller = new AbortController()
    publicChatApi
      .get(publicKey, controller.signal)
      .then((found) => {
        setAssistant(found)
        document.title = `${found.businessName} · Chat`
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        setLoadError(
          err instanceof ApiError && err.status === 404
            ? 'This chat is not available. The link may be wrong, or the assistant is switched off.'
            : describeError(err),
        )
      })
    return () => controller.abort()
  }, [publicKey])

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ block: 'end' })
  }, [chat.messages])

  // Takes the text explicitly: on Enter it comes from the textarea itself, because the `input` state may not have
  // re-rendered yet after very fast typing or pasting (found by the browser test).
  function send(text: string) {
    if (!text.trim() || chat.streaming) return
    void chat.send(text)
    setInput('')
    inputRef.current?.focus()
  }

  function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    send(input)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      send(event.currentTarget.value)
    }
  }

  if (loadError)
    return (
      <main className="customer-chat">
        <div className="customer-chat-card customer-chat-message" role="alert">
          {loadError}
        </div>
      </main>
    )
  if (!assistant)
    return (
      <main className="customer-chat">
        <Spinner label="Loading chat…" />
      </main>
    )

  return (
    <main className="customer-chat">
      <div className="customer-chat-card">
        <header className="customer-chat-header">
          <strong>{assistant.businessName}</strong>
          <span>{assistant.name}</span>
        </header>

        <div className="customer-chat-log" aria-live="polite">
          <div className="bubble bubble-assistant">{assistant.welcomeMessage}</div>
          {chat.messages.map((m) => (
            <div key={m.id} className={`bubble bubble-${m.role}${m.status === 'error' ? ' bubble-error' : ''}`}>
              {m.content || (m.status === 'streaming' ? <span className="typing">Typing…</span> : null)}
              {m.status === 'streaming' && m.content && <span className="cursor" aria-hidden="true" />}
              {m.status === 'stopped' && <div className="bubble-meta">Stopped.</div>}
              {m.status === 'error' && <div className="bubble-meta">⚠ {m.error}</div>}
              {m.done && (
                <SourceList
                  items={m.done.sources.map((s) => ({
                    key: s.fileName,
                    label: `[${s.numbers.join(', ')}]`,
                    fileName: s.fileName,
                  }))}
                />
              )}
            </div>
          ))}
          <div ref={bottomRef} />
        </div>

        <form className="chat-input customer-chat-input" onSubmit={handleSubmit}>
          <textarea
            ref={inputRef}
            rows={2}
            value={input}
            maxLength={chatLimits.maxMessageLength}
            placeholder="Type your question…"
            aria-label="Your message"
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
        <p className="customer-chat-footer">AI assistant: answers can be wrong. Check important details with the business.</p>
      </div>
    </main>
  )
}

function describeError(err: unknown): string {
  if (err instanceof ApiError && err.status === 429) return 'You are sending messages too quickly. Please wait a minute.'
  return err instanceof ApiError ? err.message : 'Something went wrong. Please try again.'
}
