import { httpClient } from './httpClient'

// Mirrors Features/Businesses/BusinessContracts.cs.
export interface Business {
  id: string
  name: string
  createdAtUtc: string
}

export interface UpdateBusinessRequest {
  name: string
}

// No business id anywhere: the API always works on the caller's own business (from the token).
export const businessApi = {
  get: (signal?: AbortSignal) => httpClient.get<Business>('/api/business', signal),
  update: (request: UpdateBusinessRequest) => httpClient.put<Business>('/api/business', request),
}
