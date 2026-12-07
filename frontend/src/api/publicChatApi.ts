import { httpClient } from './httpClient'
import type { ChatTurn, StreamEvent } from './playgroundApi'

// Mirrors Features/PublicChat/PublicChatController.cs: the anonymous customer chat, addressed by public key.

export interface PublicAssistant {
  name: string
  welcomeMessage: string
  businessName: string
}

// Customers only see the documents the answer cited (with the [n] numbers used in the text), nothing internal.
export interface PublicChatDone {
  sources: { fileName: string; numbers: number[] }[]
}

const base = (publicKey: string) => `/api/public/assistants/${encodeURIComponent(publicKey)}`

export const publicChatApi = {
  get: (publicKey: string, signal?: AbortSignal) => httpClient.get<PublicAssistant>(base(publicKey), signal),

  stream: (publicKey: string, messages: ChatTurn[], signal?: AbortSignal) =>
    httpClient.postStream<StreamEvent<PublicChatDone>>(`${base(publicKey)}/chat/stream`, { messages }, signal),
}
