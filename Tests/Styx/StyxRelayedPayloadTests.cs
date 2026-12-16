using Cathedral.Utils;
using Common.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tests.Setup;

namespace Tests.Styx;

/// <summary>
/// The relay binds a Send's payload into pooled segments and writes it to each target a segment at a time. None of that
/// may show on the wire: a Send as SignalR's own client writes it, with a byte[], is taken as it always was, and the target
/// is written exactly the record the relay writes for a byte[], under both hub protocols and across segment boundaries.
/// </summary>
[TestFixture]
public class StyxRelayedPayloadTests : StyxFixtureBase
{
    public enum Protocol { Json, MessagePack }

    private static readonly int Segment = SegmentedBuffer.SegmentSize;
    private static readonly int[] Sizes = [0, 1, Segment - 1, Segment, Segment + 1, 4 * 1024 * 1024 + 3];
    private static readonly string[] ToReceiver = ["receiver"];

    [Test]
    public async Task ATargetIsWrittenTheRecordTheRelayWritesForAByteArray([Values] Protocol protocol, [ValueSource(nameof(Sizes))] int size)
    {
        var payload = TestMessages.Opaque(size);
        var (receive, record) = await Relayed(protocol, payload);

        var expected = Encoded(protocol, new InvocationMessage(nameof(IStyxClient.Receive), ["sender", receive.Arguments[1], payload]));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(receive.Arguments[0], Is.EqualTo("sender"));
            Assert.That(((byte[])receive.Arguments[2]!).AsSpan().SequenceEqual(payload), Is.True, "the payload arrived changed");
            Assert.That(record, Has.Length.EqualTo(expected.Length));
            Assert.That(record.AsSpan().SequenceEqual(expected), Is.True, "the record differs from the one written for a byte[]");
        }
    }

    // a peer may send nil where the payload should be, and it was always relayed as nil
    [Test]
    public async Task ANilPayloadIsRelayedAsNil([Values] Protocol protocol)
    {
        var (receive, record) = await Relayed(protocol, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(receive.Arguments[2], Is.Null);
            Assert.That(record, Is.EqualTo(Encoded(protocol, new InvocationMessage(nameof(IStyxClient.Receive), ["sender", receive.Arguments[1], null]))));
        }
    }

    // a sender and a receiver on a fresh network, the sender's one Send, and the Receive record as it reached the receiver
    private async Task<(InvocationMessage Receive, byte[] Record)> Relayed(Protocol protocol, byte[]? payload)
    {
        using var cancel = new CancellationTokenSource(Bound);
        var token = StyxTestServer.MintToken().ToString();
        await using var sender = await Raw(protocol, cancel.Token);
        await using var receiver = await Raw(protocol, cancel.Token);
        var senderLogin = await sender.Login(token, "sender", cancel.Token);
        var receiverLogin = await receiver.Login(token, "receiver", cancel.Token);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(senderLogin.Authenticated, Is.True);
            Assert.That(receiverLogin.Authenticated, Is.True);
        }

        await sender.SendFrame(sender.Frame(new InvocationMessage(nameof(IStyxServer.Send), [ToReceiver, payload])), cancel.Token);
        return await receiver.NextInvocationOf(nameof(IStyxClient.Receive), cancel.Token);
    }

    private async Task<RawStyxClient> Raw(Protocol protocol, CancellationToken cancel)
    {
        var socket = await Factory.Server.CreateWebSocketClient().ConnectAsync(new Uri(Factory.Server.BaseAddress, "relay"), cancel);
        return await RawStyxClient.Connect(socket, protocol == Protocol.MessagePack, cancel);
    }

    // the record this relay's own protocol options write for the message, its payload a byte[]
    private byte[] Encoded(Protocol protocol, HubMessage message)
    {
        IHubProtocol relay = protocol switch
        {
            Protocol.Json => new JsonHubProtocol(Factory.Services.GetRequiredService<IOptions<JsonHubProtocolOptions>>()),
            Protocol.MessagePack => new MessagePackHubProtocol(Factory.Services.GetRequiredService<IOptions<MessagePackHubProtocolOptions>>()),
            _ => throw new ArgumentOutOfRangeException(nameof(protocol), protocol, null),
        };
        return relay.GetMessageBytes(message).ToArray();
    }
}
