using System.Text.Json;
using FileService.IntegrationTests.Infrastructure;

namespace FileService.IntegrationTests;

public class SwaggerTests(IntegrationTestsWebFactory factory) : FileServiceBaseTests(factory)
{
    [Fact]
    public async Task SwaggerDocument_DescribesFileUpload()
    {
        using var response = await AppHttpClient.GetAsync("/swagger/v1/swagger.json");
        response.EnsureSuccessStatusCode();

        await using var content = await response.Content.ReadAsStreamAsync();
        using var document = await JsonDocument.ParseAsync(content);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.GetProperty("/api/files/upload/initiate").TryGetProperty("post", out _));
    }
}
