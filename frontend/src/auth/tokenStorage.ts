// Where the access token lives between page loads.
//
// TRADE-OFF (see LEARNING-NOTES, Chunk 2.5):
//   • In memory only: safest against XSS, but every refresh logs you out.
//   • localStorage (our choice): survives refresh and new tabs, but any script running on our page
//     could read it, so an XSS bug would leak the token. Mitigations: React escapes rendered text,
//     we never use dangerouslySetInnerHTML with untrusted content, and tokens expire after 60 minutes.
//   • httpOnly cookie: invisible to JavaScript (best against XSS), but needs CSRF protection and
//     cookie auth on the API. A sensible production upgrade.

const storageKey = 'aisupport.auth'

export interface StoredToken {
  accessToken: string
  expiresAtUtc: string
}

export const tokenStorage = {
  load(): StoredToken | null {
    try {
      const raw = localStorage.getItem(storageKey)
      if (!raw) return null
      const token = JSON.parse(raw) as StoredToken
      // Drop expired tokens up front instead of sending a request we know will fail.
      return new Date(token.expiresAtUtc).getTime() > Date.now() ? token : (this.clear(), null)
    } catch {
      return null // storage blocked (private mode) or corrupted JSON: behave as logged out
    }
  },

  save(token: StoredToken) {
    try {
      localStorage.setItem(storageKey, JSON.stringify(token))
    } catch {
      // Storage unavailable: the session still works until the page is reloaded.
    }
  },

  clear() {
    try {
      localStorage.removeItem(storageKey)
    } catch {
      // ignore
    }
  },
}
