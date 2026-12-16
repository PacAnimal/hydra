using Cathedral.Utils;
using Common.DTO;
using Common.Interfaces;
using Hydra.FileTransfer;
using Hydra.Relay;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Relay;

/// <summary>
/// What a file transfer costs the heap per byte it moves, through a real relay connection with no hub connection under it:
/// the sending service's chunks through the connection's queue, its drain's encryption and the frame it hands the
/// transport going out, and a frame bound into segments through the connection's Receive into the receiving service
/// coming in. A chunk copied on its way through, or a frame handed over as an array of its own, costs a byte or more per
/// byte, on the large object heap. The hub protocol's own binding and writing are StyxRelayAllocationTests'.
/// </summary>
[TestFixture]
public class TransferAllocationTests
{
    private const string Key = "allocation-key";
    private const string Source = "sender";
    private static readonly string[] ToSource = [Source];
    private static readonly int FileBytes = 8 * 1024 * 1024;
    // the pools a chunk's buffers come from fill on the first few
    private const int Warmup = 4;

    // what is left going out is the encoded chunk the queue holds (base64, 4/3 of it) and the transfer's fixed buffers,
    // where a frame handed over as an array adds 4/3 more
    private const double SendBudget = 2.0;

    // coming in, every chunk-sized buffer is pooled and what is left is per message or per file,
    // where an array per chunk adds at least one
    private const double ReceiveBudget = 0.25;

    private string _root = null!;
    private string _file = null!;

    [SetUp]
    public async Task SetUp()
    {
        _root = TestPaths.FreshFixtureRoot(nameof(TransferAllocationTests));
        _file = Path.Combine(_root, "random.bin");
        // random from a fixed seed, so gzip leaves it as large as it was and every run moves the same bytes
        var bytes = new byte[FileBytes];
        new Random(FileBytes).NextBytes(bytes);
        await File.WriteAllBytesAsync(_file, bytes);
    }

    [Test]
    public async Task SendingAllocatesLittleMoreThanTheEncodedChunks() =>
        Assert.That(await SendingPerByte(_ => { }), Is.LessThan(SendBudget));

    // the control: the frame handed over as an array of its own is over the budget
    [Test]
    public async Task SendingAFrameAsAnArrayBreaksTheBudget() =>
        Assert.That(await SendingPerByte(frame => GC.KeepAlive(frame.ToArray())), Is.GreaterThan(SendBudget));

    [Test]
    public async Task ReceivingAllocatesFarLessThanItReceives() =>
        Assert.That(await ReceivingPerByte(new RelayConnection(TransitionTestHelper.TestConfig, NullLogger<RelayConnection>.Instance, new WorldState())),
            Is.LessThan(ReceiveBudget));

    // the control: a chunk copied out of the frame it arrived in is over the budget
    [Test]
    public async Task ReceivingACopiedChunkBreaksTheBudget() =>
        Assert.That(await ReceivingPerByte(new CopyingConnection()), Is.GreaterThan(ReceiveBudget));

    // the file sent twice through one connection, the second measured; handed sees each frame as the transport would
    private async Task<double> SendingPerByte(Action<ReadOnlyMemory<byte>> handed)
    {
        var framed = new Boxed<long>(0);
        await using var sender = Sending.Open(frame =>
        {
            framed.Value += frame.Length;
            handed(frame);
        });
        await sender.Transfer(_file);

        framed.Value = 0;
        var before = GC.GetTotalAllocatedBytes(precise: true);
        await sender.Transfer(_file);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        var perByte = (double)allocated / FileBytes;
        TestContext.Out.WriteLine($"sending {FileBytes} bytes as {framed.Value} framed allocated {allocated}, {perByte:F2} per byte");
        Assert.That(framed.Value, Is.GreaterThanOrEqualTo(FileBytes), "the premise: the file did not compress, so all of it was framed");
        return perByte;
    }

    // every frame of one transfer through receiver's Receive, the chunks past the warmup measured
    private async Task<double> ReceivingPerByte(RelayConnection receiver)
    {
        var frames = new List<byte[]>();
        await using (var sender = Sending.Open(frame => frames.Add(frame.ToArray()))) await sender.Transfer(_file);
        // Start, the chunks, Done, then the transfer's sentinel, which is not delivered
        frames.RemoveAt(frames.Count - 1);
        var chunks = frames.Count - 2;
        Assert.That(chunks, Is.GreaterThan(Warmup * 2), "the premise: enough chunks to measure past the warmup");

        var dialog = new FakeFileTransferDialog();
        var replies = new FakeRelay();
        var destination = TestPaths.FreshDirectory(Path.Combine(_root, "received"));
        using var service = new FileTransferService(dialog, new FakeDropTargetResolver(destination), NullLogger<FileTransferService>.Instance);
        using var connection = receiver;
        using var session = new CancellationTokenSource();
        connection.BeginSession(new UnusedServer(), new RelayEncryption(Key), session.Token);
        connection.MessageReceived += new Delivery(service, replies).To;

        using (var request = await new RelayEncryption(Key).Encrypt(MessageSerializer.Encode(MessageKind.FileTransferRequest, new FileTransferRequestMessage())))
            await Receive(connection, request.AsReadOnlySpan());
        foreach (var frame in frames.Take(1 + Warmup)) await Receive(connection, frame);

        long received = 0;
        var before = GC.GetTotalAllocatedBytes(precise: true);
        foreach (var frame in frames.Skip(1 + Warmup).Take(chunks - Warmup))
        {
            received += frame.Length;
            await Receive(connection, frame);
        }
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        await Receive(connection, frames[^1]);

        var perByte = (double)allocated / received;
        TestContext.Out.WriteLine($"receiving {received} bytes allocated {allocated}, {perByte:F2} per byte");
        Assert.That(dialog.LastState, Is.EqualTo("completed"), "the premise: the file arrived whole");
        return perByte;
    }

    // what the connection receives, handed to the service as the input router hands it
    private sealed record Delivery(FileTransferService Service, IRelaySender Replies)
    {
        public async Task To(string host, MessageKind kind, ReadOnlyMemory<byte> body) => await Service.OnMessage(host, kind, body, Replies);
    }

    // a frame bound as the hub protocol binds one
    private static Task Receive(RelayConnection connection, ReadOnlySpan<byte> frame) => connection.Receive(Source, "127.0.0.1", SegmentedBuffer.From(frame));

    /// <summary>
    /// A relay connection with its lanes drained into a hand-off rather than a hub connection, and a file transfer service
    /// sending through it.
    /// </summary>
    private sealed class Sending : IAsyncDisposable
    {
        private readonly RelayConnection _connection = new(TransitionTestHelper.TestConfig, NullLogger<RelayConnection>.Instance, new WorldState());
        private readonly ConnectionCancellation _disco = new(CancellationToken.None);
        private readonly FileTransferService _service =
            new(new FakeFileTransferDialog(), new FakeDropTargetResolver(""), NullLogger<FileTransferService>.Instance);
        private Task _drains = Task.CompletedTask;

        public static Sending Open(Action<ReadOnlyMemory<byte>> handed)
        {
            var sending = new Sending();
            sending._connection.BeginSession(new UnusedServer(), new RelayEncryption(Key), sending._disco.Token);
            sending._drains = sending._connection.DrainLanes(sending._disco, Handing(handed), Handing(handed));
            return sending;
        }

        private static Func<string[], ReadOnlyMemory<byte>, Task> Handing(Action<ReadOnlyMemory<byte>> handed) => async (_, frame) =>
        {
            handed(frame);
            await Task.CompletedTask;
        };

        // the whole file as a slave streams it: everything rides the bulk lane, so once a reliable send behind Done has
        // been handed over, so has Done
        public async Task Transfer(string file)
        {
            await _service.ExecuteStreamRequest([file], Source, _connection);
            await _connection.SendReliableAsync(ToSource, MessageSerializer.Encode(MessageKind.FileTransferStart, new FileTransferStartMessage([], 0)))
                .AsTask().WaitAsync(TestBound.Bound);
        }

        public async ValueTask DisposeAsync()
        {
            await _disco.CancelAsync();
            try
            {
                await _drains;
            }
            catch (OperationCanceledException)
            {
                // the drains end on the connection's cancellation
            }
            _disco.Dispose();
            _service.Dispose();
            _connection.Dispose();
        }
    }

    // a connection whose handlers are given a copy of every body, as when a chunk is copied out of its frame
    private sealed class CopyingConnection() : RelayConnection(TransitionTestHelper.TestConfig, NullLogger<RelayConnection>.Instance, new WorldState())
    {
        protected override Task OnReceive(string sourceHost, MessageKind kind, ReadOnlyMemory<byte> body) => base.OnReceive(sourceHost, kind, body.ToArray());
    }

    // a session needs a server to be open; nothing here reaches it
    private sealed class UnusedServer : IStyxServer
    {
        public Task<RelayLoginResponse> Authenticate(RelayLogin? login) => throw new NotSupportedException(nameof(Authenticate));
        public Task<bool> Ping() => throw new NotSupportedException(nameof(Ping));
        public Task<string> GetMyIp() => throw new NotSupportedException(nameof(GetMyIp));
        public Task Send(string[] targetHosts, byte[] payload) => throw new NotSupportedException(nameof(Send));
    }
}
