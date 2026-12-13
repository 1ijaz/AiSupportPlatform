import { useEffect, useRef, useState } from 'react'
import { chatLimits, type ChatTurn, type StreamEvent } from '../../api/playgroundApi'

export interface ChatMessageView<TDone> {
  id: number
  role: 'user' | 'assistant'
  content: string
  // Assistant messages only: streaming → done | stopped | error
  status?: 'streaming' | 'done' | 'stopped' | 'error'
  error?: string
  done?: TDone // the "done" event's payload (stats, sources)
  tools?: ToolUse[] // tools the assistant used for this reply (Phase 9)
}

export interface ToolUse {
  label: string
  name?: string
}

// A chat conversation that streams replies: keeps the messages, passes the history to `stream` (the playground sends
// it all, since the model is stateless; the customer chat sends only the newest message, because the server stores
// its conversations), appends tokens as they arrive, and supports Stop. Leaving the page aborts a running answer.
export function useStreamingChat<TDone>(
  stream: (history: ChatTurn[], signal: AbortSignal) => AsyncIterable<StreamEvent<TDone>>,
  describeError: (err: unknown) => string,
) {
  const [messages, setMessages] = useState<ChatMessageView<TDone>[]>([])
  const [streaming, setStreaming] = useState(false)
  const abortRef = useRef<AbortController | null>(null)
  const nextId = useRef(1)

  useEffect(() => {
    return () => abortRef.current?.abort()
  }, [])

  const update = (id: number, change: (m: ChatMessageView<TDone>) => ChatMessageView<TDone>) =>
    setMessages((all) => all.map((m) => (m.id === id ? change(m) : m)))

  async function send(text: string) {
    const content = text.trim()
    if (!content || streaming) return

    const userMessage: ChatMessageView<TDone> = { id: nextId.current++, role: 'user', content }
    const replyId = nextId.current++
    // Send the conversation so far (successful turns only) plus the new message, capped to the server's limit.
    // Failed/empty replies would only confuse the model.
    const history: ChatTurn[] = [...messages, userMessage]
      .filter((m) => m.role === 'user' || (m.status !== 'error' && m.content))
      .map((m) => ({ role: m.role, content: m.content }))
      .slice(-chatLimits.maxMessages)

    setMessages((all) => [...all, userMessage, { id: replyId, role: 'assistant', content: '', status: 'streaming' }])
    setStreaming(true)
    const controller = new AbortController()
    abortRef.current = controller

    try {
      for await (const event of stream(history, controller.signal)) {
        if (event.type === 'delta') update(replyId, (m) => ({ ...m, content: m.content + event.text }))
        else if (event.type === 'tool')
          update(replyId, (m) => ({ ...m, tools: [...(m.tools ?? []), { label: event.text, name: event.tool }] }))
        else if (event.type === 'error') update(replyId, (m) => ({ ...m, status: 'error', error: event.message }))
        else update(replyId, (m) => ({ ...m, status: 'done', done: event }))
      }
    } catch (err) {
      if (controller.signal.aborted) update(replyId, (m) => ({ ...m, status: 'stopped' }))
      // Errors before the stream starts (503 AI unavailable, 429 too many requests…) arrive here as ApiError.
      else update(replyId, (m) => ({ ...m, status: 'error', error: describeError(err) }))
    } finally {
      setStreaming(false)
      abortRef.current = null
    }
  }

  return {
    messages,
    streaming,
    send,
    stop: () => abortRef.current?.abort(),
    clear: () => setMessages([]),
    // Shows messages from earlier (a stored conversation the customer comes back to).
    restore: (earlier: Omit<ChatMessageView<TDone>, 'id'>[]) =>
      setMessages(earlier.map((m) => ({ ...m, id: nextId.current++ }))),
  }
}

// What to show while a reply has no text yet: the latest tool at work ("Checking the order…"), else the fallback.
export function waitingText(message: { tools?: ToolUse[] }, fallback: string) {
  const tool = message.tools?.at(-1)
  return tool ? `${tool.label}…` : fallback
}
