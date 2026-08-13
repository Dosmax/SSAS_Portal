// Mirrors SsasStudio.Domain contracts (src/Domain). Keep these in sync manually for
// Phase 0; a generated client is a follow-up once the contracts stabilize.

import type { AnalysisDefinition } from '../state/analysisState'

// Mirrors SsasStudio.Api.Analyses.SavedAnalysisSummaryResponse/SavedAnalysisResponse
// (src/Api/Analyses/SavedAnalysisDtos.cs), docs/architecture/API_CONTRACTS.md
// GET/POST/PUT/duplicate /analyses. eTag is the same opaque value the API also sends as
// the HTTP ETag response header; it is carried in the body too so callers never need to
// read response headers just to round-trip it back as If-Match.
export interface SavedAnalysisSummary {
  id: string
  name: string
  modelId: string
  createdAtUtc: string
  updatedAtUtc: string
  eTag: string
}

export interface SavedAnalysis {
  id: string
  name: string
  analysis: AnalysisDefinition
  createdAtUtc: string
  updatedAtUtc: string
  eTag: string
}

export interface ConnectionProfile {
  id: string
  displayName: string
  server: string
  catalog: string
  authenticationMode: string
}

// Mirrors SsasStudio.Api.Contracts.Metadata.* -- the PUBLIC contract, not the server's
// internal ModelMetadata. Since TASK-0023 everything received here is usable: hidden objects
// are absent rather than flagged, so no isVisible survives on any of these types.

export interface ColumnMetadata {
  name: string
  dataType: string
  // Opaque server-computed identity of the underlying physical field, equal to the key of
  // any level that resolves to this same column. Drives the duplicate guard in
  // analysisState; the physical column name itself never reaches the browser.
  physicalKey: string
}

export interface MeasureMetadata {
  name: string
  // Additive (TASK-0003): one of the fixed lowercase vocabulary values
  // ("string","int64","double","decimal","datetime","boolean") produced by
  // SsasStudio.Infrastructure.Ssas.Metadata.TabularDataTypeMapper. Optional so older
  // fixtures/mocks that predate this field keep compiling.
  dataType?: string
  formatString?: string | null
}

// A Level is resolved to its underlying column server-side (AnalysisValidator authorizes it
// as an ordinary column reference, and ColumnAuthorization does the same for member
// browsing). dataType is copied from that resolved column at read time; the column's NAME is
// deliberately not here -- physicalKey carries its identity without disclosing it.
export interface LevelMetadata {
  name: string
  ordinal: number
  dataType: string
  physicalKey: string
}

export interface HierarchyMetadata {
  name: string
  levels: LevelMetadata[]
}

export interface TableMetadata {
  name: string
  columns: ColumnMetadata[]
  measures: MeasureMetadata[]
  // Additive (TASK-0017). Optional so older fixtures/mocks that predate this field keep
  // compiling, same convention as MeasureMetadata.dataType above.
  hierarchies?: HierarchyMetadata[]
}

export interface ModelMetadata {
  modelId: string
  cubeName: string
  tables: TableMetadata[]
  retrievedAtUtc: string
}

// Mirrors SsasStudio.Domain.Query.MemberValue/MemberSearchResponse (src/Domain/Query/
// MemberSearch.cs), docs/architecture/API_CONTRACTS.md "POST /models/{modelId}/members/
// search".
export interface MemberValue {
  key: string
  caption: string
}

export interface MemberSearchResponse {
  dataType: string
  members: MemberValue[]
  hasMore: boolean
}

export interface ReferenceQueryResult {
  columnNames: string[]
  rows: unknown[][]
  elapsed: string
}

// Matches SsasExceptionHandler's ProblemDetails shape (src/Api/ErrorHandling), plus the
// additive "errors" extension QueriesController attaches for INVALID_ANALYSIS responses
// (src/Api/Controllers/QueriesController.cs).
export interface ProblemDetails {
  type?: string
  title?: string
  status?: number
  code?: string
  correlationId?: string
  errors?: { code: string; detail: string }[]
}

// Mirrors SsasStudio.Domain.Query.QueryResult (src/Domain/Query/QueryResult.cs),
// docs/architecture/API_CONTRACTS.md "Query response".
export interface AxisFieldDescriptor {
  objectId: string
  caption: string
  dataType: string
}

export interface MeasureDescriptor {
  objectId: string
  caption: string
  dataType: string
  formatString: string | null
}

export interface AxisMember {
  values: (string | null)[]
  displayValues: (string | null)[]
  isSubtotal: boolean
  isGrandTotal: boolean
  // Positional, same length/order as values/displayValues. True exactly where SSAS rolled
  // that specific field up to a subtotal/grand-total level for this entry -- the explicit
  // signal that distinguishes a subtotal-rollup placeholder from a genuinely-null/blank
  // detail-level dimension value (both produce a null values entry, but only the former
  // sets rolledUpFields). Never infer subtotal-boundary-ness from value nullness alone;
  // see SsasStudio.Domain.Query.AxisMember's doc comment (src/Domain/Query/QueryResult.cs).
  rolledUpFields: boolean[]
}

export interface CellValue {
  raw: unknown
  display: string
  isBlank: boolean
}

// Mirrors SsasStudio.Api.Exports.ExportStatusResponse (src/Api/Exports/ExportDtos.cs),
// docs/architecture/API_CONTRACTS.md "POST /exports"/"GET /exports/{id}". `format` is
// always "csv" or "xlsx"; `status` is always "completed" (export generation is
// synchronous inline, see ExportsController's doc comment) -- there is no "pending"/
// "failed" status to poll for.
export interface ExportStatus {
  id: string
  name: string
  format: 'csv' | 'xlsx'
  status: string
  createdAtUtc: string
  expiresAtUtc: string
}

export interface QueryResult {
  stateRevision: number
  correlationId: string
  modelId: string
  fingerprint: string
  elapsed: string
  rowFields: AxisFieldDescriptor[]
  columnFields: AxisFieldDescriptor[]
  measures: MeasureDescriptor[]
  rowAxis: AxisMember[]
  columnAxis: AxisMember[]
  // Cells[rowIndex][columnIndex][measureIndex]
  cells: CellValue[][][]
  warnings: string[]
  truncatedByRowLimit: boolean
  truncatedByCellLimit: boolean
}
