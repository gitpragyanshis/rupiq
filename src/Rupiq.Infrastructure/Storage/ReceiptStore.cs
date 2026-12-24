using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Storage;

public sealed class ReceiptStore(BlobServiceClient service)
{
    private readonly BlobContainerClient container = service.GetBlobContainerClient("receipts");

    public async Task PutAsync(Bill bill, byte[] bytes, CancellationToken ct)
    {
        await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        await container.GetBlobClient(bill.BlobName).UploadAsync(new BinaryData(bytes), new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = bill.ContentType }
        }, ct);
    }

    public async Task<byte[]> ReadAsync(Bill bill, CancellationToken ct) =>
        (await container.GetBlobClient(bill.BlobName).DownloadContentAsync(ct)).Value.Content.ToArray();

    public Task DeleteAsync(Bill bill, CancellationToken ct) =>
        container.GetBlobClient(bill.BlobName).DeleteIfExistsAsync(cancellationToken: ct);
}
