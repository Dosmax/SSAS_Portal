using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Persistence;

/// <summary>Request bodies for POST/PUT/duplicate per docs/architecture/API_CONTRACTS.md.
/// <paramref name="Analysis"/> is the same semantic <see cref="AnalysisDefinition"/> shape
/// POST /queries already accepts -- there is no separate "saved" schema.</summary>
public sealed record SaveAnalysisRequest(string Name, AnalysisDefinition Analysis);

public sealed record UpdateAnalysisRequest(string Name, AnalysisDefinition Analysis);

public sealed record DuplicateAnalysisRequest(string Name);
