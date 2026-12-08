using System.Security.Cryptography;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Aplicativo.Api.Data.Context;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class ComprovanteService(LogTrackDbContext db, IConfiguration configuration, ILogger<ComprovanteService> logger)
{
    public const int MaxBytes = 10 * 1024 * 1024;

    private BlobContainerClient Container
    {
        get
        {
            var account = configuration["BlobStorage:AccountName"];
            var container = configuration["BlobStorage:ContainerName"];
            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(container))
                throw new InvalidOperationException("Configure BlobStorage__AccountName e BlobStorage__ContainerName na API.");
            return new BlobServiceClient(new Uri($"https://{account}.blob.core.windows.net"),
                new DefaultAzureCredential()).GetBlobContainerClient(container);
        }
    }

    public async Task<string?> SalvarAsync(Guid id, IFormFile arquivo, CancellationToken token)
    {
        if (arquivo.Length is <= 0 or > MaxBytes)
            throw new ArgumentException("O comprovante deve ter até 10 MB.");

        // O nome e o Content-Type enviados pelo cliente não são confiáveis.
        await using var input = arquivo.OpenReadStream();
        using var content = new MemoryStream();
        await input.CopyToAsync(content, token);
        if (content.Length != arquivo.Length || content.Length > MaxBytes)
            throw new ArgumentException("O comprovante excede 10 MB.");
        var bytes = content.ToArray();
        var format = DetectarFormato(bytes) ?? throw new ArgumentException("Envie um PDF, JPG ou PNG válido.");

        var movement = await db.Movimentacoes.SingleOrDefaultAsync(x => x.Id == id, token);
        if (movement is null) return null;
        if (movement.ManutencaoId.HasValue || movement.NumeroParcela.HasValue)
            throw new ArgumentException("Este lançamento não aceita comprovante manual.");

        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var key = $"{format.Folder}/{id:D}/{hash}{format.Extension}";
        var blob = Container.GetBlobClient(key);
        content.Position = 0;
        await blob.UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = format.ContentType }
        }, token);
        var previousKey = movement.ChaveComprovante;
        movement.ChaveComprovante = key;
        movement.AtualizadoEmUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(token);
        if (previousKey is not null && previousKey != key &&
            (previousKey.StartsWith($"imagens/{id:D}/", StringComparison.Ordinal) ||
             previousKey.StartsWith($"pdf/{id:D}/", StringComparison.Ordinal)))
        {
            try { await Container.GetBlobClient(previousKey).DeleteIfExistsAsync(cancellationToken: token); }
            catch (RequestFailedException ex)
            {
                logger.LogWarning(ex, "Comprovante antigo não removido da movimentação {MovimentacaoId}", id);
            }
        }
        return key;
    }

    public async Task<(Stream Content, string ContentType)?> AbrirAsync(Guid id, CancellationToken token)
    {
        var key = await db.Movimentacoes.AsNoTracking().Where(x => x.Id == id)
            .Select(x => x.ChaveComprovante).SingleOrDefaultAsync(token);
        if (key is null) return null;
        if (!key.StartsWith($"imagens/{id:D}/", StringComparison.Ordinal) &&
            !key.StartsWith($"pdf/{id:D}/", StringComparison.Ordinal))
            throw new InvalidOperationException("Chave de comprovante inválida.");
        try
        {
            var download = await Container.GetBlobClient(key).DownloadStreamingAsync(cancellationToken: token);
            return (download.Value.Content, download.Value.Details.ContentType);
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { return null; }
    }

    private static (string Folder, string Extension, string ContentType)? DetectarFormato(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith("%PDF-"u8) &&
            System.Text.Encoding.ASCII.GetString(bytes.AsSpan(Math.Max(0, bytes.Length - 1024))).Contains("%%EOF", StringComparison.Ordinal))
            return ("pdf", ".pdf", "application/pdf");
        if (bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }))
            return ("imagens", ".png", "image/png");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) && bytes.AsSpan().EndsWith(new byte[] { 0xff, 0xd9 }))
            return ("imagens", ".jpg", "image/jpeg");
        return null;
    }
}
