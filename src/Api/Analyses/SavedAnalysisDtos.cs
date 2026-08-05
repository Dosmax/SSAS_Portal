using SsasStudio.Domain.Query;

namespace SsasStudio.Api.Analyses;

/// <summary>Wire shapes returned by <see cref="Controllers.AnalysesController"/>. These
/// combine <c>SsasStudio.Domain.Persistence</c> storage records with the decoded
/// <see cref="AnalysisDefinition"/> so the response matches what the browser's
/// AnalysisDefinition/`analysisState.ts` already expects -- there is no separate
/// "saved analysis" shape on the wire, only Id/Name/timestamps/ETag wrapped around it.</summary>
public sealed record SavedAnalysisSummaryResponse(
    Guid Id,
    string Name,
    string ModelId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string ETag);

public sealed record SavedAnalysisResponse(
    Guid Id,
    string Name,
    AnalysisDefinition Analysis,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string ETag);
