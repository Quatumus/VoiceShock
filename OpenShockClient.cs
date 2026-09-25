using System;
using System.Net.Http;
using OpenShock.SDK.CSharp;

namespace VoiceShock;

public static class OpenShockClient
{
    public const string DefaultApiBaseUrl = "https://api.openshock.app/";

    public const string ApiBaseUrlSettingKey = "OpenShockApiBaseUrl";

    private static readonly HttpClient _httpClient = new HttpClient
    {
        BaseAddress = new System.Uri(DefaultApiBaseUrl),
        DefaultRequestHeaders =
        {
            { "User-Agent", "VoiceShock/1.0.0" },
            { "Accept", "application/json" }
        }
    };

    public static HttpClient HttpClient => _httpClient;

    public static string CurrentApiBaseUrl { get; private set; } = DefaultApiBaseUrl;

    public static OpenShockApiClient ApiClient { get; private set; } = new OpenShockApiClient(_httpClient);

    public static void Initialize(string token, string? apiBaseAddress = null)
    {
        var baseAddress = (!string.IsNullOrWhiteSpace(apiBaseAddress) && TryNormalizeApiBaseUrl(apiBaseAddress, out var normalized))
            ? normalized
            : DefaultApiBaseUrl;

        _httpClient.BaseAddress = new Uri(baseAddress);
        CurrentApiBaseUrl = baseAddress;

        // Remove existing token header if present
        if (_httpClient.DefaultRequestHeaders.Contains("OpenShockToken"))
        {
            _httpClient.DefaultRequestHeaders.Remove("OpenShockToken");
        }

        _httpClient.DefaultRequestHeaders.Add("OpenShockToken", token);

        // Re-initialize ApiClient to ensure it uses the updated HttpClient state if necessary,
        // although it should be fine since it's the same instance, but good practice.
        ApiClient = new OpenShockApiClient(_httpClient);
    }

    /// <summary>
    /// Normalizes user-entered input into an absolute HTTP(S) base address with a trailing slash.
    /// Input without a scheme is treated as HTTPS; the trailing slash is added if missing.
    /// </summary>
    public static bool TryNormalizeApiBaseUrl(string? input, out string baseAddress)
    {
        baseAddress = DefaultApiBaseUrl;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var candidate = input.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        baseAddress = uri.OriginalString.TrimEnd('/') + "/";
        return true;
    }
}