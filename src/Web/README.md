# SSAS Web Analysis Studio — Web (React + TypeScript + Vite)

> **Purpose:** Document local frontend setup for this Vite/React/TypeScript project.
> **Read when:** Running or extending the frontend locally.
> **Related:** [../../docs/architecture/FRONTEND.md](../../docs/architecture/FRONTEND.md), [../Api/README.md](../Api/README.md)
> **Do not auto-load:** Application source; read specific feature files instead.

`src/App.tsx` renders `AppShell` (`src/features/workspace/AppShell.tsx`): the Phase 2
workspace shell from `docs/tasks/TASK-0002-metadata-explorer-and-workspace-shell.md`
(Model Explorer, canonical analysis state with undo/redo, Rows/Columns/Context
Filters/Measures shelves). Query execution, the DAX compiler, and the crosstab grid
are not built yet (Phase 3).

The Phase 0 connectivity-proof component from
`docs/tasks/TASK-0001-security-viability-and-bootstrap.md`
(`src/features/connectionProof/ConnectionProof.tsx`) is still present but no longer
wired into `App.tsx`. It is a useful standalone diagnostic for verifying the
Negotiate/ADOMD path end to end (connections -> metadata -> the one whitelisted
reference query) independent of the workspace UI; render it temporarily from
`App.tsx` if you need that specific check.

## Running locally

Run `npm install`, then `npm run dev` (proxies `/api` to the local API at
`http://localhost:5042`, see `vite.config.ts`). Run the API separately with
`dotnet run --project ../Api/SsasStudio.Api.csproj`.

### Negotiate authentication through the Vite dev proxy — fixed

The API requires Windows Integrated Authentication (Negotiate) on every request
(`[Authorize]` plus a `FallbackPolicy` requiring an authenticated user, see
`src/Api/Program.cs`). `vite.config.ts`'s dev proxy forwards `/api/*` from the Vite
dev server (`localhost:5173`) to the API (`localhost:5042`).

Originally reproduced broken with a real headless-Chromium round trip against
`npm run dev` (2026-08-02): `GET /api/v1/connections` direct to the API returned a
clean `401` with `WWW-Authenticate: Negotiate`; the same request through the Vite
proxy returned `400` with an empty body and `connection: close`. Negotiate/NTLM needs
the same TCP connection alive across the challenge/response round trip; Vite's default
proxy agent opens a fresh connection per request, so the browser's second
(token-bearing) request arrived on a fresh connection and the API rejected it with
`400` instead of completing the handshake.

Fixed same session in `vite.config.ts`: the `/api` proxy now uses a dedicated
`http.Agent({ keepAlive: true, maxSockets: 1 })`, forcing every proxied request onto
one socket so the handshake completes. Re-verified with the same real headless-Chromium
round trip: proxied response headers now show `connection: keep-alive`, and
`GET /api/v1/connections` / `GET /api/v1/models/{modelId}/metadata` return real `200`
data through `npm run dev` with no static-build fallback needed.

## Automated tests

`npm run test` runs the unit/component/accessibility suite once (Vitest, headless
jsdom); `npm run test:watch` runs it in watch mode. Stack: Vitest +
`@testing-library/react` + `@testing-library/user-event` + `jest-axe` (decision
ADR-011, `docs/DECISION_LOG.md`; previously no frontend test runner was chosen, see
`docs/STATE.md`). Setup lives in `src/test/setup.ts` (jest-dom matchers, `jest-axe`
matcher, React Testing Library cleanup).

There is no end-to-end runner yet (`.vibe/commands.yaml` `test_e2e` is empty).

## Template origin

Scaffolded with `npm create vite@latest -- --template react-ts`. Two official Vite
plugins remain available if needed: `@vitejs/plugin-react` (uses
[Oxc](https://oxc.rs)) and `@vitejs/plugin-react-swc` (uses [SWC](https://swc.rs/)).
Lint rules are configured in `.oxlintrc.json`; see the
[Oxlint rules documentation](https://oxc.rs/docs/guide/usage/linter/rules).
