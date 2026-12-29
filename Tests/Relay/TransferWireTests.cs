using System.Buffers;
using System.Text;
using Cathedral.Extensions;
using Cathedral.Utils;
using Hydra.Relay;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Options;
using Tests.Setup;

namespace Tests.Relay;

/// <summary>
/// The pooled send and receive paths change nothing on the wire. A message is the bytes the array-built encoder wrote, a
/// chunk encoded from a slice is the record its byte[] twin encodes to, a frame encrypted into a pool opens with the
/// array decryptor and the reverse, and the hub protocol writes and reads the payload as the same bin a byte[] is.
/// </summary>
[TestFixture]
public class TransferWireTests
{
    private const string Key = "wire-key";
    private static readonly int[] Sizes = [0, 1, 2, 3, 255, 256 * 1024, 256 * 1024 + 1];

    // the encoder these paths replaced: the json to its own array, then copied behind the kind byte
    private static byte[] ArrayEncoded<T>(MessageKind kind, T message) => [(byte)kind, .. message.ToSaneJsonBytes(MessageSerializer.EncodeOptions)];

    // a file chunk as its record was declared, with a byte[]
    private static object ArrayFileTransferChunk(int sequence, byte[] data) => new { Sequence = sequence, Data = data };

    private static IEnumerable<TestCaseData> Messages()
    {
        const string text = "plain, æøå, 🎉 and \"quotes\" <b>&amp;</b> \u0001 \u2028";
        yield return new TestCaseData(MessageKind.MouseMove, new MouseMoveMessage("host:1", -5, 1080)).SetArgDisplayNames("MouseMove");
        yield return new TestCaseData(MessageKind.Osd, new OsdMessage(text)).SetArgDisplayNames("Osd");
        yield return new TestCaseData(MessageKind.ClipboardPush, new ClipboardPushMessage(text, "selection 🎉", TestMessages.Opaque(4099), "<p>" + text + "</p>",
            TestMessages.Opaque(77), true)).SetArgDisplayNames("ClipboardPush");
        yield return new TestCaseData(MessageKind.ClipboardStreamBegin,
            new ClipboardStreamBeginMessage(long.MaxValue, MessageKind.ClipboardPullResponse, 600_000, ulong.MaxValue, 42, 7)).SetArgDisplayNames("Begin");
        yield return new TestCaseData(MessageKind.FileTransferStart, new FileTransferStartMessage(["a.txt", "ø/🎉.bin"], 123_456_789_012)).SetArgDisplayNames("Start");
        yield return new TestCaseData(MessageKind.FileTransferDone, new FileTransferDoneMessage(99, TestMessages.Opaque(32))).SetArgDisplayNames("Done");
        yield return new TestCaseData(MessageKind.FileTransferAccepted, new FileTransferAcceptedMessage()).SetArgDisplayNames("Accepted");
    }

    [TestCaseSource(nameof(Messages))]
    public void AMessageEncodesToTheBytesTheArrayEncoderWrote(MessageKind kind, object message) =>
        Assert.That(MessageSerializer.Encode(kind, message), Is.EqualTo(ArrayEncoded(kind, message)));

    [Test]
    public void AFileChunkFromASliceEncodesAsItsByteArray([ValueSource(nameof(Sizes))] int size)
    {
        var data = TestMessages.Opaque(size);
        var buffer = new byte[size + 9];
        data.CopyTo(buffer, 5);

        var sliced = MessageSerializer.Encode(MessageKind.FileTransferChunk, new FileTransferChunkMessage(12, buffer.AsMemory(5, size)));

        Assert.That(sliced, Is.EqualTo(ArrayEncoded(MessageKind.FileTransferChunk, ArrayFileTransferChunk(12, data))));
    }

    [Test]
    public void AClipboardChunkFromASliceEncodesAsItsByteArray([ValueSource(nameof(Sizes))] int size)
    {
        var blob = TestMessages.Opaque(size + 300);

        var sliced = MessageSerializer.Encode(MessageKind.ClipboardStreamChunk, new ClipboardStreamChunkSlice(-3, 300, blob.AsMemory(300, size)));

        Assert.That(sliced, Is.EqualTo(ArrayEncoded(MessageKind.ClipboardStreamChunk, new ClipboardStreamChunkMessage(-3, 300, blob[300..]))));
    }

    [Test]
    public void AFileChunkTheArrayEncoderWroteDecodesPooled([ValueSource(nameof(Sizes))] int size)
    {
        var data = TestMessages.Opaque(size);
        var decoded = MessageSerializer.Decode(ArrayEncoded(MessageKind.FileTransferChunk, ArrayFileTransferChunk(3, data)));

        using var chunk = decoded.Bytes.DecodeBody<PooledFileTransferChunkMessage>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decoded.Kind, Is.EqualTo(MessageKind.FileTransferChunk));
            Assert.That(chunk?.Sequence, Is.EqualTo(3));
            Assert.That(chunk?.Data?.ToArray(), Is.EqualTo(data));
        }
    }

    // json may spell any character of the base64 as an escape, which a peer's encoder is free to do; it still decodes,
    // through the unescaping path
    [Test]
    public void AnEscapedFileChunkDecodesPooled()
    {
        var data = Enumerable.Range(0, 3000).Select(i => (byte)(i * 7)).ToArray();
        var json = Encoding.UTF8.GetString(ArrayEncoded(MessageKind.FileTransferChunk, ArrayFileTransferChunk(1, data)).AsSpan(1));
        var escaped = json.Replace("+", "\\u002B").Replace("/", "\\/");
        Assert.That(escaped, Is.Not.EqualTo(json), "the premise: the base64 holds a character to escape");

        using var chunk = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(escaped)).DecodeBody<PooledFileTransferChunkMessage>();

        Assert.That(chunk?.Data?.ToArray(), Is.EqualTo(data));
    }

    [Test]
    public void AFileChunkWithNullDataDecodesWithNone()
    {
        using var chunk = new ReadOnlyMemory<byte>("""{"sequence":4,"data":null}"""u8.ToArray()).DecodeBody<PooledFileTransferChunkMessage>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(chunk?.Sequence, Is.EqualTo(4));
            Assert.That(chunk?.Data, Is.Null);
        }
    }

    [Test]
    public async Task APooledFrameOpensWithTheArrayDecryptor([ValueSource(nameof(Sizes))] int size)
    {
        var payload = TestMessages.Opaque(size);

        using var frame = await new RelayEncryption(Key).Encrypt(payload);

        Assert.That(await new SimpleAes(Key).Decrypt(frame.AsReadOnlyMemory(), false), Is.EqualTo(payload));
    }

    [Test]
    public async Task AnArrayFrameOpensPooled([ValueSource(nameof(Sizes))] int size)
    {
        var payload = TestMessages.Opaque(size);
        var aes = new SimpleAes(Key);
        var frame = await aes.Encrypt(payload, SimpleAes.GenerateKey(Key));
        var receiver = new RelayEncryption(Key);

        using var opened = await receiver.Decrypt("peer", frame);
        using var segments = SegmentedBuffer.From(frame);
        using var gathered = await receiver.Decrypt("peer", segments);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(opened.ToArray(), Is.EqualTo(payload));
            Assert.That(gathered.ToArray(), Is.EqualTo(payload), "gathered from segments");
        }
    }

    // a Send's payload as the client writes it now, a slice of a pooled frame, against the byte[] it used to write
    [Test]
    public void ASendWritesThePayloadAsTheByteArrayItWas([ValueSource(nameof(Sizes))] int size)
    {
        var payload = TestMessages.Opaque(size);
        var pooled = new byte[size + 11];
        payload.CopyTo(pooled, 4);
        string[] targets = ["a", "b"];

        foreach (var invocationId in new[] { null, "7" })
        {
            var written = Client().GetMessageBytes(new InvocationMessage(invocationId, "Send", [targets, pooled.AsMemory(4, size)]));
            var expected = new MessagePackHubProtocol().GetMessageBytes(new InvocationMessage(invocationId, "Send", [targets, payload]));
            Assert.That(written.ToArray(), Is.EqualTo(expected.ToArray()), $"invocation id {invocationId ?? "none"}");
        }
    }

    // a Receive the relay writes with a byte[] binds into segments holding the same bytes, and nil binds as null
    [Test]
    public void AReceiveBindsThePayloadIntoSegments([Values(0, 1, 70_000, 400_000, -1)] int size)
    {
        var payload = size < 0 ? null : TestMessages.Opaque(size);
        var written = new MessagePackHubProtocol().GetMessageBytes(new InvocationMessage("Receive", ["sender", "10.0.0.1", payload]));
        var input = new ReadOnlySequence<byte>(written);

        Assert.That(Client().TryParseMessage(ref input, new ReceiveBinder(), out var message), Is.True);
        var arguments = ((InvocationMessage)message!).Arguments;
        using var bound = (SegmentedBuffer?)arguments[2];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(arguments[0], Is.EqualTo("sender"));
            Assert.That(arguments[1], Is.EqualTo("10.0.0.1"));
            Assert.That(bound?.ToSequence().ToArray(), Is.EqualTo(payload));
        }
    }

    private static MessagePackHubProtocol Client()
    {
        var options = new MessagePackHubProtocolOptions();
        RelayConnection.BindPooledPayloads(options);
        return new MessagePackHubProtocol(Options.Create(options));
    }

    // the types a client's Receive handler is bound with
    private sealed class ReceiveBinder : IInvocationBinder
    {
        public IReadOnlyList<Type> GetParameterTypes(string methodName) => [typeof(string), typeof(string), typeof(SegmentedBuffer)];
        public Type GetReturnType(string invocationId) => typeof(object);
        public Type GetStreamItemType(string streamId) => typeof(object);
    }
}
