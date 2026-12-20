using System.Net.Http.Headers;
using System.Text;

namespace Fuse.Core.Areas.KumaIntegration;

internal static class KumaMetricsRequest
{
    public static bool IsMonitorMetric(string line) =>
        line.StartsWith("# TYPE monitor_status gauge", StringComparison.Ordinal) ||
        line.StartsWith("monitor_status{", StringComparison.Ordinal);

    public static HttpRequestMessage Create(Uri baseUri, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/metrics"));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            // Kuma uses the API key as the Basic password, with an empty username.
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + apiKey));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }
        return request;
    }
}
