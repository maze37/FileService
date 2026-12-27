using FileService.Contracts;
using FileService.Contracts.Dtos;
using FileService.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FileService.IntegrationTests.Handlers;

public class CheckMediaAssetExistsTests(IntegrationTestsWebFactory factory) : FileServiceBaseTests(factory)
{
    [Fact]
    public async Task Check_UnknownAsset_ReturnsMissingAndNotReady()
    {
        var result = await CheckExists(Guid.NewGuid());

        Assert.False(result.AssetExists);
        Assert.False(result.IsReady);
    }

    [Fact]
    public async Task Check_ReadinessChangesOnlyAfterCompletionAndDeletion()
    {
        byte[] data = RandomBytes(KB);
        var upload = await InitiateUpload(data);
        var uploading = await CheckExists(upload.AssetId);
        Assert.True(uploading.AssetExists);
        Assert.False(uploading.IsReady);

        using var uploaded = await PutToUrl(upload.UploadUrl, data);
        uploaded.EnsureSuccessStatusCode();
        Assert.False((await CheckExists(upload.AssetId)).IsReady);

        using var completed = await CompleteUpload(upload.AssetId);
        completed.EnsureSuccessStatusCode();
        var ready = await CheckExists(upload.AssetId);
        Assert.True(ready.AssetExists);
        Assert.True(ready.IsReady);
        Assert.Equal("video/mp4", ready.ContentType);

        using var deleted = await DeleteFile(upload.AssetId);
        deleted.EnsureSuccessStatusCode();
        var afterDelete = await CheckExists(upload.AssetId);
        Assert.True(afterDelete.AssetExists);
        Assert.False(afterDelete.IsReady);
    }

    [Fact]
    public async Task Check_LegacyReadyAssetWithoutStorageMetadata_ReturnsDeclaredContentType()
    {
        byte[] data = RandomBytes(KB);
        var upload = await InitiateUpload(data);
        using var uploaded = await PutToUrl(upload.UploadUrl, data);
        uploaded.EnsureSuccessStatusCode();
        await ExecuteInDb(async db =>
        {
            var asset = await db.MediaAssets.SingleAsync(asset => asset.Id == upload.AssetId);
            Assert.True(asset.MarkUploaded().IsSuccess);
            await db.SaveChangesAsync();
        });

        var result = await CheckExists(upload.AssetId);

        Assert.True(result.AssetExists);
        Assert.True(result.IsReady);
        Assert.Equal("video/mp4", result.ContentType);
    }

    [Fact]
    public async Task Check_CancelledAsset_ExistsAndIsNotReady()
    {
        var upload = await InitiateUpload(RandomBytes(KB));
        using var cancelled = await CancelUpload(upload.AssetId);
        cancelled.EnsureSuccessStatusCode();

        var result = await CheckExists(upload.AssetId);

        Assert.True(result.AssetExists);
        Assert.False(result.IsReady);
    }

    private async Task<CheckMediaAssetExistsAndReadyResponse> CheckExists(Guid assetId)
    {
        using var response = await AppHttpClient.GetAsync($"api/files/{assetId}/exists");
        response.EnsureSuccessStatusCode();
        var result = await response.HandleResponseAsync<CheckMediaAssetExistsAndReadyResponse>();
        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
