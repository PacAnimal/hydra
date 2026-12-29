using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;

namespace Styx;

/// <summary>
/// A hub protocol that writes what <paramref name="inner"/> writes, byte for byte, into its output in pieces that double
/// from <see cref="Constants.TransportFirstPieceBytes"/> to <see cref="Constants.TransportLargestPieceBytes"/>. A transport
/// pipe asked for no size hands out 4 KiB segments, each a pooled array held until the transport sends it, and a large
/// message would hold far more of them than a small machine's pool keeps. Capped doubling holds a few arrays of each size,
/// none much larger than what is left. A message that fits the span the output already has is written as it always was.
/// </summary>
public sealed class LargePieceHubProtocol(IHubProtocol inner) : IHubProtocol
{
    public IHubProtocol Inner => inner;

    public string Name => inner.Name;
    public int Version => inner.Version;
    public TransferFormat TransferFormat => inner.TransferFormat;

    public bool IsVersionSupported(int version) => inner.IsVersionSupported(version);

    public bool TryParseMessage(ref ReadOnlySequence<byte> input, IInvocationBinder binder, [NotNullWhen(true)] out HubMessage? message) =>
        inner.TryParseMessage(ref input, binder, out message);

    public void WriteMessage(HubMessage message, IBufferWriter<byte> output) => inner.WriteMessage(message, new LargePieces(output));

    public ReadOnlyMemory<byte> GetMessageBytes(HubMessage message) => inner.GetMessageBytes(message);

    // passes the first ask through, and asks for a piece twice the last, up to the largest, whenever the one it holds cannot
    // take what is asked
    private sealed class LargePieces(IBufferWriter<byte> output) : IBufferWriter<byte>
    {
        private Memory<byte> _piece;
        private int _next;

        public void Advance(int count)
        {
            output.Advance(count);
            _piece = _piece[count..];
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            if (!_piece.IsEmpty && _piece.Length >= sizeHint) return _piece;
            if (_next == 0)
            {
                _next = Constants.TransportFirstPieceBytes;
                return _piece = output.GetMemory(sizeHint);
            }
            _piece = output.GetMemory(Math.Max(sizeHint, _next));
            _next = Math.Min(Constants.TransportLargestPieceBytes, 2 * _next);
            return _piece;
        }

        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }
}
