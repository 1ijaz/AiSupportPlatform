import { httpClient } from './httpClient'

// Mirror the backend DTOs in Features/Auth/AuthContracts.cs (camelCase JSON).

export interface RegisterRequest {
  businessName: string
  email: string
  password: string
}

export interface LoginRequest {
  email: string
  password: string
}

export interface CurrentUser {
  id: string
  email: string
  businessId: string
  businessName: string
}

export interface AuthResponse {
  accessToken: string
  expiresAtUtc: string // ISO-8601
  user: CurrentUser
}

export const authApi = {
  register: (request: RegisterRequest) => httpClient.post<AuthResponse>('/api/auth/register', request),
  login: (request: LoginRequest) => httpClient.post<AuthResponse>('/api/auth/login', request),
  me: (signal?: AbortSignal) => httpClient.get<CurrentUser>('/api/auth/me', signal),
}
