import { httpClient } from './httpClient'

// Mirrors the backend DTO `SystemInfoResponse` (Features/Diagnostics/SystemController.cs).
// ASP.NET Core serializes PascalCase C# properties as camelCase JSON by default.
// DateTime arrives as an ISO-8601 string, not a JS Date.
export interface SystemInfo {
  name: string
  version: string
  environment: string
  serverTimeUtc: string
}

export const systemApi = {
  getInfo: (signal?: AbortSignal) => httpClient.get<SystemInfo>('/api/system/info', signal),
}
