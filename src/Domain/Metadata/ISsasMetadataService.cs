using SsasStudio.Domain.Identity;

namespace SsasStudio.Domain.Metadata;

/// <summary>
/// Retrieves security-scoped model metadata using the supplied effective identity.
/// Implementations must not accept or interpolate any caller-supplied identifier text.
/// </summary>
public interface ISsasMetadataService
{
    Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken cancellationToken);
}
