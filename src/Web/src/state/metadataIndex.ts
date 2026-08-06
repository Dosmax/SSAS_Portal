// Builds a browsable explorer tree and an object-authorization lookup from the
// security-scoped ModelMetadata returned by GET /models/{modelId}/metadata.
// Contract: docs/ux/INTERACTIONS.md "Model Explorer", docs/architecture/ANALYSIS_STATE.md
// "Object IDs must belong to the selected model and effective metadata snapshot".
//
// SSAS already applies OLS before rows reach the API (docs/architecture/SECURITY.md);
// this module additionally never surfaces an object whose IsVisible flag is false, so a
// modeler-hidden table/column/measure is never rendered or insertable from this UI
// (never expose hidden metadata, per this slice's instructions).

import type { ModelMetadata } from "../api/types"
import type { ExplorerObjectKind, ObjectAuthorization } from "./analysisState"

export interface ExplorerLeaf {
  readonly objectId: string
  readonly kind: ExplorerObjectKind
  readonly caption: string
  readonly tableName: string
  readonly dataType: string | null
  // The physical field this leaf resolves to, `${tableName}::${columnName}` -- set for
  // "column"/"level" kinds only (TASK-0017). Drives AnalysisState's physical-key duplicate
  // guard (a Level and its underlying Column share the same physicalKey).
  readonly physicalKey?: string
  // Set for level leaves only: which hierarchy this level belongs to (tree caption/
  // grouping). Undefined for column/measure leaves.
  readonly hierarchyName?: string
  // Set for level leaves only: the underlying column's OWN objectId
  // (columnObjectId(tableName, columnName)), used to browse this level's member values via
  // the existing, unchanged column member-search path (POST /members/search) -- never a
  // level::... ID, since ColumnAuthorization/MembersController have no concept of levels.
  readonly memberSearchObjectId?: string
}

export interface ExplorerHierarchyNode {
  readonly id: string
  readonly caption: string
  readonly levels: readonly ExplorerLeaf[]
}

export interface ExplorerTableNode {
  readonly id: string
  readonly caption: string
  readonly columns: readonly ExplorerLeaf[]
  readonly measures: readonly ExplorerLeaf[]
  readonly hierarchies: readonly ExplorerHierarchyNode[]
}

export interface ExplorerIndex {
  readonly modelId: string
  readonly tables: readonly ExplorerTableNode[]
  readonly authorization: ObjectAuthorization
  readonly describe: (objectId: string) => ExplorerLeaf | undefined
}

const SEP = "::"

export function columnObjectId(tableName: string, columnName: string): string {
  return ["column", tableName, columnName].join(SEP)
}

export function measureObjectId(tableName: string, measureName: string): string {
  return ["measure", tableName, measureName].join(SEP)
}

// TASK-0017: level::TableName::HierarchyName::LevelName (4 segments). The hierarchy name
// segment is required for uniqueness, not cosmetic -- e.g. Date.Calendar.Year and
// Date.Fiscal.Year are two different levels both literally named "Year" under the same
// table, resolving to different underlying columns. Must produce byte-for-byte the same
// string as AnalysisValidator.BuildAuthorizedObjects's server-side composition
// (src/Domain/Query/AnalysisValidator.cs) -- the only contract between backend and
// frontend for levels, exactly like columnObjectId/measureObjectId today.
export function levelObjectId(tableName: string, hierarchyName: string, levelName: string): string {
  return ["level", tableName, hierarchyName, levelName].join(SEP)
}

function physicalKeyFor(tableName: string, columnName: string): string {
  return [tableName, columnName].join(SEP)
}

export function buildExplorerIndex(metadata: ModelMetadata): ExplorerIndex {
  const leaves = new Map<string, ExplorerLeaf>()
  const tables: ExplorerTableNode[] = []

  for (const table of metadata.tables) {
    if (!table.isVisible) continue

    const columns: ExplorerLeaf[] = []
    for (const column of table.columns) {
      if (!column.isVisible) continue
      const objectId = columnObjectId(table.name, column.name)
      const leaf: ExplorerLeaf = {
        objectId,
        kind: "column",
        caption: column.name,
        tableName: table.name,
        dataType: column.dataType,
        physicalKey: physicalKeyFor(table.name, column.name),
      }
      leaves.set(objectId, leaf)
      columns.push(leaf)
    }

    const measures: ExplorerLeaf[] = []
    for (const measure of table.measures) {
      if (!measure.isVisible) continue
      const objectId = measureObjectId(table.name, measure.name)
      const leaf: ExplorerLeaf = {
        objectId,
        kind: "measure",
        caption: measure.name,
        tableName: table.name,
        dataType: null,
      }
      leaves.set(objectId, leaf)
      measures.push(leaf)
    }

    const hierarchies: ExplorerHierarchyNode[] = []
    for (const hierarchy of table.hierarchies ?? []) {
      if (!hierarchy.isVisible) continue

      const levels: ExplorerLeaf[] = []
      for (const level of hierarchy.levels) {
        if (!level.isVisible) continue
        const objectId = levelObjectId(table.name, hierarchy.name, level.name)
        const leaf: ExplorerLeaf = {
          objectId,
          kind: "level",
          caption: level.name,
          tableName: table.name,
          dataType: level.dataType,
          physicalKey: physicalKeyFor(table.name, level.columnName),
          hierarchyName: hierarchy.name,
          memberSearchObjectId: columnObjectId(table.name, level.columnName),
        }
        leaves.set(objectId, leaf)
        levels.push(leaf)
      }

      if (levels.length === 0) continue
      hierarchies.push({ id: `hierarchy${SEP}${table.name}${SEP}${hierarchy.name}`, caption: hierarchy.name, levels })
    }

    if (columns.length === 0 && measures.length === 0 && hierarchies.length === 0) continue
    tables.push({ id: `table${SEP}${table.name}`, caption: table.name, columns, measures, hierarchies })
  }

  return {
    modelId: metadata.modelId,
    tables,
    authorization: { resolve: (objectId) => leaves.get(objectId) },
    describe: (objectId) => leaves.get(objectId),
  }
}

export function searchExplorerIndex(index: ExplorerIndex, query: string): ExplorerIndex {
  const trimmed = query.trim().toLowerCase()
  if (!trimmed) return index

  const tables = index.tables
    .map((table) => {
      const tableMatches = table.caption.toLowerCase().includes(trimmed)
      const filteredColumns = table.columns.filter((c) => c.caption.toLowerCase().includes(trimmed))
      const filteredMeasures = table.measures.filter((m) => m.caption.toLowerCase().includes(trimmed))
      const filteredHierarchies = table.hierarchies
        .map((hierarchy) => {
          const hierarchyMatches = hierarchy.caption.toLowerCase().includes(trimmed)
          const levels = hierarchyMatches
            ? hierarchy.levels
            : hierarchy.levels.filter((l) => l.caption.toLowerCase().includes(trimmed))
          if (levels.length === 0) return null
          return { ...hierarchy, levels }
        })
        .filter((hierarchy): hierarchy is ExplorerHierarchyNode => hierarchy !== null)

      const hasFieldMatch = filteredColumns.length > 0 || filteredMeasures.length > 0 || filteredHierarchies.length > 0

      // A table-name match keeps its children filtered to the same query whenever any
      // field also matches -- searching "sales" for the "Internet Sales" table should
      // narrow to fields that mention "sales", not dump all ~40 unrelated columns/
      // measures just because the table itself happens to match too. Only fall back to
      // every child when the table name is the SOLE match (no field matches at all), so
      // a pure table-name search still lets the user browse into that table instead of
      // it vanishing from the results entirely.
      if (!tableMatches && !hasFieldMatch) return null
      const columns = tableMatches && !hasFieldMatch ? table.columns : filteredColumns
      const measures = tableMatches && !hasFieldMatch ? table.measures : filteredMeasures
      const hierarchies = tableMatches && !hasFieldMatch ? table.hierarchies : filteredHierarchies
      return { ...table, columns, measures, hierarchies }
    })
    .filter((table): table is ExplorerTableNode => table !== null)

  return { ...index, tables }
}
