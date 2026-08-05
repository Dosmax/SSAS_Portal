import http from "node:http"
import { defineConfig } from "vitest/config"
import react from "@vitejs/plugin-react"

// Phase 0 dev proxy only, matching src/Api/Properties/launchSettings.json ("http"
// profile, http://localhost:5042). Production serves the API and static assets behind
// the same origin/IIS site (docs/architecture/DEPLOYMENT.md), so this proxy is
// dev-only and never encodes a real deployment topology.
//
// Negotiate/NTLM is a multi-round handshake (401 challenge -> WWW-Authenticate ->
// re-request with a token -> success) that must happen on one TCP connection. The
// default proxy agent opens a fresh connection per request, so the API sees each leg
// of the handshake as an unrelated anonymous connection and rejects the token leg
// with 400 (confirmed against a real browser round trip, see src/Web/README.md).
// `keepAlive` + `maxSockets: 1` forces every proxied request onto the same socket so
// the handshake actually completes.
const negotiateSafeAgent = new http.Agent({ keepAlive: true, maxSockets: 1 })

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      "/api": {
        target: "http://localhost:5042",
        changeOrigin: true,
        agent: negotiateSafeAgent,
      },
    },
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./src/test/setup.ts"],
    css: true,
    restoreMocks: true,
  },
})
