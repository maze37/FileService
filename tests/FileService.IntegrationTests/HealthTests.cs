using System.Net;
using Amazon.S3.Model;
using FileService.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FileService.IntegrationTests;

public class HealthTests(IntegrationTestsWebFactory factory) : FileServiceBaseTests(factory)
{
    [Fact]
    public async Task Probes_WhenDependenciesAreReady_ReturnOk()
    {
        await AssertHealth(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Probes_WithoutMediaAssetsTable_KeepLivenessAndRestoreReadiness()
    {
        await ExecuteInDb(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE files.media_assets RENAME TO media_assets_readiness_test"));
        try
        {
            await AssertHealth(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            await ExecuteInDb(db => db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE files.media_assets_readiness_test RENAME TO media_assets"));
        }

        await AssertHealth(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Probes_WithoutRequiredBucket_KeepLivenessAndRestoreReadiness()
    {
        const string bucketName = "videos";
        await S3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucketName });
        try
        {
            await AssertHealth(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            await S3.PutBucketAsync(new PutBucketRequest { BucketName = bucketName });
        }

        await AssertHealth(HttpStatusCode.OK);
    }

    private async Task AssertHealth(HttpStatusCode expectedReadiness)
    {
        using var readiness = await AppHttpClient.GetAsync("/health/ready");
        using var liveness = await AppHttpClient.GetAsync("/health/live");
        Assert.Equal(expectedReadiness, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }
}
