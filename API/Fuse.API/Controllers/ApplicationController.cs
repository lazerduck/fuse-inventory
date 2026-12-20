namespace Fuse.API.Controllers
{
    using Microsoft.AspNetCore.Mvc;
    using Fuse.Core.Interfaces;
    using Fuse.Core.Models;
    using Fuse.Core.Commands;
    using Fuse.Core.Helpers;
    using Fuse.Core.Responses;
    using Fuse.Core.Areas.Application;
    using Fuse.Core.Areas.IntegrationReviews;
    using Fuse.Core.Areas.KumaIntegration;
    using System.Formats.Asn1;

    [ApiController]
    [Route("api/[controller]")]
    public class ApplicationController : ControllerBase
    {
        private readonly IApplicationService _appService;
        private readonly IKumaHealthService _healthService;
        private readonly IApplicationHealthService _applicationHealthService;

        public ApplicationController(IApplicationService appService, IKumaHealthService healthService, IApplicationHealthService applicationHealthService)
        {
            _appService = appService;
            _healthService = healthService;
            _applicationHealthService = applicationHealthService;
        }

        // Applications
        [HttpGet]
        [SwaggerOperation(OperationId = "applicationAll")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<Application>))]
        public async Task<ActionResult<IEnumerable<Application>>> GetApplications()
            => Ok(await _appService.GetApplicationsAsync());

        [HttpGet("health")]
        [SwaggerOperation(OperationId = "applicationHealth")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(IEnumerable<ApplicationHealth>))]
        public async Task<ActionResult<IEnumerable<ApplicationHealth>>> GetApplicationsHealth() 
            => Ok(await _applicationHealthService.GetAllApplicationHealths());

        [HttpGet("health/{appId}")]
        [SwaggerOperation(OperationId = "applicationHealthByAppId")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(ApplicationHealth))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<ApplicationHealth>> GetApplicationHealthByAppId([FromRoute] Guid appId) 
            => Ok(await _applicationHealthService.GetApplicationHealth(appId));

        [HttpGet("{id}")]
        [SwaggerOperation(OperationId = "applicationGET")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(Application))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<Application>> GetApplicationById([FromRoute] Guid id)
        {
            var a = await _appService.GetApplicationByIdAsync(id);
            return a is not null ? Ok(a) : NotFound(new { error = $"Application with ID '{id}' not found." });
        }

        [HttpPost]
        [SwaggerOperation(OperationId = "applicationPOST")]
        [RequirePermissionKey(ApplicationPermissions.CreateKey)]
        [ProducesResponseType(201, Type = typeof(Application))]
        [ProducesResponseType(409)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<Application>> CreateApplication([FromBody] CreateApplication command)
        {
            var result = await _appService.CreateApplicationAsync(command);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            var app = result.Value!;
            return CreatedAtAction(nameof(GetApplicationById), new { id = app.Id }, app);
        }

        [HttpPut("{id}")]
        [SwaggerOperation(OperationId = "applicationPUT")]
        [RequirePermissionKey(ApplicationPermissions.UpdateKey)]
        [ProducesResponseType(200, Type = typeof(Application))]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<Application>> UpdateApplication([FromRoute] Guid id, [FromBody] UpdateApplication command)
        {
            var merged = command with { Id = id };
            var result = await _appService.UpdateApplicationAsync(merged);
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
        [SwaggerOperation(OperationId = "applicationDELETE")]
        [RequirePermissionKey(ApplicationPermissions.DeleteKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteApplication([FromRoute] Guid id)
        {
            var result = await _appService.DeleteApplicationAsync(new DeleteApplication(id));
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

        // Instances
        [HttpGet("{applicationId:guid}/instances/{instanceId:guid}/access")]
        [SwaggerOperation(OperationId = "instanceAccessGet")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(InstanceAccessResponse))]
        [ProducesResponseType(404)]
        public async Task<ActionResult<InstanceAccessResponse>> GetInstanceAccess(Guid applicationId, Guid instanceId,
            [FromServices] IFuseStore store, [FromServices] CurrentUser.RequestPermissions permissions, CancellationToken ct)
        {
            var snapshot = await store.GetAsync(ct);
            var instance = snapshot.Applications.FirstOrDefault(a => a.Id == applicationId)?.Instances.FirstOrDefault(i => i.Id == instanceId);
            return instance is null ? NotFound() : Ok(InstanceAccess.Describe(snapshot, instance, key => permissions.Allows(User, snapshot, key)));
        }

        [HttpPost("{applicationId:guid}/instances/{instanceId:guid}/dependencies/{dependencyId:guid}/servicebus-access")]
        [SwaggerOperation(OperationId = "checkDependencyServiceBusAccess")]
        [RequirePermissionKey(IntegrationReviewPermissions.RefreshKey)]
        [ProducesResponseType(200, Type = typeof(InstanceAccessRow))]
        [ProducesResponseType(400)]
        [ProducesResponseType(403)]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<InstanceAccessRow>> CheckDependencyServiceBusAccess(Guid applicationId, Guid instanceId,
            Guid dependencyId, [FromBody] CheckServiceBusAccess command, [FromServices] IntegrationReviewService reviews,
            [FromServices] CurrentUser.RequestPermissions permissions, CancellationToken ct)
        {
            var result = await reviews.CheckDependencyAsync(applicationId, instanceId, dependencyId, command,
                (snapshot, key) => permissions.Allows(User, snapshot, key), ct);
            if (result.IsSuccess) return Ok(result.Value);
            return StatusCode(result.ErrorType switch { ErrorType.NotFound => 404, ErrorType.Unauthorized => 403,
                ErrorType.Conflict => 409, _ => 400 }, new { error = result.Error });
        }

        [HttpPost("{appId}/instances")]
        [SwaggerOperation(OperationId = "instancesPOST")]
        [RequirePermissionKey(ApplicationPermissions.CreateInstanceKey)]
        [ProducesResponseType(201, Type = typeof(ApplicationInstance))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationInstance>> CreateInstance([FromRoute] Guid appId, [FromBody] CreateApplicationInstance command)
        {
            var merged = command with { ApplicationId = appId };
            var result = await _appService.CreateInstanceAsync(merged);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Created(string.Empty, result.Value);
        }

        [HttpPut("{appId}/instances/{instanceId}")]
        [SwaggerOperation(OperationId = "instancesPUT")]
        [RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
        [ProducesResponseType(200, Type = typeof(ApplicationInstance))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationInstance>> UpdateInstance([FromRoute] Guid appId, [FromRoute] Guid instanceId, [FromBody] UpdateApplicationInstance command)
        {
            var merged = command with { ApplicationId = appId, InstanceId = instanceId };
            var result = await _appService.UpdateInstanceAsync(merged);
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

        [HttpDelete("{appId}/instances/{instanceId}")]
        [SwaggerOperation(OperationId = "instancesDELETE")]
        [RequirePermissionKey(ApplicationPermissions.DeleteInstanceKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteInstance([FromRoute] Guid appId, [FromRoute] Guid instanceId)
        {
            var result = await _appService.DeleteInstanceAsync(new DeleteApplicationInstance(appId, instanceId));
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

        [HttpGet("{appId}/instances/{instanceId}/health")]
        [SwaggerOperation(OperationId = "health")]
        [RequirePermissionKey(ApplicationPermissions.ReadKey)]
        [ProducesResponseType(200, Type = typeof(HealthStatusResponse))]
        [ProducesResponseType(404)]
        [ProducesResponseType(503)]
        public async Task<ActionResult<HealthStatusResponse>> GetInstanceHealth([FromRoute] Guid appId, [FromRoute] Guid instanceId)
        {
            var app = await _appService.GetApplicationByIdAsync(appId);
            if (app is null)
                return NotFound(new { error = $"Application with ID '{appId}' not found." });

            var instance = app.Instances.FirstOrDefault(i => i.Id == instanceId);
            if (instance is null)
                return NotFound(new { error = $"Instance with ID '{instanceId}' not found." });

            if (instance.HealthUri is null)
                return NotFound(new { error = "Instance does not have a health check URL configured." });

            var lookup = _healthService.LookupMonitor(instance.HealthUri.ToString(), instance.EnvironmentId);
            if (lookup.FeedUnavailable)
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Uptime Kuma metrics are unavailable.");
            if (lookup.Status is null)
                return NotFound(new { error = "No health check data available for this instance." });

            return Ok(lookup.Status);
        }

        [HttpGet("{appId}/instances/{instanceId}/api-key")]
        [SwaggerOperation(OperationId = "instanceApiKey")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [RequirePermissionKey(ApplicationPermissions.ReadInstanceAPIKey)]
        [ProducesResponseType(200, Type = typeof(string))]
        [ProducesResponseType(403)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<string>> GetInstanceApiKey([FromRoute] Guid appId, [FromRoute] Guid instanceId)
        {
            var app = await _appService.GetApplicationByIdAsync(appId);
            if (app is null)
                return NotFound(new { error = $"Application with ID '{appId}' not found." });

            var instance = app.Instances.FirstOrDefault(i => i.Id == instanceId);
            if (instance is null)
                return NotFound(new { error = $"Instance with ID '{instanceId}' not found." });

            if (instance.ApiKey is null || instance.ApiKey.Kind == SecretBindingKind.None)
                return NotFound(new { error = "This instance does not have an API key configured." });

            if (instance.ApiKey.Kind == SecretBindingKind.AzureKeyVault)
            {
                // Return vault metadata; actual secret retrieval uses the secret provider reveal endpoint
                return Ok(new { kind = "AzureKeyVault", secretName = instance.ApiKey.AzureKeyVault?.SecretName, providerId = instance.ApiKey.AzureKeyVault?.ProviderId });
            }

            var result = await _appService.GetInstanceApiKeyAsync(appId, instanceId);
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

        // Pipelines
        [HttpPost("{appId}/pipelines")]
        [SwaggerOperation(OperationId = "pipelinesPOST")]
        [RequirePermissionKey(ApplicationPermissions.CreateInstanceKey)]
        [ProducesResponseType(201, Type = typeof(ApplicationPipeline))]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationPipeline>> CreatePipeline([FromRoute] Guid appId, [FromBody] CreateApplicationPipeline command)
        {
            var merged = command with { ApplicationId = appId };
            var result = await _appService.CreatePipelineAsync(merged);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.Conflict => Conflict(new { error = result.Error }),
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Created(string.Empty, result.Value);
        }

        [HttpPut("{appId}/pipelines/{pipelineId}")]
        [SwaggerOperation(OperationId = "pipelinesPUT")]
        [RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
        [ProducesResponseType(200, Type = typeof(ApplicationPipeline))]
        [ProducesResponseType(404)]
        [ProducesResponseType(409)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationPipeline>> UpdatePipeline([FromRoute] Guid appId, [FromRoute] Guid pipelineId, [FromBody] UpdateApplicationPipeline command)
        {
            var merged = command with { ApplicationId = appId, PipelineId = pipelineId };
            var result = await _appService.UpdatePipelineAsync(merged);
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

        [HttpDelete("{appId}/pipelines/{pipelineId}")]
        [SwaggerOperation(OperationId = "pipelinesDELETE")]
        [RequirePermissionKey(ApplicationPermissions.DeleteInstanceKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeletePipeline([FromRoute] Guid appId, [FromRoute] Guid pipelineId)
        {
            var result = await _appService.DeletePipelineAsync(new DeleteApplicationPipeline(appId, pipelineId));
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

        // Dependencies
        [HttpPost("{appId}/instances/{instanceId}/dependencies")]
        [SwaggerOperation(OperationId = "dependenciesPOST")]
        [RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
        [ProducesResponseType(201, Type = typeof(ApplicationInstanceDependency))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationInstanceDependency>> CreateDependency([FromRoute] Guid appId, [FromRoute] Guid instanceId, [FromBody] CreateApplicationDependency command)
        {
            var merged = command with { ApplicationId = appId, InstanceId = instanceId };
            var result = await _appService.CreateDependencyAsync(merged);
            if (!result.IsSuccess)
            {
                return result.ErrorType switch
                {
                    ErrorType.NotFound => NotFound(new { error = result.Error }),
                    _ => BadRequest(new { error = result.Error })
                };
            }
            return Created(string.Empty, result.Value);
        }

        [HttpPut("{appId}/instances/{instanceId}/dependencies/{dependencyId}")]
        [SwaggerOperation(OperationId = "dependenciesPUT")]
        [RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
        [ProducesResponseType(200, Type = typeof(ApplicationInstanceDependency))]
        [ProducesResponseType(404)]
        [ProducesResponseType(400)]
        public async Task<ActionResult<ApplicationInstanceDependency>> UpdateDependency([FromRoute] Guid appId, [FromRoute] Guid instanceId, [FromRoute] Guid dependencyId, [FromBody] UpdateApplicationDependency command)
        {
            var merged = command with { ApplicationId = appId, InstanceId = instanceId, DependencyId = dependencyId };
            var result = await _appService.UpdateDependencyAsync(merged);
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

        [HttpDelete("{appId}/instances/{instanceId}/dependencies/{dependencyId}")]
        [SwaggerOperation(OperationId = "dependenciesDELETE")]
        [RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
        [ProducesResponseType(204)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteDependency([FromRoute] Guid appId, [FromRoute] Guid instanceId, [FromRoute] Guid dependencyId)
        {
            var result = await _appService.DeleteDependencyAsync(new DeleteApplicationDependency(appId, instanceId, dependencyId));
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

        private Guid? GetUserId()
        {
            var userIdValue = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(userIdValue) && Guid.TryParse(userIdValue, out var parsedUserId))
                return parsedUserId;
            return null;
        }
    }
}
