// Model Explorer: search and browse security-scoped semantic objects, insert by
// pointer (double-click, drag) or keyboard (Enter, per-object action menu). A column
// (never a measure) can also expand to browse its member values -- reusing the same
// bounded/lazy/paged POST /members/search path (via useMemberSearch) the Context Filters
// member picker uses, one column expanded at a time -- and selecting a member adds the
// column to Context Filters with that value appended.
// Contract: docs/ux/INTERACTIONS.md "Model Explorer", docs/ux/ACCESSIBILITY.md.

import { Fragment, useEffect, useMemo, useRef, useState } from "react"
import type { MemberValue } from "../../api/types"
import type { AxisName, ExplorerObjectKind } from "../../state/analysisState"
import { defaultAxisFor } from "../../state/analysisState"
import type { ExplorerHierarchyNode, ExplorerIndex, ExplorerLeaf, ExplorerTableNode } from "../../state/metadataIndex"
import { searchExplorerIndex } from "../../state/metadataIndex"
import { MEMBER_SEARCH_HARD_CAP, useMemberSearch } from "../../state/useMemberSearch"
import type { MetadataStatus } from "../../state/useModelMetadata"
import { ActionMenu } from "../common/ActionMenu"
import { useWindowedList } from "./useWindowedList"

export interface ReplaceTarget {
  readonly axis: AxisName
  readonly objectId: string
}

export interface ModelExplorerProps {
  readonly index: ExplorerIndex | null
  readonly status: MetadataStatus
  readonly errorMessage: string | null
  readonly onInsert: (axis: AxisName, objectId: string) => void
  readonly replaceTarget: ReplaceTarget | null
  readonly onReplace: (objectId: string) => void
  readonly onCancelReplace: () => void
  readonly onDescribe: (leaf: ExplorerLeaf) => void
  readonly onInsertMember: (objectId: string, member: MemberValue, dataType: string) => void
}

// A column leaf OR a level leaf (TASK-0017) pushes the "member-*" row kinds below, and
// only when it is the single currently-expanded leaf (ModelExplorer.expandedMember) -- see
// the module doc comment and docs/ux/INTERACTIONS.md "Model Explorer". A level leaf's
// member browsing is driven by its UNDERLYING COLUMN's own object ID
// (leaf.memberSearchObjectId), reusing the exact same POST /members/search path a column
// leaf uses -- ColumnAuthorization/MembersController have no concept of levels. Each
// variant renders at the same ROW_HEIGHT as every other row so useWindowedList's
// uniform-row-height virtualization stays correct. The member-search <input> row is
// deliberately NOT one of these kinds: a real <input> commonly renders taller than
// ROW_HEIGHT (browser UA padding/border), so it is rendered as static JSX right after the
// expanded leaf's own row, outside the windowed/virtualized `rows` array entirely --
// mirroring MemberPicker.tsx, which keeps its search input and status line outside its
// windowed member list too.
//
// Tree depth (aria-level): Table(1) > Column/Measure leaf or Hierarchy(2) > Level leaf(3)
// or column-leaf's own members(3) > level-leaf's own members(4).
type FlatRow =
  | { readonly kind: "table"; readonly table: ExplorerTableNode; readonly expanded: boolean }
  | { readonly kind: "leaf"; readonly leaf: ExplorerLeaf; readonly tableCaption: string }
  | { readonly kind: "hierarchy"; readonly hierarchy: ExplorerHierarchyNode; readonly tableCaption: string; readonly expanded: boolean }
  | { readonly kind: "level"; readonly leaf: ExplorerLeaf; readonly hierarchyCaption: string }
  | { readonly kind: "member-status"; readonly objectId: string; readonly text: string; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member"; readonly objectId: string; readonly leafCaption: string; readonly member: MemberValue; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member-load-more"; readonly objectId: string; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member-capped"; readonly objectId: string; readonly ariaLevel: 3 | 4 }

const ROW_HEIGHT = 32

function eligibleAxesFor(kind: ExplorerObjectKind): readonly AxisName[] {
  return kind === "measure" ? ["measures"] : ["rows", "columns", "filters"]
}

function axisLabel(axis: AxisName): string {
  switch (axis) {
    case "rows":
      return "Rows"
    case "columns":
      return "Columns"
    case "filters":
      return "Context Filters"
    case "measures":
      return "Measures"
  }
}

function rowKey(row: FlatRow): string {
  switch (row.kind) {
    case "table":
      return row.table.id
    case "leaf":
      return row.leaf.objectId
    case "hierarchy":
      return row.hierarchy.id
    case "level":
      return row.leaf.objectId
    case "member-status":
      return `${row.objectId}::member-status`
    case "member":
      return `${row.objectId}::member::${row.member.key}`
    case "member-load-more":
      return `${row.objectId}::member-load-more`
    case "member-capped":
      return `${row.objectId}::member-capped`
  }
}

export function ModelExplorer(props: ModelExplorerProps) {
  const {
    index,
    status,
    errorMessage,
    onInsert,
    replaceTarget,
    onReplace,
    onCancelReplace,
    onDescribe,
    onInsertMember,
  } = props
  const [query, setQuery] = useState("")
  const [expanded, setExpanded] = useState<ReadonlySet<string>>(new Set())
  const [expandedHierarchies, setExpandedHierarchies] = useState<ReadonlySet<string>>(new Set())
  // Single expanded-member-browsing target: deliberately not a Set. useMemberSearch is
  // built for exactly one live target at a time (mirroring MemberPicker.tsx's one hook
  // instance per open dialog); expanding leaf B collapses leaf A. See module doc comment
  // and docs/ux/INTERACTIONS.md "Model Explorer". `leafObjectId` is the row that's
  // visually expanded (a column's own ID, or a level's own ID); `searchObjectId` is what
  // actually drives useMemberSearch -- the SAME value for a column leaf, but the
  // UNDERLYING COLUMN's own ID for a level leaf (TASK-0017), so two different leaves can
  // legitimately share one searchObjectId without becoming ambiguous about which leaf is
  // expanded.
  const [expandedMember, setExpandedMember] = useState<{ leafObjectId: string; searchObjectId: string } | null>(null)
  const [memberSearchText, setMemberSearchText] = useState("")
  const rowRefs = useRef<Record<string, HTMLElement | null>>({})

  const memberSearch = useMemberSearch(index?.modelId ?? null, expandedMember?.searchObjectId ?? null)

  // useMemberSearch resets its status/members via a passive effect that only commits one
  // render AFTER its target objectId changes (its reset runs in a useEffect, not
  // synchronously with the state update that retargets it). So for exactly one render right
  // after switching the expanded leaf, memberSearch.members/status/dataType still belong
  // to the PREVIOUS leaf. Track, synchronously in the render body (not an effect), which
  // search target the currently-held memberSearch state was last confirmed current for, by
  // comparing against the previous render's target before overwriting it.
  // See docs/ux/INTERACTIONS.md "Model Explorer" and the member-browsing review fix log.
  const lastMemberDataSearchIdRef = useRef<string | null>(null)
  const isMemberDataCurrent = lastMemberDataSearchIdRef.current === (expandedMember?.searchObjectId ?? null)
  lastMemberDataSearchIdRef.current = expandedMember?.searchObjectId ?? null

  useEffect(() => {
    setMemberSearchText("")
  }, [expandedMember?.leafObjectId])

  const filtered = useMemo(() => (index ? searchExplorerIndex(index, query) : null), [index, query])

  const rows: FlatRow[] = useMemo(() => {
    if (!filtered) return []
    const result: FlatRow[] = []
    // While memberSearch's state doesn't yet correspond to the expanded leaf's own search
    // target (see isMemberDataCurrent above), treat it as "loading" rather than showing
    // the previous leaf's stale members under the newly-expanded leaf.
    const status = isMemberDataCurrent ? memberSearch.status : "loading"
    const members = isMemberDataCurrent ? memberSearch.members : []
    const hasMore = isMemberDataCurrent && memberSearch.hasMore
    const capped = isMemberDataCurrent && memberSearch.capped

    const pushMemberRows = (leaf: ExplorerLeaf, ariaLevel: 3 | 4) => {
      if (leaf.objectId !== expandedMember?.leafObjectId) return
      // Member rows carry the SEARCH target's object ID (the underlying column's own ID
      // for a level leaf, per TASK-0017 -- same value as leaf.objectId for a column leaf),
      // since that is both what useMemberSearch actually queried and what a resulting
      // ApplyFilter/onInsertMember should key its filter to -- never a level:: ID, which
      // ColumnAuthorization/MembersController have no concept of.
      const objectId = expandedMember.searchObjectId
      if (status === "loading") {
        result.push({ kind: "member-status", objectId, text: "Loading values…", ariaLevel })
      } else if (status === "error") {
        result.push({ kind: "member-status", objectId, text: "Could not load values.", ariaLevel })
      } else if (status === "ready" && members.length === 0) {
        result.push({ kind: "member-status", objectId, text: "No matching values.", ariaLevel })
      }
      for (const member of members) {
        result.push({ kind: "member", objectId, leafCaption: leaf.caption, member, ariaLevel })
      }
      if (hasMore) {
        result.push({ kind: "member-load-more", objectId, ariaLevel })
      } else if (capped) {
        result.push({ kind: "member-capped", objectId, ariaLevel })
      }
    }

    for (const table of filtered.tables) {
      const isExpanded = expanded.has(table.id) || query.trim().length > 0
      result.push({ kind: "table", table, expanded: isExpanded })
      if (isExpanded) {
        for (const leaf of table.columns) {
          result.push({ kind: "leaf", leaf, tableCaption: table.caption })
          if (leaf.kind === "column") pushMemberRows(leaf, 3)
        }
        for (const leaf of table.measures) result.push({ kind: "leaf", leaf, tableCaption: table.caption })
        for (const hierarchy of table.hierarchies) {
          const isHierarchyExpanded = expandedHierarchies.has(hierarchy.id) || query.trim().length > 0
          result.push({ kind: "hierarchy", hierarchy, tableCaption: table.caption, expanded: isHierarchyExpanded })
          if (isHierarchyExpanded) {
            for (const leaf of hierarchy.levels) {
              result.push({ kind: "level", leaf, hierarchyCaption: hierarchy.caption })
              pushMemberRows(leaf, 4)
            }
          }
        }
      }
    }
    return result
  }, [
    filtered,
    expanded,
    expandedHierarchies,
    query,
    expandedMember,
    isMemberDataCurrent,
    memberSearch.status,
    memberSearch.members,
    memberSearch.hasMore,
    memberSearch.capped,
  ])

  const { containerRef, onScroll, visibleItems, topPadding, bottomPadding } = useWindowedList(rows, {
    itemHeight: ROW_HEIGHT,
    threshold: 60,
  })

  const toggleTable = (tableId: string) => {
    setExpanded((current) => {
      const next = new Set(current)
      if (next.has(tableId)) next.delete(tableId)
      else next.add(tableId)
      return next
    })
  }

  const toggleHierarchy = (hierarchyId: string) => {
    setExpandedHierarchies((current) => {
      const next = new Set(current)
      if (next.has(hierarchyId)) next.delete(hierarchyId)
      else next.add(hierarchyId)
      return next
    })
  }

  // Toggles member browsing for a column OR level leaf (TASK-0017). A level leaf's search
  // target is its underlying column's own object ID (leaf.memberSearchObjectId), never the
  // level's own ID -- ColumnAuthorization/MembersController have no concept of levels.
  const toggleMemberLeaf = (leaf: ExplorerLeaf) => {
    const searchObjectId = leaf.kind === "level" ? (leaf.memberSearchObjectId ?? leaf.objectId) : leaf.objectId
    setExpandedMember((current) =>
      current?.leafObjectId === leaf.objectId ? null : { leafObjectId: leaf.objectId, searchObjectId },
    )
  }

  const focusRow = (key: string) => rowRefs.current[key]?.focus()

  // member-status and member-capped rows are plain, non-interactive <div role="treeitem">s
  // with no tabIndex and no registered rowRefs entry -- .focus() on one silently no-ops.
  // Skip over them entirely when moving focus, rather than landing on (and getting stuck
  // on) an unreachable target.
  const isFocusableRow = (row: FlatRow) => row.kind !== "member-status" && row.kind !== "member-capped"

  const moveFocus = (fromKey: string, delta: number) => {
    const currentIndex = rows.findIndex((row) => rowKey(row) === fromKey)
    if (currentIndex === -1) return
    let nextIndex = currentIndex + delta
    while (nextIndex >= 0 && nextIndex < rows.length && !isFocusableRow(rows[nextIndex])) {
      nextIndex += delta
    }
    if (nextIndex < 0 || nextIndex >= rows.length) return
    focusRow(rowKey(rows[nextIndex]))
  }

  const activateLeaf = (leaf: ExplorerLeaf) => {
    if (replaceTarget && eligibleAxesFor(leaf.kind).includes(replaceTarget.axis)) {
      onReplace(leaf.objectId)
      return
    }
    onInsert(defaultAxisFor(leaf.kind), leaf.objectId)
  }

  const activateMember = (objectId: string, member: MemberValue) => {
    onInsertMember(objectId, member, memberSearch.dataType ?? "string")
  }

  const isLeafMembersExpanded = (leaf: ExplorerLeaf) => expandedMember?.leafObjectId === leaf.objectId

  // Shared member-search <input> row for both a column leaf (ariaLevel 3) and a level leaf
  // (ariaLevel 4) -- see the FlatRow doc comment for why this stays outside the windowed
  // `rows` array.
  const memberSearchInputRow = (leaf: ExplorerLeaf, ariaLevel: 3 | 4) => (
    <div role="treeitem" aria-level={ariaLevel} className="model-explorer__row model-explorer__row--member-search">
      <input
        type="text"
        value={memberSearchText}
        aria-label={`Search ${leaf.caption} values`}
        placeholder={`Search ${leaf.caption}…`}
        onChange={(event) => {
          setMemberSearchText(event.target.value)
          memberSearch.search(event.target.value)
        }}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown") {
            event.preventDefault()
            moveFocus(leaf.objectId, 1)
          } else if (event.key === "ArrowUp") {
            event.preventDefault()
            focusRow(leaf.objectId)
          } else if (event.key === "Escape") {
            event.preventDefault()
            const ownObjectId = leaf.objectId
            setExpandedMember(null)
            focusRow(ownObjectId)
          }
        }}
      />
    </div>
  )

  return (
    <section aria-labelledby="explorer-heading" className="model-explorer">
      <h2 id="explorer-heading">Model Explorer</h2>
      <div className="model-explorer__search">
        <label htmlFor="explorer-search">Search</label>
        <input
          id="explorer-search"
          type="search"
          value={query}
          placeholder="Search tables, columns, measures"
          onChange={(event) => setQuery(event.target.value)}
        />
      </div>

      {replaceTarget && (
        <div role="status" className="model-explorer__replace-banner">
          <span>
            Replace mode: choose a replacement for {axisLabel(replaceTarget.axis)}, or press Escape.
          </span>
          <button
            type="button"
            onClick={onCancelReplace}
            onKeyDown={(event) => {
              if (event.key === "Escape") onCancelReplace()
            }}
          >
            Cancel replace
          </button>
        </div>
      )}

      {status === "loading" && <p>Loading metadata…</p>}
      {status === "error" && <p role="alert">Could not load metadata. {errorMessage}</p>}
      {status !== "loading" && status !== "error" && rows.length === 0 && (
        <p>{query ? "No matching objects." : "No visible objects for this model."}</p>
      )}

      {rows.length > 0 && (
        <div
          ref={containerRef}
          onScroll={onScroll}
          className="model-explorer__tree-viewport"
          role="tree"
          aria-label="Model objects"
        >
          <div style={{ height: topPadding }} aria-hidden="true" />
          {visibleItems.map(({ item: row }) => {
            const key = rowKey(row)
            if (row.kind === "table") {
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-expanded={row.expanded}
                  aria-level={1}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  className="model-explorer__row model-explorer__row--table"
                  onClick={() => toggleTable(row.table.id)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1)
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1)
                    } else if (event.key === "ArrowRight" && !row.expanded) {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    } else if (event.key === "ArrowLeft" && row.expanded) {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    }
                  }}
                >
                  <span aria-hidden="true">{row.expanded ? "▾" : "▸"}</span> {row.table.caption}
                </div>
              )
            }

            if (row.kind === "hierarchy") {
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-expanded={row.expanded}
                  aria-level={2}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  className="model-explorer__row model-explorer__row--hierarchy"
                  aria-label={`${row.hierarchy.caption}, hierarchy, ${row.tableCaption}`}
                  onClick={() => toggleHierarchy(row.hierarchy.id)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1)
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1)
                    } else if (event.key === "ArrowRight" && !row.expanded) {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    } else if (event.key === "ArrowLeft" && row.expanded) {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    }
                  }}
                >
                  <span aria-hidden="true">{row.expanded ? "▾" : "▸"}</span> {row.hierarchy.caption}
                </div>
              )
            }

            if (row.kind === "level") {
              const { leaf, hierarchyCaption } = row
              const isMembersExpanded = isLeafMembersExpanded(leaf)
              const accessibleName = `${leaf.caption}, level, ${hierarchyCaption}`
              return (
                <Fragment key={key}>
                  <div
                    role="treeitem"
                    aria-level={3}
                    aria-expanded={isMembersExpanded}
                    tabIndex={0}
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    draggable
                    onDragStart={(event) => {
                      event.dataTransfer.effectAllowed = "copy"
                      event.dataTransfer.setData(
                        "application/x-ssas-object",
                        JSON.stringify({ objectId: leaf.objectId, kind: leaf.kind }),
                      )
                    }}
                    className="model-explorer__row model-explorer__row--leaf model-explorer__row--level"
                    aria-label={accessibleName}
                    onDoubleClick={() => activateLeaf(leaf)}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault()
                        activateLeaf(leaf)
                      } else if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1)
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1)
                      } else if (event.key === "ArrowRight" && !isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      } else if (event.key === "ArrowLeft" && isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      }
                    }}
                  >
                    <button
                      type="button"
                      className="model-explorer__member-toggle"
                      aria-label={`${isMembersExpanded ? "Collapse" : "Expand"} ${leaf.caption} values`}
                      onClick={(event) => {
                        event.stopPropagation()
                        toggleMemberLeaf(leaf)
                      }}
                      onDoubleClick={(event) => event.stopPropagation()}
                    >
                      <span aria-hidden="true">{isMembersExpanded ? "▾" : "▸"}</span>
                    </button>
                    <span className="model-explorer__leaf-caption">{leaf.caption}</span>
                    <span className="model-explorer__leaf-type">{leaf.kind}</span>
                    <ActionMenu
                      label={`Actions for ${leaf.caption}`}
                      items={[
                        ...eligibleAxesFor(leaf.kind).map((axis) => ({
                          key: axis,
                          label: `Add to ${axisLabel(axis)}`,
                          onSelect: () => onInsert(axis, leaf.objectId),
                        })),
                        { key: "info", label: "Information", onSelect: () => onDescribe(leaf) },
                      ]}
                    />
                  </div>
                  {isMembersExpanded && memberSearchInputRow(leaf, 4)}
                </Fragment>
              )
            }

            if (row.kind === "leaf") {
              const { leaf, tableCaption } = row
              const isColumn = leaf.kind === "column"
              const isMembersExpanded = isColumn && isLeafMembersExpanded(leaf)
              const accessibleName = `${leaf.caption}, ${leaf.kind}, ${tableCaption}`
              return (
                <Fragment key={key}>
                  <div
                    role="treeitem"
                    aria-level={2}
                    aria-expanded={isColumn ? isMembersExpanded : undefined}
                    tabIndex={0}
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    draggable
                    onDragStart={(event) => {
                      event.dataTransfer.effectAllowed = "copy"
                      event.dataTransfer.setData(
                        "application/x-ssas-object",
                        JSON.stringify({ objectId: leaf.objectId, kind: leaf.kind }),
                      )
                    }}
                    className="model-explorer__row model-explorer__row--leaf"
                    aria-label={accessibleName}
                    onDoubleClick={() => activateLeaf(leaf)}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault()
                        activateLeaf(leaf)
                      } else if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1)
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1)
                      } else if (isColumn && event.key === "ArrowRight" && !isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      } else if (isColumn && event.key === "ArrowLeft" && isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      }
                    }}
                  >
                    {isColumn && (
                      <button
                        type="button"
                        className="model-explorer__member-toggle"
                        aria-label={`${isMembersExpanded ? "Collapse" : "Expand"} ${leaf.caption} values`}
                        onClick={(event) => {
                          event.stopPropagation()
                          toggleMemberLeaf(leaf)
                        }}
                        onDoubleClick={(event) => event.stopPropagation()}
                      >
                        <span aria-hidden="true">{isMembersExpanded ? "▾" : "▸"}</span>
                      </button>
                    )}
                    <span className="model-explorer__leaf-caption">{leaf.caption}</span>
                    <span className="model-explorer__leaf-type">{leaf.kind}</span>
                    <ActionMenu
                      label={`Actions for ${leaf.caption}`}
                      items={[
                        ...eligibleAxesFor(leaf.kind).map((axis) => ({
                          key: axis,
                          label: `Add to ${axisLabel(axis)}`,
                          onSelect: () => onInsert(axis, leaf.objectId),
                        })),
                        { key: "info", label: "Information", onSelect: () => onDescribe(leaf) },
                      ]}
                    />
                  </div>
                  {isMembersExpanded && memberSearchInputRow(leaf, 3)}
                </Fragment>
              )
            }

            if (row.kind === "member-status") {
              return (
                <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--status">
                  {row.text}
                </div>
              )
            }

            if (row.kind === "member") {
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-level={row.ariaLevel}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  draggable
                  onDragStart={(event) => {
                    event.dataTransfer.effectAllowed = "copy"
                    event.dataTransfer.setData(
                      "application/x-ssas-member",
                      JSON.stringify({ objectId: row.objectId, member: row.member, dataType: memberSearch.dataType ?? "string" }),
                    )
                  }}
                  className="model-explorer__row model-explorer__row--member"
                  aria-label={`${row.member.caption}, member of ${row.leafCaption}`}
                  onDoubleClick={() => activateMember(row.objectId, row.member)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter") {
                      event.preventDefault()
                      activateMember(row.objectId, row.member)
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1)
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1)
                    }
                  }}
                >
                  {row.member.caption}
                </div>
              )
            }

            if (row.kind === "member-load-more") {
              return (
                <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--load-more">
                  <button
                    type="button"
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    onClick={() => memberSearch.loadMore()}
                    disabled={memberSearch.status === "loading"}
                    onKeyDown={(event) => {
                      if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1)
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1)
                      }
                    }}
                  >
                    Load more
                  </button>
                </div>
              )
            }

            // row.kind === "member-capped"
            return (
              <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--status">
                Showing first {MEMBER_SEARCH_HARD_CAP} matching values — refine your search to see more.
              </div>
            )
          })}
          <div style={{ height: bottomPadding }} aria-hidden="true" />
        </div>
      )}
    </section>
  )
}
