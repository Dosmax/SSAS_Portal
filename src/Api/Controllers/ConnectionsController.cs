using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SsasStudio.Domain.Connections;

namespace SsasStudio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/connections")]
public sealed class ConnectionsController : ControllerBase
{
    private readonly IConnectionCatalog _connectionCatalog;

    public ConnectionsController(IConnectionCatalog connectionCatalog)
    {
        _connectionCatalog = connectionCatalog;
    }

    // GET /api/v1/connections
    // Lists only application-authorized connection/model entries (docs/architecture/API_CONTRACTS.md).
    [HttpGet]
    public ActionResult<IReadOnlyList<ConnectionProfile>> Get()
    {
        return Ok(_connectionCatalog.GetAuthorizedConnections());
    }
}
