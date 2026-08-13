using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SsasStudio.Api.Contracts.Metadata;
using SsasStudio.Api.Correlation;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;

namespace SsasStudio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/models")]
public sealed class ModelsController : ControllerBase
{
    private readonly IConnectionCatalog _connectionCatalog;
    private readonly ISsasMetadataService _metadataService;
    private readonly ISsasReferenceQueryService _referenceQueryService;
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;

    public ModelsController(
        IConnectionCatalog connectionCatalog,
        ISsasMetadataService metadataService,
        ISsasReferenceQueryService referenceQueryService,
        ICallerIdentityAccessor callerIdentityAccessor,
        ICorrelationIdAccessor correlationIdAccessor)
    {
        _connectionCatalog = connectionCatalog;
        _metadataService = metadataService;
        _referenceQueryService = referenceQueryService;
        _callerIdentityAccessor = callerIdentityAccessor;
        _correlationIdAccessor = correlationIdAccessor;
    }

    // GET /api/v1/models/{modelId}/metadata
    // modelId must match an entry from GET /api/v1/connections; there is no path that
    // accepts a raw server/catalog from the caller.
    [HttpGet("{modelId}/metadata")]
    public async Task<ActionResult<ModelMetadataResponse>> GetMetadata(string modelId, CancellationToken cancellationToken)
    {
        var context = BuildContext(modelId);
        var metadata = await _metadataService.GetMetadataAsync(context, cancellationToken);

        // The internal snapshot never goes on the wire directly: MetadataResponseMapper is
        // the one place that decides what the browser sees, so an internal property added
        // to ModelMetadata (TASK-0021 resolved a hidden model sort target onto it) cannot
        // leak by simply existing.
        return Ok(MetadataResponseMapper.ToResponse(metadata));
    }

    // POST /api/v1/models/{modelId}/reference-query
    // Phase 0 viability proof only: executes exactly one fixed, whitelisted DAX statement
    // for the model. This is not the general POST /queries contract (no analysis body is
    // accepted); it exists to prove ADOMD.NET execution end-to-end before the validator/
    // compiler pipeline is built.
    [HttpPost("{modelId}/reference-query")]
    public async Task<ActionResult<ReferenceQueryResult>> RunReferenceQuery(string modelId, CancellationToken cancellationToken)
    {
        var context = BuildContext(modelId);
        var result = await _referenceQueryService.ExecuteReferenceQueryAsync(context, cancellationToken);
        return Ok(result);
    }

    private EngineContext BuildContext(string modelId)
    {
        var profile = _connectionCatalog.FindById(modelId);
        if (profile is null)
        {
            throw new SsasOperationException(
                SsasErrorCode.AuthorizationDenied,
                "The requested connection is not authorized.");
        }

        var identity = _callerIdentityAccessor.Resolve();
        return new EngineContext(profile.Id, profile.Server, profile.Catalog, identity, _correlationIdAccessor.CorrelationId);
    }
}
