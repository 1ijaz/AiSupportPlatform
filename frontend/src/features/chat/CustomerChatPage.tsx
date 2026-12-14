import { useEffect, useRef, useState, type KeyboardEvent, type SubmitEvent } from 'react'
import { useParams } from 'react-router'
import { ApiError } from '../../api/httpClient'
import { chatLimits } from '../../api/playgroundApi'
import {
  publicChatApi,
  type PublicAssistant,
  type PublicChatDone,
  type PublicMessage,
  type PublicStreamEvent,
} from '../../api/publicChatApi'
import type { StreamEvent } from '../../api/playgroundApi'
import { Spinner } from '../../components/StatusMessage'
import { MessageText } from './MessageText'
import { SourceList } from './SourceList'
import { useStreamingChat, waitingText, type ChatMessageView } from './useStreamingChat'

// The page CUSTOMERS see: /chat/:publicKey. Standalone (no admin header or sign-in), so a business can share the link
// or, later, embed it as a widget. It talks to the anonymous public chat API; nothing about the business's setup
// (instructions, model, scores) reaches this page.
//
// Conversations are stored on the server (8.1). This browser remembers which one is its own (id + secret token, in
// localStorage per assistant), so a reload or a later visit shows the conversation and continues it.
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
  const [restoring, setRestoring] = useState(() => loadSaved(publicKey) !== null)
  // 10.3: a refund request waits for the team; their answer is added to the conversation later, so the page checks.
  const [teamPending, setTeamPending] = useState(false)
  const conversationRef = useRef<SavedConversation | null>(loadSaved(publicKey))
  const chat = useStreamingChat<PublicChatDone>(
    (history, signal) => streamAndRemember(history[history.length - 1].content, signal),
    describeError,
  )

  // Sends only the new message; takes the conversation from the "start" event (the hook only knows delta/done/error).
  async function* streamAndRemember(message: string, signal: AbortSignal): AsyncGenerator<StreamEvent<PublicChatDone>> {
    const current = conversationRef.current
    let events: AsyncIterable<PublicStreamEvent>
    try {
      events = publicChatApi.stream(
        publicKey,
        { message, conversationId: current?.id, conversationToken: current?.token },
        signal,
      )
      for await (const event of events) {
        if (event.type === 'start') {
          if (event.conversationToken) remember(publicKey, { id: event.conversationId, token: event.conversationToken })
        } else yield event
      }
    } catch (err) {
      // Our conversation is gone (deleted by the business, or the link's assistant changed): start afresh next time.
      if (current && err instanceof ApiError && err.status === 404) {
        forget(publicKey)
        throw new ApiError('This conversation is no longer available. Send your message again to start a new one.', 404)
      }
      throw err
    }
  }

  function remember(key: string, saved: SavedConversation) {
    conversationRef.current = saved
    localStorage.setItem(storageKey(key), JSON.stringify(saved))
  }

  function forget(key: string) {
    conversationRef.current = null
    localStorage.removeItem(storageKey(key))
  }

  function startNewConversation() {
    forget(publicKey)
    chat.clear()
    inputRef.current?.focus()
  }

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

  // Coming back: show the stored conversation. If it's gone (404), forget it and start fresh.
  useEffect(() => {
    const saved = conversationRef.current
    if (!saved) return
    const controller = new AbortController()
    publicChatApi
      .conversation(publicKey, saved.id, saved.token, controller.signal)
      .then((found) => {
        chat.restore(found.messages.map(toView))
        setTeamPending(found.awaitingApproval)
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        if (err instanceof ApiError && err.status === 404) forget(publicKey)
        // Other errors (server down): keep the conversation; the next message will continue it.
      })
      .finally(() => {
        if (!controller.signal.aborted) setRestoring(false)
      })
    return () => controller.abort()
    // Once per page: chat.restore and forget are stable in effect (they only set state / storage).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [publicKey])

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ block: 'end' })
  }, [chat.messages])

  // Waiting for the team (from the stored conversation, or the answer that just requested a refund): check every
  // POLL_MS until the decision is posted. Polling, not a push channel: one cheap GET, and only while something is pending.
  const awaitingTeam = !chat.streaming && (teamPending || chat.messages.at(-1)?.done?.awaitingApproval === true)
  const knownMessages = chat.messages.length
  useEffect(() => {
    const saved = conversationRef.current
    if (!awaitingTeam || !saved) return
    const controller = new AbortController()
    const timer = window.setInterval(() => {
      publicChatApi
        .conversation(publicKey, saved.id, saved.token, controller.signal)
        .then((found) => {
          if (found.messages.length > knownMessages) chat.restore(found.messages.map(toView))
          setTeamPending(found.awaitingApproval)
        })
        .catch(() => {
          // Offline for a moment: try again at the next tick.
        })
    }, POLL_MS)
    return () => {
      window.clearInterval(timer)
      controller.abort()
    }
    // chat.restore only sets state (stable in effect).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [awaitingTeam, knownMessages, publicKey])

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
  if (!assistant || restoring)
    return (
      <main className="customer-chat">
        <Spinner label="Loading chat…" />
      </main>
    )

  return (
    <main className="customer-chat">
      <div className="customer-chat-card">
        <header className="customer-chat-header">
          <div>
            <strong>{assistant.businessName}</strong>
            <span>{assistant.name}</span>
          </div>
          {chat.messages.length > 0 && (
            <button type="button" className="link-button" onClick={startNewConversation} disabled={chat.streaming}>
              New conversation
            </button>
          )}
        </header>

        <div className="customer-chat-log" aria-live="polite">
          <div className="bubble bubble-assistant">{assistant.welcomeMessage}</div>
          {chat.messages.map((m) => (
            <div key={m.id} className={`bubble bubble-${m.role}${m.status === 'error' ? ' bubble-error' : ''}`}>
              {m.content ? (
                m.role === 'assistant' ? <MessageText text={m.content} /> : m.content
              ) : (
                m.status === 'streaming' && <span className="typing">{waitingText(m, 'Typing…')}</span>
              )}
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
          {awaitingTeam && (
            <p className="awaiting-team" role="status">
              Waiting for the team's decision. This page updates automatically.
            </p>
          )}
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

const POLL_MS = 10_000

interface SavedConversation {
  id: string
  token: string
}

const storageKey = (publicKey: string) => `aisupport.chat.${publicKey}`

function loadSaved(publicKey: string): SavedConversation | null {
  try {
    const saved = JSON.parse(localStorage.getItem(storageKey(publicKey)) ?? 'null') as Partial<SavedConversation> | null
    return saved?.id && saved.token ? { id: saved.id, token: saved.token } : null
  } catch {
    return null // unreadable (edited by hand, storage disabled): just start a new conversation
  }
}

// A stored message as the chat shows it: replies keep how they ended.
function toView(m: PublicMessage): Omit<ChatMessageView<PublicChatDone>, 'id'> {
  if (m.role === 'user') return { role: 'user', content: m.content }
  if (m.outcome === 'Stopped') return { role: 'assistant', content: m.content, status: 'stopped' }
  if (m.outcome === 'Failed')
    return { role: 'assistant', content: m.content, status: 'error', error: 'This answer could not be completed.' }
  return { role: 'assistant', content: m.content, status: 'done', done: { sources: m.sources } }
}

function describeError(err: unknown): string {
  if (err instanceof ApiError && err.status === 429) return 'You are sending messages too quickly. Please wait a minute.'
  return err instanceof ApiError ? err.message : 'Something went wrong. Please try again.'
}
