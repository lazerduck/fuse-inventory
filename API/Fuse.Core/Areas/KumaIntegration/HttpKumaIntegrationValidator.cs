namespace Fuse.Core.Areas.KumaIntegration;

public class HttpKumaIntegrationValidator(IHttpClientFactory httpClientFactory) : IKumaIntegrationValidator
{
    public async Task<bool> ValidateAsync(Uri baseUri, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || !baseUri.IsAbsoluteUri ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            return false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var client = httpClientFactory.CreateClient("kuma-validator");
            using var request = KumaMetricsRequest.Create(baseUri, apiKey);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode ||
                string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                return false;

            // A login page can return 200. An empty installation can still expose
            // the metric definition before it has any monitor samples.
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
            while (await reader.ReadLineAsync(timeout.Token) is { } line)
            {
                if (line.StartsWith("# TYPE monitor_status gauge", StringComparison.Ordinal) ||
                    line.StartsWith("monitor_status{", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return false;
        }
    }
}
