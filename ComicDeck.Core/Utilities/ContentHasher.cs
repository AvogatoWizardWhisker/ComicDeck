using System.Security.Cryptography;

namespace ComicDeck.Core.Utilities;

/// <summary>Computes SHA-256 content hashes for reliable comic duplicate detection.</summary>
public static class ContentHasher
{
    private const int BufferSize = 128 * 1024;

    public static async Task<string> ComputeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }
}
