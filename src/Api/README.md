# SSAS Web Analysis Studio — Api (ASP.NET Core + ADOMD.NET)

> **Purpose:** Document local backend setup for this Phase 0 bootstrap.
> **Read when:** Running or extending the API locally.
> **Related:** [../../docs/architecture/BACKEND.md](../../docs/architecture/BACKEND.md), [../../docs/architecture/SECURITY.md](../../docs/architecture/SECURITY.md), [../../docs/tasks/TASK-0001-security-viability-and-bootstrap.md](../../docs/tasks/TASK-0001-security-viability-and-bootstrap.md)
> **Do not auto-load:** Application source; read specific service files instead.

Windows-only (ADOMD.NET, Windows Integrated Authentication). Run with `dotnet run
--project src/Api/SsasStudio.Api.csproj` from the repository root (`http://localhost:5042`
in Development, see `Properties/launchSettings.json`).

`appsettings.Development.json` points at the local non-production
`localhost` / `Adventure Works Internet Sales` SSAS catalog (Windows Integrated
Authentication; no credentials are stored). Copy `appsettings.Example.json` as a
starting point for a new environment.

Endpoints implemented so far are the Phase 0 viability proof only
(`GET /api/v1/connections`, `GET /api/v1/models/{modelId}/metadata`,
`POST /api/v1/models/{modelId}/reference-query`); the full `docs/architecture/API_CONTRACTS.md`
surface (saved analyses, `POST /queries`, exports) is not built yet.
