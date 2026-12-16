using System.Buffers;
using System.IO.Pipelines;
using Cathedral.Config;
using Cathedral.Utils;
using Common.DTO;
using Common.Interfaces;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Options;
using Styx;
using Tests.Setup;

namespace Tests.Styx;

// Styx.md documents the encoding of everything crossing the hub, and third parties implement against it.
// New hub methods are free to use richer encodings (enums as name strings, Guids as raw bytes),
// but the types already on the wire must keep encoding the way the document says, so an implementation that
// has shipped keeps working. These tests compare the hub's options against a plain contractless resolver —
// the encoding Styx.md describes — for every type that crosses today.
[TestFixture]
public class StyxWireFormatTests
{
    private static readonly MessagePackSerializerOptions Documented = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance)
        .WithSecurity(MessagePackSecurity.UntrustedData);

    private static MessagePackSerializerOptions Hub => SaneMessagePack.InteropOptions;

    private static readonly string[] TwoHosts = ["alpha-box", "beta"];
    private static readonly string[] OneHost = ["alpha-box"];

    private static void AssertEncodesAsDocumented<T>(T value, string what) =>
        Assert.That(MessagePackSerializer.Serialize(value, Hub), Is.EqualTo(MessagePackSerializer.Serialize(value, Documented)),
            $"{what} no longer encodes the way Styx.md documents");

    [Test]
    public void RelayLogin_EncodesAsDocumented()
    {
        AssertEncodesAsDocumented(new RelayLogin { Authorization = new string('t', 176), HostName = "alpha-box" }, "RelayLogin");
        AssertEncodesAsDocumented(new RelayLogin { Authorization = "styx2." + new string('t', 68), HostName = "alpha-box" }, "RelayLogin with a v2 token");
    }

    [Test]
    public void RelayLoginResponse_EncodesAsDocumented()
    {
        AssertEncodesAsDocumented(new RelayLoginResponse { Authenticated = true }, "accepted RelayLoginResponse");
        AssertEncodesAsDocumented(new RelayLoginResponse { Authenticated = false, Message = "Invalid authorization" }, "refused RelayLoginResponse");
    }

    [Test]
    public void SendArguments_EncodeAsDocumented()
    {
        AssertEncodesAsDocumented(TwoHosts, "Send targetHosts");
        AssertEncodesAsDocumented(new byte[] { 0, 1, 2, 255 }, "Send payload");
    }

    // the relay binds Send's payload pooled and writes Receive's from it; either way it is the bin a byte[] is
    [TestCase(0)]
    [TestCase(64)]
    [TestCase(64 * 1024 + 1)]
    [TestCase(4 * 1024 * 1024 + 3)]
    public void APooledPayload_EncodesAsTheDocumentedByteArray(int size)
    {
        var bytes = TestMessages.Opaque(size);
        using var pooled = SegmentedBuffer.From(bytes);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MessagePackSerializer.Serialize(pooled, Hub), Is.EqualTo(MessagePackSerializer.Serialize(bytes, Documented)),
                "a pooled payload no longer encodes the way Styx.md documents");
            using var read = MessagePackSerializer.Deserialize<SegmentedBuffer>(MessagePackSerializer.Serialize(bytes, Documented), Hub);
            Assert.That(read.ToSequence().ToArray(), Is.EqualTo(bytes), "a documented payload no longer binds");
        }
    }

    [Test]
    public void ReceiveArguments_EncodeAsDocumented()
    {
        AssertEncodesAsDocumented("alpha-box", "Receive sourceHost");
        AssertEncodesAsDocumented("203.0.113.7", "Receive sourceIp");
        AssertEncodesAsDocumented(new byte[64], "Receive payload");
    }

    [Test]
    public void PeersAndPingAndIpArguments_EncodeAsDocumented()
    {
        AssertEncodesAsDocumented(OneHost, "Peers hostNames");
        AssertEncodesAsDocumented(Array.Empty<string>(), "Peers hostNames when alone");
        AssertEncodesAsDocumented(true, "Ping result");
        AssertEncodesAsDocumented("127.0.0.1", "GetMyIp result");
        AssertEncodesAsDocumented("duplicate hostname", "Kicked reason");
        AssertEncodesAsDocumented("authorization expired", "Kicked reason on expiry");
    }

    // Styx.md §3.3: a messagepack client reads PascalCase response members
    [Test]
    public void ResponseMembers_KeepDeclaredCasing()
    {
        var bytes = MessagePackSerializer.Serialize(new RelayLoginResponse { Authenticated = true }, Hub);
        var json = MessagePackSerializer.ConvertToJson(bytes, Hub);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Does.Contain("\"Authenticated\""));
            Assert.That(json, Does.Not.Contain("\"authenticated\""));
        }
    }

    // Styx.md §3.3: payloads are native binary under messagepack, with no base64 expansion
    [Test]
    public void Payloads_AreNativeBinary()
    {
        var bytes = MessagePackSerializer.Serialize(new byte[] { 1, 2, 3 }, Hub);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes[0], Is.InRange((byte)0xc4, (byte)0xc6), "payload must use a MessagePack bin type");
            Assert.That(bytes, Has.Length.EqualTo(5), "3 bytes plus a 2-byte bin8 header, not base64");
        }
    }

    // the relay writes a message to its transport in large pieces, and the bytes are those its protocol writes in one
    [TestCase(0)]
    [TestCase(64 * 1024 + 1)]
    [TestCase(Constants.TransportFirstPieceBytes * 3 + 7)]
    [TestCase(Constants.MaxMessageMebiBytes * 1024 * 1024 - 1024)]
    public void TheRelayWritesAMessageAsItsProtocolWritesIt(int size)
    {
        var options = Options.Create(new MessagePackHubProtocolOptions { SerializerOptions = Hub });
        var inner = new MessagePackHubProtocol(options);
        var relay = new LargePieceHubProtocol(new MessagePackHubProtocol(options));
        using var payload = SegmentedBuffer.From(TestMessages.Opaque(size));
        var message = new InvocationMessage(nameof(IStyxClient.Receive), ["sender", "203.0.113.7", payload]);

        // a pipe hands out what it is asked for, so a message written to one is written in the pieces that were asked
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0, useSynchronizationContext: false));
        relay.WriteMessage(message, pipe.Writer);
        pipe.Writer.Complete();
        Assert.That(pipe.Reader.TryRead(out var written), Is.True);
        var record = written.Buffer.ToArray();
        pipe.Reader.Complete();

        Assert.That(record.AsSpan().SequenceEqual(inner.GetMessageBytes(message).Span), Is.True, "the relay's record differs from its protocol's");
    }
}
