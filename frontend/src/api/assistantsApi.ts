import { httpClient } from './httpClient'

// Mirrors Features/Assistants/AssistantContracts.cs and the limits in Domain/Assistant.cs.
export const assistantLimits = {
  name: 100,
  description: 500,
  welcomeMessage: 500,
  systemInstructions: 4000,
  webSearchDomains: 10,
} as const

export interface AssistantRequest {
  name: string
  description: string | null
  welcomeMessage: string
  systemInstructions: string
  isActive: boolean
  canCreateTickets: boolean
  canRequestRefunds: boolean
  canSearchWeb: boolean
  webSearchDomains: string[]
}

export interface AssistantSummary {
  id: string
  name: string
  description: string | null
  isActive: boolean
  updatedAtUtc: string
}

export interface Assistant extends AssistantSummary {
  welcomeMessage: string
  systemInstructions: string
  canCreateTickets: boolean
  canRequestRefunds: boolean
  canSearchWeb: boolean
  webSearchDomains: string[]
  publicKey: string
  createdAtUtc: string
}

export const assistantsApi = {
  list: (signal?: AbortSignal) => httpClient.get<AssistantSummary[]>('/api/assistants', signal),
  get: (id: string, signal?: AbortSignal) =>
    httpClient.get<Assistant>(`/api/assistants/${encodeURIComponent(id)}`, signal),
  create: (request: AssistantRequest) => httpClient.post<Assistant>('/api/assistants', request),
  update: (id: string, request: AssistantRequest) =>
    httpClient.put<Assistant>(`/api/assistants/${encodeURIComponent(id)}`, request),
  delete: (id: string) => httpClient.delete(`/api/assistants/${encodeURIComponent(id)}`),
}
