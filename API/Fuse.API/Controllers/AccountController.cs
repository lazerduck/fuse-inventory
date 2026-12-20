namespace Fuse.API.Controllers
{
    using Microsoft.AspNetCore.Mvc;
    using Fuse.Core.Interfaces;
    using Fuse.Core.Models;
    using Fuse.Core.Commands;
    using Fuse.Core.Helpers;
    using Fuse.Core.Responses;
    using Fuse.Core.Areas.Account;

    [ApiController]
    [Route("api/[controller]")]
    public class AccountController : ControllerBase
    {
        private readonly IAccountService _accountService;
        private readonly ISqlPermissionsCache _cache;

        public AccountController(IAccountService accountService, ISqlPermissionsCache cache)
        {
            _accountService = accountService;
            _cache = cache;
        }

        [HttpPost("bulk")]
        [SwaggerOperation(OperationId = "accountBulkCreate")]
        [ProducesResponseType(200, Type = typeof(BulkAccountResponse))]
        [RequirePermissionKey(AccountPermissions.CreateKey)]
        public async Task<ActionResult<BulkAccountResponse>> BulkCreate([FromBody] BulkCreateAccounts command)
            => Ok(await _accountService.BulkCreateAsync(command));

        [HttpPost("bulk-grants")]
        [SwaggerOperation(OperationId = "accountBulkGrants")]
        [ProducesResponseType(200, Type = typeof(BulkAccountResponse))]
        [RequirePermissionKey(AccountPermissions.UpdateKey)]
        public async Task<ActionResult<BulkAccountResponse>> BulkGrants([FromBody] BulkAssignGrants command)
            => Ok(await _accountService.BulkGrantsAsync(command));

        [HttpGet]
        [SwaggerOperation(OperationId = "accountAll")]
        [RequirePermissionKey(AccountPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<Account>))]
        public async Task<ActionResult<IEnumerable<Account>>> GetAccounts()
        {
            return Ok(await _accountService.GetAccountsAsync());
        }

        [HttpGet("{id}")]
        [SwaggerOperation(OperationId = "accountGET")]
        [RequirePermissionKey(AccountPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(Account))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<Account>> GetAccountById([FromRoute] Guid id)
        {
            var a = await _accountService.GetAccountByIdAsync(id);
            return a is not null ? Ok(a) : NotFound(new { error = $"Account with ID '{id}' not found." });
        }

        [HttpGet("{id}/sql-status")]
        [SwaggerOperation(OperationId = "sqlStatus")]
        [RequirePermissionKey(AccountPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(CachedAccountSqlStatusResponse))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<CachedAccountSqlStatusResponse>> GetAccountSqlStatus([FromRoute] Guid id, CancellationToken ct)
        {
            // Try to return cached data first
            await _cache.RefreshAccountAsync(id, ct);
            var cached = _cache.GetCachedAccountStatus(id);
            if (cached is not null)
            {
                return Ok(new CachedAccountSqlStatusResponse(cached.Status, cached.CachedAt, IsCached: true));
            }

            // Fall back to fresh data if no cache available
            var result = await _accountService.GetAccountSqlStatusAsync(id, ct);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }

            return Ok(new CachedAccountSqlStatusResponse(result.Value!, CachedAt: null, IsCached: false));
        }

        [HttpPost("{id}/sql-status/refresh")]
        [SwaggerOperation(OperationId = "refresh")]
        [RequirePermissionKey(AccountPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(CachedAccountSqlStatusResponse))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<CachedAccountSqlStatusResponse>> RefreshAccountSqlStatus([FromRoute] Guid id, CancellationToken ct)
        {
            // Check if account exists first
            var account = await _accountService.GetAccountByIdAsync(id);
            if (account is null)
            {
                return NotFound(new { error = $"Account with ID '{id}' not found." });
            }

            var refreshed = await _cache.RefreshAccountAsync(id, ct);
            if (refreshed is null)
            {
                return BadRequest(new { error = "Failed to refresh SQL status. Check server logs for details." });
            }
            return Ok(new CachedAccountSqlStatusResponse(refreshed.Status, refreshed.CachedAt, IsCached: true));
        }

        [HttpPost]
        [SwaggerOperation(OperationId = "accountPOST")]
        [RequirePermissionKey(AccountPermissions.CreateKey)]
        [ProducesResponseType(201, Type = typeof(Account))]
        [ProducesResponseType(400)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<Account>> CreateAccount([FromBody] CreateAccount command)
        {
            var result = await _accountService.CreateAccountAsync(command);
            if (!result.IsSuccess)
            {
                return result.ErrorType == ErrorType.Conflict
                    ? Conflict(new { error = result.Error })
                    : BadRequest(new { error = result.Error });
            }

            var account = result.Value!;
            return CreatedAtAction(nameof(GetAccountById), new { id = account.Id }, account);
        }

        [HttpPut("{id}")]
        [SwaggerOperation(OperationId = "accountPUT")]
        [RequirePermissionKey(AccountPermissions.UpdateKey)]
        [ProducesResponseType(200, Type = typeof(Account))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<Account>> UpdateAccount([FromRoute] Guid id, [FromBody] UpdateAccount command)
        {
            var merged = command with { Id = id };
            var result = await _accountService.UpdateAccountAsync(merged);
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

        [HttpDelete("{id}")]
        [SwaggerOperation(OperationId = "accountDELETE")]
        [RequirePermissionKey(AccountPermissions.DeleteKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteAccount([FromRoute] Guid id)
        {
            var result = await _accountService.DeleteAccountAsync(new DeleteAccount(id));
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return NoContent();
        }

        [HttpGet("{id}/clone-targets")]
        [SwaggerOperation(OperationId = "accountCloneTargets")]
        [RequirePermissionKey(AccountPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<CloneTarget>))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<IEnumerable<CloneTarget>>> GetAccountCloneTargets([FromRoute] Guid id)
        {
            var result = await _accountService.GetAccountCloneTargetsAsync(id);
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

        [HttpPost("{id}/clone")]
        [SwaggerOperation(OperationId = "accountClone")]
        [RequirePermissionKey(AccountPermissions.CreateKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<Account>))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<IEnumerable<Account>>> CloneAccount([FromRoute] Guid id, [FromBody] CloneAccount command)
        {
            var merged = command with { SourceId = id };
            var result = await _accountService.CloneAccountAsync(merged);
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

        [HttpPost("{accountId}/grant")]
        [SwaggerOperation(OperationId = "grantPOST")]
        [RequirePermissionKey(AccountPermissions.UpdateKey)]
        [ProducesResponseType(201, Type = typeof(Grant))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<Grant>> CreateGrant([FromRoute] Guid accountId, [FromBody] CreateAccountGrant command)
        {
            var merged = command with { AccountId = accountId };
            var result = await _accountService.CreateGrant(merged);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }

            var grant = result.Value!;
            return CreatedAtAction(nameof(GetAccountById), new { id = accountId }, grant);
        }

        [HttpPut("{accountId}/grant/{grantId}")]
        [SwaggerOperation(OperationId = "grantPUT")]
        [RequirePermissionKey(AccountPermissions.UpdateKey)]
        [ProducesResponseType(200, Type = typeof(Grant))]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<Grant>> UpdateGrant([FromRoute] Guid accountId, [FromRoute] Guid grantId, [FromBody] UpdateAccountGrant command)
        {
            var merged = command with { AccountId = accountId, GrantId = grantId };
            var result = await _accountService.UpdateGrant(merged);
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

        [HttpDelete("{accountId}/grant/{grantId}")]
        [SwaggerOperation(OperationId = "grantDELETE")]
        [RequirePermissionKey(AccountPermissions.DeleteKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteGrant([FromRoute] Guid accountId, [FromRoute] Guid grantId)
        {
            var command = new DeleteAccountGrant(accountId, grantId);
            var result = await _accountService.DeleteGrant(command);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return NoContent();
        }
    }
}
