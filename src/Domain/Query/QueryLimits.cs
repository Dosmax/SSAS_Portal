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

    public int QueryTimeoutSeconds { get; set; } = 120;
    public int MaxSourceRows { get; set; } = 300_000;

    /// <summary>The real payload governor once <see cref="MaxVisibleAxisItems"/> is high:
    /// it bounds rows x columns x measures, which is what stops a very tall row axis from
    /// being multiplied by ten measures into an unservable response. Measured end to end
    /// against the local model, a result costs roughly 186 bytes per row, so the 100,000-row
    /// axis this is paired with is about 19 MB; raise the two together or not at all
    /// (docs/architecture/BACKEND.md "Initial defaults").</summary>
    public int MaxRenderedCells { get; set; } = 500_000;

    /// <summary>Declared for configuration compatibility but READ NOWHERE -- only
    /// <see cref="MaxVisibleAxisItems"/> is enforced. Kept so an existing appsettings file
    /// carrying it does not become invalid; do not add new behavior keyed on it without
    /// first deciding what a "default" visible count would even mean for an axis the client
    /// virtualizes in full.</summary>
    public int DefaultVisibleAxisItems { get; set; } = 50;

    public int MaxVisibleAxisItems { get; set; } = 100_000;
    public int MaxMeasures { get; set; } = 10;

    /// <summary>Maximum fields on one axis. Raised 6 -> 12 so a whole SSAS hierarchy can be
    /// dropped on Rows/Columns in one gesture: the deepest real hierarchies measured on the
    /// target server are 11 levels (Department/Project/Responsibility/Account Admin), which
    /// the previous cap of 6 rejected outright. Measured end to end against that server
    /// (IncomeStatementsCube, one measure): 11 levels with subtotals returns 14,408 rows /
    /// 7.1 MB in ~17 s (Department) and 40,088 rows / 16.0 MB in ~29 s (Project); the same
    /// 11 levels WITHOUT subtotals is 2,114 rows / 1.2 MB in ~10 s. Deep-hierarchy inserts
    /// are therefore deliberate, not automatic, in the client (it suspends Auto-run on the
    /// gesture). Keep in sync with src/Api/appsettings.json.</summary>
    public int MaxFieldsPerAxis { get; set; } = 12;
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
