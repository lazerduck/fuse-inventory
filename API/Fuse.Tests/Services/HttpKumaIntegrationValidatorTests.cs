using System.Net;
using Fuse.Core.Services;
using Xunit;
using Moq;
using Moq.Protected;

namespace Fuse.Tests.Services;

public class HttpKumaIntegrationValidatorTests
{
    private static IHttpClientFactory CreateMockHttpClientFactory(HttpStatusCode statusCode, bool shouldThrow = false,
        string content = "# TYPE monitor_status gauge", string mediaType = "text/plain",
        Action<HttpRequestMessage>? check = null)
    {
        var mockHandler = new Mock<HttpMessageHandler>();
        
        if (shouldThrow)
        {
            mockHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ThrowsAsync(new HttpRequestException("Connection failed"));
        }
        else
        {
            mockHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>((request, _) => check?.Invoke(request))
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = statusCode,
                    Content = new StringContent(content, System.Text.Encoding.UTF8, mediaType)
                });
        }

        var httpClient = new HttpClient(mockHandler.Object);
        
        var mockFactory = new Mock<IHttpClientFactory>();
        mockFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(httpClient);
        
        return mockFactory.Object;
    }

    [Fact]
    public async Task ValidateAsync_WithValidCredentials_ReturnsTrue()
    {
        // Arrange
        var uri = new Uri("https://kuma.example.com");
        var apiKey = "valid-api-key";
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK, check: request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(new Uri(uri, "/metrics"), request.RequestUri);
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            var credentials = Convert.FromBase64String(request.Headers.Authorization!.Parameter!);
            Assert.Equal(":" + apiKey, System.Text.Encoding.UTF8.GetString(credentials));
        });
        var validator = new HttpKumaIntegrationValidator(factory);

        // Act
        var result = await validator.ValidateAsync(uri, apiKey);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData("", "text/plain")]
    [InlineData("<html>Sign in</html>", "text/html")]
    [InlineData("<html>Sign in</html>", "text/plain")]
    [InlineData("# TYPE monitor_status gauge", "text/html")]
    public async Task ValidateAsync_RejectsSuccessWithoutMetrics(string body, string mediaType)
    {
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK, content: body, mediaType: mediaType);
        var validator = new HttpKumaIntegrationValidator(factory);
        Assert.False(await validator.ValidateAsync(new Uri("https://kuma.example.com"), "key"));
    }

    [Fact]
    public async Task ValidateAsync_WithUnauthorized_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.Unauthorized);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("https://kuma.example.com");
        var apiKey = "invalid-api-key";

        // Act
        var result = await validator.ValidateAsync(uri, apiKey);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task ValidateAsync_WithEmptyApiKey_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("https://kuma.example.com");

        // Act
        var result = await validator.ValidateAsync(uri, "");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task ValidateAsync_WithNullApiKey_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("https://kuma.example.com");

        // Act
        var result = await validator.ValidateAsync(uri, null!);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task ValidateAsync_WithRelativeUri_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("/relative/path", UriKind.Relative);

        // Act
        var result = await validator.ValidateAsync(uri, "api-key");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task ValidateAsync_WithConnectionError_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.OK, shouldThrow: true);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("https://kuma.example.com");

        // Act
        var result = await validator.ValidateAsync(uri, "api-key");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task ValidateAsync_WithServerError_ReturnsFalse()
    {
        // Arrange
        var factory = CreateMockHttpClientFactory(HttpStatusCode.InternalServerError);
        var validator = new HttpKumaIntegrationValidator(factory);
        var uri = new Uri("https://kuma.example.com");

        // Act
        var result = await validator.ValidateAsync(uri, "api-key");

        // Assert
        Assert.False(result);
    }
}
