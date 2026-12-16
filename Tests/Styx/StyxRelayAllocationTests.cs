using System.Buffers;
using System.IO.Pipelines;
using System.Reflection;
using Common.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Styx;
using Tests.Setup;

namespace Tests.Styx;

/// <summary>
/// What relaying costs the relay's heap per message, on one thread and one message at a time: a Send as SignalR's own
/// client writes it, arriving in a transport's pipe-sized segments, parsed by the relay's own MessagePack protocol against
/// its hub's own Send, then written to a target's pipe as the Receive the relay writes. Bound pooled, a payload costs a
/// little per message however large it is; bound as a byte[] it costs one byte per byte, on the large object heap.
/// </summary>
[TestFixture]
public class StyxRelayAllocationTests
{
    private const int Messages = 16;
    private const int Warmup = 4;
    private static readonly int PayloadBytes = 1024 * 1024;
    // what a socket transport's pipe hands a parser at a time
    private static readonly int TransportSegment = 4 * 1024;

    // what is left per message is the parsed invocation, its argument array and a payload's segment list
    private static readonly int PerMessageBudget = 16 * 1024;
    private static readonly string[] ToReceiver = ["receiver"];

    private WebApplication? _relay;
    private IHubProtocol _protocol = null!;
    private ReadOnlySequence<byte> _send;

    [OneTimeSetUp]
    public void BuildRelay()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddStyxRelay(StyxAuth.V1Only(StyxTestServer.TestPassword), new StyxOptions(false), behindProxy: false);
        // the services alone: nothing here listens
        _relay = builder.Build();
        _protocol = _relay.Services.GetServices<IHubProtocol>().Single(protocol => protocol.Name == "messagepack");

        var client = new ArrayBufferWriter<byte>();
        new MessagePackHubProtocol().WriteMessage(new InvocationMessage(nameof(IStyxServer.Send), [ToReceiver, TestMessages.Opaque(PayloadBytes)]), client);
        _send = TransportSegments.Of(client.WrittenSpan);
    }

    [OneTimeTearDown]
    public async Task DisposeRelay()
    {
        if (_relay != null) await _relay.DisposeAsync();
    }

    [Test]
    public void RelayingAllocatesFarLessThanItRelays()
    {
        var perMessage = RelayedPerMessage(new HubBinder(typeof(StyxHub)));
        Assert.That(perMessage, Is.LessThan(PerMessageBudget));
    }

    // the control: the payload bound as the byte[] a client sends costs the whole payload per message
    [Test]
    public void RelayingAByteArrayBreaksTheBudget()
    {
        var perMessage = RelayedPerMessage(new HubBinder(typeof(IStyxServer<byte[]>)));
        Assert.That(perMessage, Is.GreaterThan(PayloadBytes));
    }

    // the bytes this thread allocates per message, past the warmup
    private long RelayedPerMessage(HubBinder binder)
    {
        var target = new Pipe(new PipeOptions(pauseWriterThreshold: 0, useSynchronizationContext: false));
        for (var i = 0; i < Warmup; i++) Relay(binder, target);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Messages; i++) Relay(binder, target);
        var perMessage = (GC.GetAllocatedBytesForCurrentThread() - before) / Messages;

        TestContext.Out.WriteLine($"relaying {PayloadBytes} bytes allocated {perMessage} per message");
        return perMessage;
    }

    // one Send parsed and its payload written to the target as a Receive, the target then reading it all
    private void Relay(HubBinder binder, Pipe target)
    {
        var input = _send;
        if (!_protocol.TryParseMessage(ref input, binder, out var parsed) || parsed is not InvocationMessage send)
            throw new InvalidOperationException("the relay could not parse a Send");
        var payload = send.Arguments[1];
        try
        {
            _protocol.WriteMessage(new InvocationMessage(nameof(IStyxClient.Receive), ["sender", "127.0.0.1", payload]), target.Writer);
            // an unbounded pipe takes a write at once, so this thread is the one measured throughout
            var flushed = target.Writer.FlushAsync();
            if (!flushed.IsCompleted) throw new InvalidOperationException("the target's pipe did not take the write at once");
            flushed.GetAwaiter().GetResult();
            if (!target.Reader.TryRead(out var written)) throw new InvalidOperationException("the target's pipe holds nothing");
            if (written.Buffer.Length < PayloadBytes) throw new InvalidOperationException($"the target was written {written.Buffer.Length} bytes");
            target.Reader.AdvanceTo(written.Buffer.End);
        }
        finally
        {
            (payload as IDisposable)?.Dispose();
        }
    }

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
