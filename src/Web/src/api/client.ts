import type { AnalysisDefinition } from '../state/analysisState'
import type {
  ConnectionProfile,
  ExportStatus,
  MemberSearchResponse,
  ModelMetadata,
  ProblemDetails,
  QueryResult,
  ReferenceQueryResult,
  SavedAnalysis,
  SavedAnalysisSummary,
} from './types'

// Base path per docs/architecture/API_CONTRACTS.md. No caller ever supplies a raw
// server/catalog string; every call below only ever sends an authorized connection id
// that came back from GET /connections.
const API_BASE = '/api/v1'

export class ApiError extends Error {
  readonly status: number
  readonly problem: ProblemDetails | undefined

  constructor(status: number, problem: ProblemDetails | undefined) {
    super(problem?.code ?? `Request failed with status ${status}`)
    this.status = status
    this.problem = problem
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${API_BASE}${path}`, {
    ...init,
    headers: {
      Accept: 'application/json',
      ...init?.headers,
    },
  })

  if (!response.ok) {
    let problem: ProblemDetails | undefined
    try {
      problem = (await response.json()) as ProblemDetails
    } catch {
      problem = undefined
    }
    throw new ApiError(response.status, problem)
  }

  return (await response.json()) as T
}

// POST /queries per docs/architecture/API_CONTRACTS.md "Query request": sends only the
// canonical semantic AnalysisDefinition (object IDs, typed filter values) plus
// stateRevision/runMode/culture — never DAX, never a table/column name outside an object
// ID already authorized by GET /models/{modelId}/metadata.
export function runQuery(
  stateRevision: number,
  analysis: AnalysisDefinition,
  correlationId: string,
  culture: string | undefined,
  signal: AbortSignal,
): Promise<QueryResult> {
  return request<QueryResult>('/queries', {
    method: 'POST',
    signal,
    headers: {
      'Content-Type': 'application/json',
      'X-Correlation-Id': correlationId,
    },
    body: JSON.stringify({
      stateRevision,
      analysis,
      runMode: 'interactive',
      culture,
    }),
  })
}

// POST /queries/{correlationId}/cancel: best-effort only (docs/architecture/
// API_CONTRACTS.md). The response body is empty (202 Accepted), so this bypasses the
// generic request() helper's JSON parsing. Fire-and-forget from the caller's
// perspective; failures here are intentionally swallowed by callers since the in-flight
// request's own AbortController already stops the browser side regardless of
// server-side cancellation.
export async function cancelQuery(correlationId: string): Promise<void> {
  await fetch(`${API_BASE}/queries/${encodeURIComponent(correlationId)}/cancel`, { method: 'POST' })
}

export function getConnections(): Promise<ConnectionProfile[]> {
  return request<ConnectionProfile[]>('/connections')
}

export function getModelMetadata(modelId: string): Promise<ModelMetadata> {
  return request<ModelMetadata>(`/models/${encodeURIComponent(modelId)}/metadata`)
}

export function runReferenceQuery(modelId: string): Promise<ReferenceQueryResult> {
  return request<ReferenceQueryResult>(`/models/${encodeURIComponent(modelId)}/reference-query`, {
    method: 'POST',
  })
}

// POST /models/{modelId}/members/search per docs/architecture/API_CONTRACTS.md ("Bounded
// typed member page"). Sends only an already-authorized semantic objectId (from
// GET /models/{modelId}/metadata) plus free search text and a requested page size — never
// a table/column name constructed by the caller.
export function searchMembers(
  modelId: string,
  objectId: string,
  searchText: string | undefined,
  take: number,
  signal?: AbortSignal,
): Promise<MemberSearchResponse> {
  return request<MemberSearchResponse>(`/models/${encodeURIComponent(modelId)}/members/search`, {
    method: 'POST',
    signal,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ objectId, searchText: searchText || null, take }),
  })
}

// Save/open/rename/duplicate/delete with ETag (TASK-0014, docs/architecture/
// API_CONTRACTS.md, AC-12). Every function below sends only the caller's own
// already-authorized AnalysisDefinition (object IDs, typed filter values) -- never DAX or
// result rows -- and an opaque id/ETag the server itself issued; there is no path here
// that lets the caller name someone else's analysis by anything other than an id it
// already legitimately holds (ownership/IDOR enforcement is entirely server-side, see
// AnalysesController's doc comment).

export function listSavedAnalyses(signal?: AbortSignal): Promise<SavedAnalysisSummary[]> {
  return request<SavedAnalysisSummary[]>('/analyses', { signal })
}

export function getSavedAnalysis(id: string, signal?: AbortSignal): Promise<SavedAnalysis> {
  return request<SavedAnalysis>(`/analyses/${encodeURIComponent(id)}`, { signal })
}

export function createSavedAnalysis(name: string, analysis: AnalysisDefinition): Promise<SavedAnalysis> {
  return request<SavedAnalysis>('/analyses', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name, analysis }),
  })
}

// ifMatchETag MUST be the eTag last received for this id (from create/get/update/list);
// a stale value is rejected by the server with a 409 ANALYSIS_CONFLICT ApiError, never
// silently overwritten.
export function updateSavedAnalysis(
  id: string,
  name: string,
  analysis: AnalysisDefinition,
  ifMatchETag: string,
): Promise<SavedAnalysis> {
  return request<SavedAnalysis>(`/analyses/${encodeURIComponent(id)}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', 'If-Match': ifMatchETag },
    body: JSON.stringify({ name, analysis }),
  })
}

export function duplicateSavedAnalysis(id: string, name: string): Promise<SavedAnalysis> {
  return request<SavedAnalysis>(`/analyses/${encodeURIComponent(id)}/duplicate`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name }),
  })
}

// CSV/XLSX exports (TASK-0015, AC-13, docs/architecture/API_CONTRACTS.md "POST /exports").
// Sends only the caller's own already-authorized AnalysisDefinition (object IDs, typed
// filter values) -- never DAX -- plus the requested format; re-runs the exact same
// server-side validate/compile/execute/transform pipeline as runQuery, under the caller's
// own identity, so the exported file reflects the same RLS/OLS-authorized crosstab.
export function createExport(
  analysis: AnalysisDefinition,
  format: 'csv' | 'xlsx',
  name: string | undefined,
): Promise<ExportStatus> {
  return request<ExportStatus>('/exports', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ analysis, format, name: name || null }),
  })
}

// GET /exports/{id}/download: the response body is a binary file, not JSON, so this
// bypasses the generic request() helper. Returns the raw Blob plus the file name the
// server chose (from its own sanitized Content-Disposition header) so the caller never
// has to derive a name itself.
export async function downloadExport(id: string): Promise<{ blob: Blob; fileName: string }> {
  const response = await fetch(`${API_BASE}/exports/${encodeURIComponent(id)}/download`)

  if (!response.ok) {
    let problem: ProblemDetails | undefined
    try {
      problem = (await response.json()) as ProblemDetails
    } catch {
      problem = undefined
    }
    throw new ApiError(response.status, problem)
  }

  const disposition = response.headers.get('Content-Disposition') ?? ''
  const match = /filename="([^"]*)"/.exec(disposition)
  const fileName = match?.[1] || 'export'
  const blob = await response.blob()
  return { blob, fileName }
}

// The response body is empty (204 No Content) on success, so this bypasses the generic
// request() helper's JSON parsing, the same reason cancelQuery does above.
export async function deleteSavedAnalysis(id: string, ifMatchETag?: string): Promise<void> {
  const response = await fetch(`${API_BASE}/analyses/${encodeURIComponent(id)}`, {
    method: 'DELETE',
    headers: ifMatchETag ? { 'If-Match': ifMatchETag } : undefined,
  })

  if (!response.ok) {
    let problem: ProblemDetails | undefined
    try {
      problem = (await response.json()) as ProblemDetails
    } catch {
      problem = undefined
    }
    throw new ApiError(response.status, problem)
  }
}
