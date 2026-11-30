import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The backend URL during development. The proxy below forwards to it.
const apiTarget = 'http://localhost:5080'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // DEV PROXY: the browser only ever talks to the Vite server (localhost:5173).
    // Requests starting with /api or /health are forwarded by Vite to ASP.NET Core.
    // Because the browser sees a single origin, no CORS configuration is needed in
    // development. It also lets us use relative URLs like "/api/system/info" in code.
    // Later, streaming AI responses (Server-Sent Events) will flow through this same proxy.
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true },
      '/health': { target: apiTarget, changeOrigin: true },
    },
  },
})
