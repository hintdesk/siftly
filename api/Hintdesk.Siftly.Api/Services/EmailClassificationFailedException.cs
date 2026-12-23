namespace Hintdesk.Siftly.Api.Services;

public sealed class EmailClassificationFailedException(bool foundrySettingsMissing = false)
    : Exception(foundrySettingsMissing
        ? FoundryConfigurationMissingException.Description
        : "One or more emails could not be classified.")
{
}
