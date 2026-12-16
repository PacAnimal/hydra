using System.Buffers;
using Cathedral.Utils;

namespace Hydra.Relay;

public class RelayEncryption(string key, IWorldState? peerState = null)
{
    private readonly SimpleAes _aes = new(key);
    private readonly SimpleAesKey _localKey = SimpleAes.GenerateKey(key);
    private readonly IWorldState _peerState = peerState ?? new WorldState();

    /// <summary>
    /// Safe to call concurrently. One salt per connection keeps the AES-GCM key constant, so nonce uniqueness is
    /// the whole defence (GCM reuse leaks the XOR of two plaintexts and hands out forgeries), and it holds:
    /// <c>Iv96.Next</c> draws from a process-wide <c>Interlocked</c> counter, across lanes and instances alike. The frame
    /// is pooled, for the caller to dispose once sent.
    /// </summary>
    public async ValueTask<BufferPool> Encrypt(byte[] payload, CancellationToken cancel = default) =>
        await _aes.EncryptToPool(payload, _localKey, cancel);

    // as Decrypt, for a frame bound into pooled segments: aes-gcm opens one contiguous span, so it is gathered into one first
    public async ValueTask<BufferPool> Decrypt(string sourceHost, SegmentedBuffer payload, CancellationToken cancel = default)
    {
        using var frame = BufferPool.Create(checked((int)payload.Length));
        payload.ToSequence().CopyTo(frame.AsSpan());
        return await Decrypt(sourceHost, frame.AsReadOnlyMemory(), cancel);
    }

    // a peer's key is derived once per salt it sends, and cached only once a frame proves it; the plaintext is pooled,
    // and the caller disposes it
    public async ValueTask<BufferPool> Decrypt(string sourceHost, ReadOnlyMemory<byte> payload, CancellationToken cancel = default)
    {
        var cached = await _peerState.GetRemoteKey(sourceHost);
        if (cached is { } known && payload.Span.StartsWith(known.Salt))
            return await _aes.DecryptToPool(payload, known, false, cancel);

        var derived = SimpleAes.ExtractKey(key, payload);
        var decrypted = await _aes.DecryptToPool(payload, derived, false, cancel);
        await _peerState.SetRemoteKey(sourceHost, derived);
        return decrypted;
    }
}
