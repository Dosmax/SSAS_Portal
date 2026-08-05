namespace SsasStudio.Domain.Query;

/// <summary>
/// Operational limits enforced by the validator, compiler, and transformer. This is
/// configuration bound from appsettings (section "QueryLimits"), not a hard-coded UI
/// assumption; see docs/architecture/BACKEND.md "Initial defaults" for the documented
/// default values used here.
/// </summary>
public sealed class QueryLimits
{
    public const string SectionName = "QueryLimits";

    public int QueryTimeoutSeconds { get; set; } = 60;
    public int MaxSourceRows { get; set; } = 50_000;
    public int MaxRenderedCells { get; set; } = 100_000;
    public int DefaultVisibleAxisItems { get; set; } = 50;
    public int MaxVisibleAxisItems { get; set; } = 250;
    public int MaxMeasures { get; set; } = 10;
    public int MaxFieldsPerAxis { get; set; } = 6;
    public int MaxConcurrentInteractiveQueriesPerUser { get; set; } = 2;
    public int MetadataCacheMinutes { get; set; } = 15;

    /// <summary>Default page size for POST /models/{modelId}/members/search when the
    /// caller does not specify a positive Take.</summary>
    public int MemberSearchDefaultPageSize { get; set; } = 50;

    /// <summary>Hard cap on POST /models/{modelId}/members/search Take, regardless of
    /// what the caller requests (docs/architecture/DAX_COMPILER.md "Safety and
    /// reliability").</summary>
    public int MemberSearchMaxPageSize { get; set; } = 500;

    /// <summary>Hard cap on how many explicit <see cref="SortSpec"/> entries one
    /// analysis may declare (docs/architecture/DAX_COMPILER.md "Sorting and Top/Bottom":
    /// "multi-key sort" is supported, but bounded to keep ORDER BY size and compile time
    /// predictable).</summary>
    public int MaxSorts { get; set; } = 5;

    /// <summary>Hard cap on <see cref="TopBottomSpec.Count"/>, regardless of what the
    /// caller requests. Bounded well under <see cref="MaxSourceRows"/> so a Top/Bottom N
    /// request can never itself become an unbounded-result vector.</summary>
    public int MaxTopBottomCount { get; set; } = 1_000;

    /// <summary>Hard cap (bytes, as serialized JSON) on a single saved analysis's
    /// definition (TASK-0014, docs/architecture/API_CONTRACTS.md "POST/PUT /analyses").
    /// Unlike a live query, a saved definition is never validated against
    /// <see cref="MaxFieldsPerAxis"/>/<see cref="MaxMeasures"/>/<see cref="MaxSorts"/>
    /// etc. at save time (docs/architecture/SECURITY.md: saving does not require a fresh
    /// SSAS authorization lookup), so without an independent bound here a caller could
    /// otherwise persist an arbitrarily large blob (e.g. an enormous filter-values array)
    /// that would only ever be rejected much later, at query time. This is a coarse,
    /// storage/resource-exhaustion safeguard, not a semantic validation rule -- it does
    /// not replace or duplicate the query-time limits above.</summary>
    public int MaxSavedDefinitionJsonLength { get; set; } = 200_000;

    /// <summary>Hard cap on how many saved analyses one owner (caller effective identity)
    /// may have at once (TASK-0014 independent review finding 2,
    /// docs/architecture/SECURITY.md "new stored data means new authorization-check
    /// surface"). Enforced in <c>AnalysesController</c> before <c>Create</c>/<c>Duplicate</c>
    /// succeed -- without this bound, a single authenticated caller could create an
    /// unbounded number of rows. Not a per-request size limit (see
    /// <see cref="MaxSavedDefinitionJsonLength"/> for that); this bounds the count of rows,
    /// not any one row's size.</summary>
    public int MaxSavedAnalysesPerOwner { get; set; } = 200;

    /// <summary>Minutes an export's generated file remains downloadable after
    /// POST /exports creates it (TASK-0015, docs/architecture/API_CONTRACTS.md
    /// "GET /exports/{id}/download": "short-lived authorized download"). Once expired, GET
    /// /exports/{id}(/download) treats the job identically to one that never existed or is
    /// owned by someone else -- the same not-found response, never a distinguishable
    /// "expired" status (see <c>Export.IExportJobService</c>'s doc comment).</summary>
    public int ExportDownloadTtlMinutes { get; set; } = 15;

    /// <summary>Hard cap on how many currently non-expired export jobs one owner (caller
    /// effective identity) may have at once, mirroring <see cref="MaxSavedAnalysesPerOwner"/>'s
    /// resource-exhaustion rationale (docs/architecture/SECURITY.md "new stored data means
    /// new authorization-check surface"): unlike a saved analysis, each export row stores
    /// the full generated file bytes, so without a bound a caller could otherwise
    /// accumulate an unbounded number of them. Enforced in <c>ExportsController</c> before
    /// <c>Create</c> succeeds.</summary>
    public int MaxExportsPerOwner { get; set; } = 50;

    public static QueryLimits CreateDefault() => new();
}
