using SsasStudio.Domain.Identity;

namespace SsasStudio.Domain.Diagnostics;

/// <summary>
/// Executes exactly one fixed, whitelisted reference DAX query per model for the supplied
/// effective identity. This is a Phase 0 viability proof only; it is not the general
/// query execution endpoint described in docs/architecture/API_CONTRACTS.md
/// ("POST /queries"), which requires the full validator/compiler pipeline and is out of
/// scope for this task.
/// </summary>
public interface ISsasReferenceQueryService
{
    Task<ReferenceQueryResult> ExecuteReferenceQueryAsync(EngineContext context, CancellationToken cancellationToken);
}
