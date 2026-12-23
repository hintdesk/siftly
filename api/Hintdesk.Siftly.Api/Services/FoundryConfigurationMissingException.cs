namespace Hintdesk.Siftly.Api.Services;

public sealed class FoundryConfigurationMissingException()
    : InvalidOperationException(Description)
{
    public const string Description = "Configure your Azure Foundry settings before classifying emails.";
}
