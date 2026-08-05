namespace SsasStudio.Domain.Query;

/// <summary>
/// One distinct member value for a filterable column. <paramref name="Key"/> is the raw,
/// round-trippable value text (same format <see cref="TypedValueFormat.IsWellFormed"/> and
/// the SSAS adapter's literal serializer expect back from the browser as a
/// <see cref="FilterValue.Key"/>); <paramref name="Caption"/> is display-only and must never
/// be used as a lookup key (docs/architecture/DAX_COMPILER.md "Filters": "Member captions
/// are never trusted as unique keys").
/// </summary>
public sealed record MemberValue(string Key, string Caption);

/// <summary>One bounded page of member values, per docs/architecture/API_CONTRACTS.md
/// "POST /models/{modelId}/members/search" ("Bounded typed member page").</summary>
public sealed record MemberSearchResult(IReadOnlyList<MemberValue> Members, bool HasMore);

/// <summary>
/// <c>POST /models/{modelId}/members/search</c> request body. <paramref name="ObjectId"/>
/// must be resolved and authorized by <see cref="ColumnAuthorization"/> before this reaches
/// an adapter; <paramref name="SearchText"/> is free caller text that only ever reaches DAX
/// through the SSAS adapter's centralized literal serializer, never concatenated directly.
/// <paramref name="Take"/> is a client-requested page size, always clamped server-side to
/// <see cref="QueryLimits.MemberSearchMaxPageSize"/>.
/// </summary>
public sealed record MemberSearchRequest(string ObjectId, string? SearchText, int Take);

/// <summary><paramref name="DataType"/> lets the browser type-check the values it later
/// submits back as <see cref="FilterValue"/> entries without a second metadata round trip.</summary>
public sealed record MemberSearchResponse(string DataType, IReadOnlyList<MemberValue> Members, bool HasMore);

/// <summary>
/// Adapter boundary (ADR-002): resolves a bounded page of distinct member values for one
/// already-authorized, filterable column. Implemented per-engine (SSAS/DAX today, see
/// Infrastructure.Ssas.Query.AdomdMemberSearchService); never accepts DAX text or a raw
/// table/column name — only a <see cref="ColumnAuthorization.ResolvedColumn"/> that the
/// caller (MembersController) has already resolved against the caller's own metadata
/// snapshot.
/// </summary>
public interface IMemberSearchService
{
    Task<MemberSearchResult> SearchAsync(
        Identity.EngineContext context,
        ColumnAuthorization.ResolvedColumn column,
        string? searchText,
        int take,
        QueryLimits limits,
        CancellationToken cancellationToken);
}
