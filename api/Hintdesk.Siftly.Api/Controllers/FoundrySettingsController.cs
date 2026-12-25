using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/foundry-settings")]
public sealed class FoundrySettingsController(
    ApplicationDbContext database,
    CurrentMailbox currentMailbox,
    FoundrySecretProtector protector,
    IDecisionApiClient decisionClient) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<FoundrySettingsResponse>> Get(CancellationToken cancellationToken)
    {
        var mailbox = await database.Mailboxes.SingleOrDefaultAsync(
            item => item.Id == currentMailbox.RequireMailboxId(), cancellationToken);
        if (mailbox is null)
        {
            return Unauthorized();
        }

        return Ok(new FoundrySettingsResponse(
            mailbox.FoundryEndpoint,
            mailbox.FoundryDeploymentName,
            !string.IsNullOrEmpty(mailbox.FoundryEncryptedApiKey)));
    }

    [HttpPut]
    public async Task<ActionResult<FoundrySettingsResponse>> Update(
        UpdateFoundrySettingsRequest request,
        CancellationToken cancellationToken)
    {
        var endpoint = request.Endpoint.Trim().TrimEnd('/');
        var deploymentName = request.DeploymentName.Trim();
        if (!FoundryEndpoint.IsValid(endpoint) || string.IsNullOrWhiteSpace(deploymentName))
        {
            return BadRequest(new { error = "Enter a valid Azure Foundry HTTPS resource endpoint and deployment name." });
        }

        var mailbox = await database.Mailboxes.SingleOrDefaultAsync(
            item => item.Id == currentMailbox.RequireMailboxId(), cancellationToken);
        if (mailbox is null)
        {
            return Unauthorized();
        }

        var hasNewKey = !string.IsNullOrEmpty(request.ApiKey);
        if ((hasNewKey && (string.IsNullOrWhiteSpace(request.ApiKey) ||
                           request.ApiKey.Any(char.IsControl))) ||
            (!hasNewKey && (string.IsNullOrEmpty(mailbox.FoundryEncryptedApiKey) ||
                            !string.Equals(mailbox.FoundryEndpoint, endpoint, StringComparison.OrdinalIgnoreCase))))
        {
            return BadRequest(new { error = "Provide an API key for the Foundry endpoint." });
        }

        mailbox.FoundryEndpoint = endpoint;
        mailbox.FoundryDeploymentName = deploymentName;
        if (hasNewKey)
        {
            mailbox.FoundryEncryptedApiKey = protector.Protect(request.ApiKey!);
        }
        await database.SaveChangesAsync(cancellationToken);

        return Ok(new FoundrySettingsResponse(mailbox.FoundryEndpoint, mailbox.FoundryDeploymentName, true));
    }

    [HttpPost("test")]
    public async Task<ActionResult<TestFoundryConnectionResponse>> Test(
        TestFoundryConnectionRequest request,
        CancellationToken cancellationToken)
    {
        var endpoint = request.Endpoint.Trim().TrimEnd('/');
        var deploymentName = request.DeploymentName.Trim();
        if (!FoundryEndpoint.IsValid(endpoint) || string.IsNullOrWhiteSpace(deploymentName))
        {
            return BadRequest(new { error = "Enter a valid Azure Foundry HTTPS project endpoint and deployment name." });
        }

        var mailbox = await database.Mailboxes.SingleOrDefaultAsync(
            item => item.Id == currentMailbox.RequireMailboxId(), cancellationToken);
        if (mailbox is null)
        {
            return Unauthorized();
        }

        var apiKey = request.ApiKey;
        if (string.IsNullOrEmpty(apiKey))
        {
            if (string.IsNullOrEmpty(mailbox.FoundryEncryptedApiKey) ||
                !string.Equals(mailbox.FoundryEndpoint, endpoint, StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { error = "Provide an API key for the Foundry endpoint." });
            }

            apiKey = protector.Unprotect(mailbox.FoundryEncryptedApiKey);
        }
        else if (apiKey.Any(char.IsControl))
        {
            return BadRequest(new { error = "Provide a valid API key for the Foundry endpoint." });
        }

        try
        {
            var result = await decisionClient.TestConnectionAsync(
                endpoint,
                deploymentName,
                apiKey,
                cancellationToken);
            return Ok(new TestFoundryConnectionResponse(result.ModelName));
        }
        catch (HttpRequestException exception)
        {
            var detail = exception.StatusCode.HasValue
                ? $"Azure Foundry returned HTTP {(int)exception.StatusCode.Value}. {exception.Message}"
                : "Azure Foundry could not be reached.";
            return StatusCode(StatusCodes.Status502BadGateway, new { error = detail });
        }
        catch (InvalidOperationException)
        {
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Azure Foundry returned an invalid response." });
        }
    }
}
