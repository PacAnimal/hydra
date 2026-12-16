using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipelines;
using System.Reflection;
using Cathedral.Utils;
using Common.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Styx;
using Tests.Setup;

namespace Tests.Styx;

/// <summary>
/// What relaying costs the relay's heap per message, on one thread and one message at a time: a Send as SignalR's own
/// client writes it, arriving in a transport's pipe-sized segments, parsed by the relay's own MessagePack protocol against
/// its hub's own Send, then written to a target's pipe, as SignalR's server builds one, as the Receive the relay writes.
/// Bound pooled, a payload costs a little per message however large it is; bound as a byte[] it costs one byte per byte,
/// on the large object heap.
///
/// <para>The shared array pool keeps a fixed number of arrays of each size per CPU, so what a message costs depends on how
/// many CPUs the machine has. A relayed message must hold no more arrays of any size at once than a one-CPU machine's pool
/// keeps, or it allocates on every machine smaller than the one it was measured on.</para>
/// </summary>
[TestFixture]
public class StyxRelayAllocationTests
{
    private const int Messages = 8;
    private const int Warmup = 4;
    private static readonly int[] Sizes = [1024 * 1024, 8 * 1024 * 1024, Constants.MaxMessageMebiBytes * 1024 * 1024 - 1024];
    private static IEnumerable<int> PastTheLargestPiece => Sizes.Where(size => size > 2 * Constants.TransportLargestPieceBytes);
    // what a socket transport's pipe hands a parser at a time
    private static readonly int TransportSegment = 4 * 1024;

    // what is left per message is the parsed invocation, its argument array and a payload's segment list, which holds a
    // pooled buffer for each segment
    private static readonly int PerMessageBudget = 16 * 1024;
    private const int PerSegmentBudget = 128;
    private static readonly string[] ToReceiver = ["receiver"];

    private WebApplication? _relay;
    private IHubProtocol _protocol = null!;

    [OneTimeSetUp]
    public void BuildRelay()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddStyxRelay(StyxAuth.V1Only(StyxTestServer.TestPassword), new StyxOptions(false), behindProxy: false);
        // the services alone: nothing here listens
        _relay = builder.Build();
        _protocol = _relay.Services.GetServices<IHubProtocol>().Single(protocol => protocol.Name == "messagepack");
    }

    [OneTimeTearDown]
    public async Task DisposeRelay()
    {
        if (_relay != null) await _relay.DisposeAsync();
    }

    [TestCaseSource(nameof(Sizes))]
    public void RelayingAllocatesFarLessThanItRelays(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(StyxHub)), _protocol);
        Assert.That(relayed.PerMessage, Is.LessThan(PerMessageBudget + PerSegmentBudget * (size / SegmentedBuffer.SegmentSize + 1)));
    }

    [TestCaseSource(nameof(Sizes))]
    public void RelayingHoldsNoMoreOfAnySizeThanAOneCpuPoolKeeps(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(StyxHub)), _protocol);
        Assert.That(relayed.Held.MostHeldAtOnce.Values, Has.All.LessThanOrEqualTo(SharedPoolHolding.ArraysKeptPerSizeOnOneCpu), relayed.Held.ToString);
    }

    // the control: the payload bound as the byte[] a client sends costs the whole payload per message
    [TestCaseSource(nameof(Sizes))]
    public void RelayingAByteArrayBreaksTheBudget(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(IStyxServer<byte[]>)), _protocol);
        Assert.That(relayed.PerMessage, Is.GreaterThan(size));
    }

    // the control: written as SignalR writes it, into a pipe that hands out its own segment size, a message holds more
    // arrays of one size than a one-CPU pool keeps
    [TestCaseSource(nameof(Sizes))]
    public void WritingInTheTransportsOwnSegmentsHoldsMoreThanAOneCpuPoolKeeps(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(StyxHub)), ((LargePieceHubProtocol)_protocol).Inner);
        Assert.That(relayed.Held.MostHeldAtOnce.Values.Max(), Is.GreaterThan(SharedPoolHolding.ArraysKeptPerSizeOnOneCpu), relayed.Held.ToString);
    }

    // SignalR builds a whole message before it copies it to the transport, so both are held at once; a piece too large for
    // what is left holds more than either
    [TestCaseSource(nameof(Sizes))]
    public void RelayingHoldsNoMoreBytesThanTwoCopiesAndAPiece(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(StyxHub)), _protocol);
        Assert.That(relayed.Held.MostBytesHeldAtOnce, Is.LessThanOrEqualTo(MostBytesHeld(size)), relayed.Held.ToString);
    }

    // the control: pieces that double without a largest end in one far larger than what is left, once a message has grown
    // past the largest
    [TestCaseSource(nameof(PastTheLargestPiece))]
    public void UncappedPiecesHoldMoreBytesThanTwoCopiesAndAPiece(int size)
    {
        var relayed = Relayed(size, new HubBinder(typeof(StyxHub)), new UncappedPieces(((LargePieceHubProtocol)_protocol).Inner));
        Assert.That(relayed.Held.MostBytesHeldAtOnce, Is.GreaterThan(MostBytesHeld(size)), relayed.Held.ToString);
    }

    private static long MostBytesHeld(int size) => 2L * size + Constants.TransportLargestPieceBytes;

    // the bytes this thread allocates per message past the warmup, and the most of each pooled size one message holds at once
    private static Relay Relayed(int size, HubBinder binder, IHubProtocol protocol)
    {
        var client = new ArrayBufferWriter<byte>();
        new MessagePackHubProtocol().WriteMessage(new InvocationMessage(nameof(IStyxServer.Send), [ToReceiver, TestMessages.Opaque(size)]), client);
        var send = TransportSegments.Of(client.WrittenSpan);

        // unbounded, so a write is taken at once and this thread is the one measured throughout
        var target = new Pipe(new PipeOptions(pauseWriterThreshold: 0, useSynchronizationContext: false));
        for (var i = 0; i < Warmup; i++) RelayOne(send, size, binder, protocol, target);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Messages; i++) RelayOne(send, size, binder, protocol, target);
        var perMessage = (GC.GetAllocatedBytesForCurrentThread() - before) / Messages;

        // counted apart, since listening allocates on this thread
        using var held = new SharedPoolHolding();
        held.Start();
        RelayOne(send, size, binder, protocol, target);
        held.Stop();

        TestContext.Out.WriteLine($"relaying {size} bytes allocated {perMessage} per message, holding at most {held}");
        return new Relay(perMessage, held);
    }

    // one Send parsed and its payload written to the target as a Receive, the target then reading it all
    private static void RelayOne(ReadOnlySequence<byte> send, int size, HubBinder binder, IHubProtocol protocol, Pipe target)
    {
        var input = send;
        if (!protocol.TryParseMessage(ref input, binder, out var parsed) || parsed is not InvocationMessage message)
            throw new InvalidOperationException("the relay could not parse a Send");
        var payload = message.Arguments[1];
        try
        {
            protocol.WriteMessage(new InvocationMessage(nameof(IStyxClient.Receive), ["sender", "127.0.0.1", payload]), target.Writer);
            var flushed = target.Writer.FlushAsync();
            if (!flushed.IsCompleted) throw new InvalidOperationException("the target's pipe did not take the write at once");
            flushed.GetAwaiter().GetResult();
            if (!target.Reader.TryRead(out var written)) throw new InvalidOperationException("the target's pipe holds nothing");
            if (written.Buffer.Length < size) throw new InvalidOperationException($"the target was written {written.Buffer.Length} bytes");
            target.Reader.AdvanceTo(written.Buffer.End);
        }
        finally
        {
            (payload as IDisposable)?.Dispose();
        }
    }

    private sealed record Relay(long PerMessage, SharedPoolHolding Held);

    // binds a Send as the relay does: by the parameters of the hub's own method
    private sealed class HubBinder(Type hub) : IInvocationBinder
    {
        private readonly Type[] _send = [.. hub.GetMethod(nameof(IStyxServer.Send), BindingFlags.Public | BindingFlags.Instance)!
            .GetParameters().Select(parameter => parameter.ParameterType)];

        public IReadOnlyList<Type> GetParameterTypes(string methodName) =>
            methodName == nameof(IStyxServer.Send) ? _send : throw new InvalidOperationException($"a client invoked {methodName}");

        public Type GetReturnType(string invocationId) => throw new InvalidOperationException("the relay invokes nothing");

        public Type GetStreamItemType(string streamId) => throw new InvalidOperationException("the relay streams nothing");
    }

    // LargePieceHubProtocol's pieces with no largest
    private sealed class UncappedPieces(IHubProtocol inner) : IHubProtocol
    {
        public string Name => inner.Name;
        public int Version => inner.Version;
        public TransferFormat TransferFormat => inner.TransferFormat;
        public bool IsVersionSupported(int version) => inner.IsVersionSupported(version);

        public bool TryParseMessage(ref ReadOnlySequence<byte> input, IInvocationBinder binder, [NotNullWhen(true)] out HubMessage? message) =>
            inner.TryParseMessage(ref input, binder, out message);

        public void WriteMessage(HubMessage message, IBufferWriter<byte> output) => inner.WriteMessage(message, new Pieces(output));

        public ReadOnlyMemory<byte> GetMessageBytes(HubMessage message) => inner.GetMessageBytes(message);

        private sealed class Pieces(IBufferWriter<byte> output) : IBufferWriter<byte>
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
                _next *= 2;
                return _piece;
            }

            public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
        }
    }

    // a record in a transport's segments, built once so that splitting it is not measured
    private sealed class TransportSegments : ReadOnlySequenceSegment<byte>
    {
        private TransportSegments(ReadOnlyMemory<byte> memory, long runningIndex)
        {
            Memory = memory;
            RunningIndex = runningIndex;
        }

        public static ReadOnlySequence<byte> Of(ReadOnlySpan<byte> record)
        {
            var first = new TransportSegments(record[..Math.Min(TransportSegment, record.Length)].ToArray(), 0);
            var last = first;
            for (var offset = TransportSegment; offset < record.Length; offset += TransportSegment)
            {
                var next = new TransportSegments(record.Slice(offset, Math.Min(TransportSegment, record.Length - offset)).ToArray(), offset);
                last.Next = next;
                last = next;
            }
            return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
        }
    }
}
