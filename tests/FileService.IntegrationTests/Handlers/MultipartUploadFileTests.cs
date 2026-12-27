using System.Net;
using System.Net.Http.Json;
using FileService.Contracts;
using FileService.Contracts.Dtos;
using FileService.Domain.Enums;
using FileService.IntegrationTests.Infrastructure;

namespace FileService.IntegrationTests.Handlers;

public class MultipartUploadFileTests : FileServiceBaseTests
{
    private readonly IntegrationTestsWebFactory _factory;

    public MultipartUploadFileTests(IntegrationTestsWebFactory factory) : base(factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MultipartUpload_FullCycle_PersistsMediaFile(int expectedParts)
    {
        var entityId = Guid.NewGuid();
        byte[] data = expectedParts == 1
            ? await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Resources", "video.mp4"))
            : RandomBytes(12 * MB);
        var upload = await StartMultipartUpload(data.Length, entityId);
        Assert.Equal(expectedParts, upload.ChunkUploadUrls.Count);
        Assert.Equal(MediaStatus.UPLOADING, (await GetAsset(upload.MediaAssetId)).Status);

        var partETags = await UploadChunks(data, upload);
        using var completed = await CompleteMultipartUpload(upload, partETags);
        completed.EnsureSuccessStatusCode();

        var asset = await GetAsset(upload.MediaAssetId);
        Assert.Equal(MediaStatus.UPLOADED, asset.Status);
        Assert.Equal(data.LongLength, (await GetObjectInfo(asset)).Size);
        var message = await _factory.Broker.WaitForAsync("asset.ready.user", upload.MediaAssetId);
        Assert.Equal(entityId, message.GetProperty("entityId").GetGuid());

        using var response = await GetFile(upload.MediaAssetId);
        var file = await response.HandleResponseAsync<GetFileResponse>();
        Assert.True(file.IsSuccess);
        Assert.Equal(data, await HttpClient.GetByteArrayAsync(file.Value.DownloadUrl));
    }

    [Fact]
    public async Task Complete_WithMissingPart_RejectsRequestAndAllowsRetry()
    {
        byte[] data = RandomBytes(12 * MB);
        var upload = await StartMultipartUpload(data.Length, Guid.NewGuid());
        var partETags = await UploadChunks(data, upload);
        Assert.Equal(2, partETags.Count);

        using var rejected = await CompleteMultipartUpload(upload, [partETags[0]]);

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var asset = await GetAsset(upload.MediaAssetId);
        Assert.Equal(MediaStatus.UPLOADING, asset.Status);
        Assert.False(await ObjectExists(asset));

        using var completed = await CompleteMultipartUpload(upload, partETags);
        completed.EnsureSuccessStatusCode();
        Assert.Equal(MediaStatus.UPLOADED, (await GetAsset(upload.MediaAssetId)).Status);
    }

    [Fact]
    public async Task Complete_WithUploadIdOfAnotherAsset_LeavesBothUploadsIntact()
    {
        byte[] data = RandomBytes(KB);
        var upload = await StartMultipartUpload(data.Length, Guid.NewGuid());
        var otherUpload = await StartMultipartUpload(data.Length, Guid.NewGuid());
        var partETags = await UploadChunks(data, upload);

        using var rejected = await CompleteMultipartUpload(upload with { UploadId = otherUpload.UploadId }, partETags);

        Assert.False(rejected.IsSuccessStatusCode);
        Assert.Contains("media.asset.upload_id_mismatch", await rejected.Content.ReadAsStringAsync());
        var asset = await GetAsset(upload.MediaAssetId);
        Assert.Equal(MediaStatus.UPLOADING, asset.Status);
        Assert.False(await ObjectExists(asset));
        Assert.Equal(MediaStatus.UPLOADING, (await GetAsset(otherUpload.MediaAssetId)).Status);

        using var completed = await CompleteMultipartUpload(upload, partETags);
        completed.EnsureSuccessStatusCode();
        using var aborted = await AbortMultipartUpload(otherUpload);
        aborted.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cancel_MultipartUpload_RequiresMultipartAbort()
    {
        var upload = await StartMultipartUpload(KB, Guid.NewGuid());

        using var rejected = await CancelUpload(upload.MediaAssetId);

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal(MediaStatus.UPLOADING, (await GetAsset(upload.MediaAssetId)).Status);
        using var aborted = await AbortMultipartUpload(upload);
        aborted.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Abort_AfterUploadingPart_RemovesAssetAndInvalidatesPartUrl()
    {
        byte[] data = RandomBytes(KB);
        var upload = await StartMultipartUpload(data.Length, Guid.NewGuid());
        await UploadChunks(data, upload);

        using var aborted = await AbortMultipartUpload(upload);
        aborted.EnsureSuccessStatusCode();

        Assert.Equal(0, await CountAssets());
        var part = Assert.Single(upload.ChunkUploadUrls);
        using var oldUpload = await PutToUrl(part.UploadUrl, data);
        Assert.Equal(HttpStatusCode.NotFound, oldUpload.StatusCode);
    }

    [Fact]
    public async Task Abort_WithUploadIdOfAnotherAsset_LeavesBothUploadsIntact()
    {
        byte[] data = RandomBytes(KB);
        var upload = await StartMultipartUpload(data.Length, Guid.NewGuid());
        var otherUpload = await StartMultipartUpload(data.Length, Guid.NewGuid());

        using var rejected = await AbortMultipartUpload(upload with { UploadId = otherUpload.UploadId });

        Assert.False(rejected.IsSuccessStatusCode);
        Assert.Contains("media.asset.upload_id_mismatch", await rejected.Content.ReadAsStringAsync());
        Assert.Equal(MediaStatus.UPLOADING, (await GetAsset(upload.MediaAssetId)).Status);
        Assert.Equal(MediaStatus.UPLOADING, (await GetAsset(otherUpload.MediaAssetId)).Status);
        Assert.Single(await UploadChunks(data, upload));
        Assert.Single(await UploadChunks(data, otherUpload));

        using var firstAborted = await AbortMultipartUpload(upload);
        firstAborted.EnsureSuccessStatusCode();
        using var secondAborted = await AbortMultipartUpload(otherUpload);
        secondAborted.EnsureSuccessStatusCode();
    }

    private async Task<StartMultipartUploadResponse> StartMultipartUpload(int size, Guid entityId)
    {
        var request = new StartMultipartUploadRequest("test.mp4", "video", "video/mp4", size, "user", entityId);
        using var response = await AppHttpClient.PostAsJsonAsync("api/files/multipart/start", request);
        response.EnsureSuccessStatusCode();
        var result = await response.HandleResponseAsync<StartMultipartUploadResponse>();
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<IReadOnlyList<PartETagDto>> UploadChunks(byte[] data, StartMultipartUploadResponse upload)
    {
        var parts = new List<PartETagDto>();
        foreach (var part in upload.ChunkUploadUrls.OrderBy(part => part.PartNumber))
        {
            int offset = (part.PartNumber - 1) * upload.ChunkSize;
            int length = Math.Min(upload.ChunkSize, data.Length - offset);
            using var content = new ByteArrayContent(data, offset, length);
            using var response = await HttpClient.PutAsync(part.UploadUrl, content);
            response.EnsureSuccessStatusCode();
            Assert.NotNull(response.Headers.ETag);
            parts.Add(new PartETagDto(part.PartNumber, response.Headers.ETag.Tag.Trim('"')));
        }

        return parts;
    }

    private Task<HttpResponseMessage> CompleteMultipartUpload(
        StartMultipartUploadResponse upload,
        IReadOnlyList<PartETagDto> partETags) =>
        AppHttpClient.PostAsJsonAsync("api/files/multipart/complete",
            new CompleteMultipartUploadRequest(upload.MediaAssetId, upload.UploadId, partETags));

    private Task<HttpResponseMessage> AbortMultipartUpload(StartMultipartUploadResponse upload) =>
        AppHttpClient.PostAsJsonAsync("api/files/multipart/abort",
            new AbortMultipartUploadRequest(upload.MediaAssetId, upload.UploadId));
}
