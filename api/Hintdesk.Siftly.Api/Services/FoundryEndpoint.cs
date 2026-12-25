namespace Hintdesk.Siftly.Api.Services;

public static class FoundryEndpoint
{
    public static Uri BuildSystemOneUri(string endpoint) =>
        new(new Uri(endpoint).GetLeftPart(UriPartial.Authority) +
            "/providers/microsoft/v1/systemone");

    public static bool IsValid(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            uri.HostNameType != UriHostNameType.Dns ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            (!uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) &&
             !uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0)
        {
            return true;
        }

        const string projectPrefix = "/api/projects/";
        if (!path.StartsWith(projectPrefix, StringComparison.Ordinal) ||
            path.Length == projectPrefix.Length)
        {
            return false;
        }

        var projectName = path[projectPrefix.Length..];
        return projectName.All(character =>
            char.IsAsciiLetterOrDigit(character) ||
            character is '-' or '_' or '.');
    }
}
