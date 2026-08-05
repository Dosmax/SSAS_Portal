# API Contracts

> **Purpose:** Define versioned endpoint responsibilities, concurrency, cancellation, and stable errors.  
> **Read when:** Adding/changing API endpoints or client integration.  
> **Related:** [ANALYSIS_STATE.md](ANALYSIS_STATE.md), [DATA_FLOW.md](DATA_FLOW.md), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Internal implementation and visual behavior.

Base path: `/api/v1`.

| Endpoint | Purpose |
|---|---|
| `GET /connections` | List application-authorized connection/model entries |
| `GET /models/{modelId}/metadata` | Security-scoped semantic metadata |
| `POST /models/{modelId}/members/search` | Bounded typed member page |
| `POST /queries` | Validate, compile, execute, transform an analysis |
| `POST /queries/{correlationId}/cancel` | Best-effort cancellation where supported |
| `GET /analyses` | List personal saved analyses |
| `POST /analyses` | Save a new semantic definition |
| `GET /analyses/{id}` | Re-authorize and open |
| `PUT /analyses/{id}` | Update with `If-Match`/ETag |
| `POST /analyses/{id}/duplicate` | Create a personal copy |
| `DELETE /analyses/{id}` | Delete owned analysis |
| `POST /exports` | Start authorized CSV/XLSX export |
| `GET /exports/{id}` | Status |
| `GET /exports/{id}/download` | Short-lived authorized download |

## Query request

```json
{
  "stateRevision": 17,
  "analysis": { "schemaVersion": 1, "modelId": "model-id" },
  "runMode": "interactive",
  "culture": "en-CA"
}
```

The full `analysis` follows [ANALYSIS_STATE.md](ANALYSIS_STATE.md).

## Query response

Contains `stateRevision`, `correlationId`, model/metadata version, elapsed stage timings, row/column axis dictionaries, typed cell values plus display text, total flags, warnings, truncation/limit information, and authorized diagnostics flags.

## Export request

```json
{
  "analysis": { "schemaVersion": 1, "modelId": "model-id", ... },
  "format": "csv",
  "name": "My Export"
}
```

The `analysis` is the same semantic `AnalysisDefinition` shape `POST /queries` accepts (see [ANALYSIS_STATE.md](ANALYSIS_STATE.md) for full structure). `format` must be exactly `"csv"` or `"xlsx"`; anything else is rejected as `INVALID_ANALYSIS`. `name` is optional (omitted or blank is auto-derived as "export") and used only to derive the downloaded file's name (sanitized before use, never trusted for authorization).

## Export response (POST and GET status)

```json
{
  "id": "550e8400-e29b-41d4-a716-446655440000",
  "name": "My Export",
  "format": "csv",
  "status": "completed",
  "createdAtUtc": "2026-08-03T14:30:00Z",
  "expiresAtUtc": "2026-08-03T14:45:00Z"
}
```

`POST /exports` returns 201 Created with the response body above. `GET /exports/{id}` returns 200 OK with the same shape. `status` is always `"completed"` (generation is synchronous inline; a failure never persists a row, only returns `EXPORT_FAILED` Problem Details). `expiresAtUtc` is 15 minutes after `createdAtUtc` (configurable via `QueryLimits.ExportDownloadTtlMinutes`).

## Export download

`GET /exports/{id}/download` returns 200 OK with `Content-Type: text/csv` or `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` (depending on the export format), `Content-Disposition: attachment; filename="..."` with a sanitized name, and the file bytes in the response body.

## Error contract

Use RFC 7807 Problem Details with stable `code`:

`MODEL_ACCESS_DENIED`, `MODEL_OBJECT_CHANGED`, `INVALID_ANALYSIS`, `QUERY_TOO_LARGE`, `QUERY_TIMEOUT`, `QUERY_CANCELLED`, `QUERY_CONCURRENCY_LIMIT` (TASK-0016: the caller has reached the per-user concurrent interactive query limit; returns HTTP 429), `SSAS_UNAVAILABLE`, `EXPORT_FAILED`, `EXPORT_NOT_FOUND` (TASK-0015: an export id that does not exist, is owned by another caller, or has expired -- all three cases produce this identical 404 response, never distinguished), `UNEXPECTED_ERROR`, `ANALYSIS_NOT_FOUND` (TASK-0014: an id that does not exist or is not owned by the caller -- both cases produce this identical response, never distinguished), `ANALYSIS_CONFLICT` (TASK-0014: a stale or missing `If-Match` on `PUT /analyses/{id}`; the response body includes the caller's own current saved state).

Errors do not reveal hidden object names, connection secrets, raw sensitive filters, or another user's identifiers.

## Concurrency/versioning

- Saved update uses ETag/row version; stale update returns 409.
- Query echoes `stateRevision`; browser discards stale responses.
- Definitions carry `schemaVersion`.
- Metadata changes return affected stable IDs and safe recovery guidance.
