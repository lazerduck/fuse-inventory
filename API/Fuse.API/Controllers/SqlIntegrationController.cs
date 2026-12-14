namespace Fuse.API.Controllers
{
    using Microsoft.AspNetCore.Mvc;
    using Fuse.Core.Areas.SqlIntegration;
    using Fuse.Core.Interfaces;
    using Fuse.Core.Commands;
    using Fuse.Core.Helpers;
    using Fuse.Core.Models;
    using Fuse.Core.Responses;
    using System.Security.Claims;

    [ApiController]
    [Route("api/[controller]")]
    public class SqlIntegrationController : ControllerBase
    {
        private readonly ISqlIntegrationService _service;
        private readonly ISqlPermissionsCache _cache;

        public SqlIntegrationController(ISqlIntegrationService service, ISqlPermissionsCache cache)
        {
            _service = service;
            _cache = cache;
        }

        [HttpGet]
        [SwaggerOperation(OperationId = "sqlIntegrationAll")]
        [RequirePermissionKey(SqlIntegrationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<SqlIntegrationResponse>))]
        public async Task<ActionResult<IEnumerable<SqlIntegrationResponse>>> Get() => Ok(await _service.GetSqlIntegrationsAsync());

        [HttpGet("{id}")]
        [SwaggerOperation(OperationId = "sqlIntegrationGET")]
        [RequirePermissionKey(SqlIntegrationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(SqlIntegrationResponse))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<SqlIntegrationResponse>> GetById([FromRoute] Guid id)
        {
            var integration = await _service.GetSqlIntegrationByIdAsync(id);
            return integration is not null ? Ok(integration) : NotFound(new { error = $"SQL integration '{id}' not found." });
        }

        [HttpGet("{id}/permissions-overview")]
        [SwaggerOperation(OperationId = "permissionsOverview")]
        [RequirePermissionKey(SqlIntegrationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(CachedPermissionsOverviewResponse))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<CachedPermissionsOverviewResponse>> GetPermissionsOverview([FromRoute] Guid id, CancellationToken ct)
        {
            // Return cached data immediately when available (worker keeps it warm)
            var cached = _cache.GetCachedOverview(id);
            if (cached is not null)
            {
                return Ok(new CachedPermissionsOverviewResponse(cached.Overview, cached.CachedAt, IsCached: true));
            }

            // Cache miss: rebuild using the same bulk refresh path as the manual refresh endpoint.
            var refreshed = await _cache.RefreshIntegrationAsync(id, ct);
            if (refreshed is null)
            {
                return NotFound(new { error = $"SQL integration '{id}' not found or could not be refreshed." });
            }

            return Ok(new CachedPermissionsOverviewResponse(refreshed.Overview, refreshed.CachedAt, IsCached: true));
        }

        [HttpPost("{id}/permissions-overview/refresh")]
        [SwaggerOperation(OperationId = "refreshPOST")]
        [RequirePermissionKey(SqlIntegrationPermissions.UpdateKey)]
        [ProducesResponseType(200, Type = typeof(CachedPermissionsOverviewResponse))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<CachedPermissionsOverviewResponse>> RefreshPermissionsOverview([FromRoute] Guid id, CancellationToken ct)
        {
            // Check if integration exists first
            var integration = await _service.GetSqlIntegrationByIdAsync(id);
            if (integration is null)
            {
                return NotFound(new { error = $"SQL integration '{id}' not found." });
            }

            var refreshed = await _cache.RefreshIntegrationAsync(id, ct);
            if (refreshed is null)
            {
                return BadRequest(new { error = "Failed to refresh permissions. Check server logs for details." });
            }
            return Ok(new CachedPermissionsOverviewResponse(refreshed.Overview, refreshed.CachedAt, IsCached: true));
        }

        [HttpPost("{id}/accounts/{accountId}/resolve")]
        [SwaggerOperation(OperationId = "resolve")]
        [RequirePermissionKey(SqlIntegrationPermissions.ApplyGrantsKey)]
        [ProducesResponseType(200, Type = typeof(ResolveDriftResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<ResolveDriftResponse>> ResolveDrift([FromRoute] Guid id, [FromRoute] Guid accountId, CancellationToken ct)
        {
            var command = new ResolveDrift(id, accountId);
            var (userName, userId) = GetUserInfo();
            var result = await _service.ResolveDriftAsync(command, userName, userId, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        [HttpPost("{id}/accounts/{accountId}/import")]
        [SwaggerOperation(OperationId = "import2")]
        [RequirePermissionKey(SqlIntegrationPermissions.ApplyGrantsKey)]
        [ProducesResponseType(200, Type = typeof(ImportPermissionsResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<ImportPermissionsResponse>> ImportPermissions([FromRoute] Guid id, [FromRoute] Guid accountId, CancellationToken ct)
        {
            var command = new ImportPermissions(id, accountId);
            var (userName, userId) = GetUserInfo();
            var result = await _service.ImportPermissionsAsync(command, userName, userId, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        [HttpPost("{id}/orphan-principals/import")]
        [SwaggerOperation(OperationId = "import3")]
        [RequirePermissionKey(SqlIntegrationPermissions.ApplyGrantsKey)]
        [ProducesResponseType(200, Type = typeof(ImportOrphanPrincipalResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<ImportOrphanPrincipalResponse>> ImportOrphanPrincipal([FromRoute] Guid id, [FromBody] ImportOrphanPrincipalRequest request, CancellationToken ct)
        {
            var command = new ImportOrphanPrincipal(id, request.PrincipalName, request.AuthKind, request.SecretBinding);
            var (userName, userId) = GetUserInfo();
            var result = await _service.ImportOrphanPrincipalAsync(command, userName, userId, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        [HttpPost("{id}/accounts/{accountId}/create")]
        [SwaggerOperation(OperationId = "create")]
        [RequirePermissionKey(SqlIntegrationPermissions.CreateKey)]
        [ProducesResponseType(200, Type = typeof(CreateSqlAccountResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<CreateSqlAccountResponse>> CreateAccount([FromRoute] Guid id, [FromRoute] Guid accountId, [FromBody] CreateSqlAccountRequest request, CancellationToken ct)
        {
            var command = new CreateSqlAccount(id, accountId, request.PasswordSource, request.Password);
            var (userName, userId) = GetUserInfo();
            var result = await _service.CreateSqlAccountAsync(command, userName, userId, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        [HttpPost("{id}/bulk-resolve/preview")]
        [SwaggerOperation(OperationId = "previewSqlBulkResolve")]
        [RequirePermissionKey(SqlIntegrationPermissions.ApplyGrantsKey)]
        [ProducesResponseType(200, Type = typeof(SqlBulkPlan)), ProducesResponseType(400), ProducesResponseType(404), ProducesResponseType(409)]
        public async Task<ActionResult<SqlBulkPlan>> PreviewBulkResolve(Guid id, CancellationToken ct)
        {
            var result = await _service.PreviewBulkAsync(id, ct);
            return result.IsSuccess ? Ok(result.Value) : StatusCode(result.ErrorType switch
            {
                ErrorType.NotFound => 404, ErrorType.Conflict => 409, _ => 400
            }, new { error = result.Error });
        }

        [HttpPost("{id}/bulk-resolve")]
        [SwaggerOperation(OperationId = "bulkResolve")]
        [RequirePermissionKey(SqlIntegrationPermissions.ApplyGrantsKey)]
        [ProducesResponseType(200, Type = typeof(BulkResolveResponse))]
        [ProducesResponseType(400), ProducesResponseType(409)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<BulkResolveResponse>> BulkResolve([FromRoute] Guid id, [FromBody] BulkResolveRequest request, CancellationToken ct)
        {
            var command = new BulkResolve(id, request.PasswordSource, request.PreviewRevision);
            var (userName, userId) = GetUserInfo();
            var result = await _service.BulkResolveAsync(command, userName, userId, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        [HttpPost("test-connection")]
        [SwaggerOperation(OperationId = "testConnection2")]
        [RequirePermissionKey(SqlIntegrationPermissions.CreateKey)]
        [ProducesResponseType(200, Type = typeof(SqlConnectionTestResult))]
        [ProducesResponseType(400)]
        public async Task<ActionResult<SqlConnectionTestResult>> TestConnection([FromBody] TestSqlConnection command, CancellationToken ct)
        {
            var result = await _service.TestConnectionAsync(command, ct);
            if (!result.IsSuccess)
            {
                return BadRequest(new { error = result.Error });
            }
            return Ok(result.Value);
        }

        [HttpPost]
        [SwaggerOperation(OperationId = "sqlIntegrationPOST")]
        [RequirePermissionKey(SqlIntegrationPermissions.CreateKey)]
        [ProducesResponseType(201, Type = typeof(SqlIntegrationResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<SqlIntegrationResponse>> Create([FromBody] CreateSqlIntegration command, CancellationToken ct)
        {
            var result = await _service.CreateSqlIntegrationAsync(command, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            var created = result.Value!;
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }

        [HttpPut("{id}")]
        [SwaggerOperation(OperationId = "sqlIntegrationPUT")]
        [RequirePermissionKey(SqlIntegrationPermissions.UpdateKey)]
        [ProducesResponseType(200, Type = typeof(SqlIntegrationResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<SqlIntegrationResponse>> Update([FromRoute] Guid id, [FromBody] UpdateSqlIntegration command, CancellationToken ct)
        {
            var merged = command with { Id = id };
            var result = await _service.UpdateSqlIntegrationAsync(merged, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            _cache.InvalidateIntegration(id);
            return Ok(result.Value);
        }

        [HttpDelete("{id}")]
        [SwaggerOperation(OperationId = "sqlIntegrationDELETE")]
        [RequirePermissionKey(SqlIntegrationPermissions.DeleteKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> Delete([FromRoute] Guid id)
        {
            var result = await _service.DeleteSqlIntegrationAsync(new DeleteSqlIntegration(id));
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            _cache.InvalidateIntegration(id);
            return NoContent();
        }

        [HttpGet("{id}/databases")]
        [SwaggerOperation(OperationId = "databases")]
        [RequirePermissionKey(SqlIntegrationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(SqlDatabasesResponse))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<SqlDatabasesResponse>> GetDatabases([FromRoute] Guid id, CancellationToken ct)
        {
            var result = await _service.GetDatabasesAsync(id, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Ok(result.Value);
        }

        private (string userName, Guid? userId) GetUserInfo()
        {
            // If unauthenticated, return Anonymous/null
            if (User?.Identity?.IsAuthenticated != true)
                return ("Anonymous", null);

            // Prefer explicit Name claim set by middleware, fallback to Identity.Name
            var nameClaim = User.FindFirst(ClaimTypes.Name)?.Value;
            var userName = string.IsNullOrWhiteSpace(nameClaim) ? (User.Identity?.Name ?? "Anonymous") : nameClaim;

            // Extract user id from NameIdentifier claim when available
            Guid? userId = null;
            var userIdValue = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(userIdValue) && Guid.TryParse(userIdValue, out var parsedUserId))
            {
                userId = parsedUserId;
            }

            return (userName, userId);
        }
    }
}
