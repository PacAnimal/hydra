using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using Common.DTO;
using Common.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;

namespace Tests.Setup;

/// <summary>
/// A relay client speaking the hub protocol by hand over a WebSocket, so a test sees every byte the relay sends it. What
/// it sends is what SignalR's own client writes, with the payload a byte[], as every client in the field sends it.
/// </summary>
public sealed class RawStyxClient : IAsyncDisposable
{
    private const byte RecordSeparator = 0x1e;
    private static readonly int Fragment = 16 * 1024;

    private readonly WebSocket _socket;
    private readonly bool _messagePack;
    private readonly IHubProtocol _protocol;
    private readonly Binder _binder = new();
    private readonly byte[] _received = new byte[64 * 1024];
    // received and not yet a whole record
    private byte[] _pending = new byte[64 * 1024];
    private int _held;
    private int _invocations;

    private RawStyxClient(WebSocket socket, bool messagePack)
    {
        _socket = socket;
        _messagePack = messagePack;
        _protocol = messagePack ? new MessagePackHubProtocol() : new JsonHubProtocol();
    }

    public static async Task<RawStyxClient> Connect(WebSocket socket, bool messagePack, CancellationToken cancel)
    {
        var client = new RawStyxClient(socket, messagePack);
        try
        {
            var name = messagePack ? "messagepack" : "json";
            await socket.SendAsync(Encoding.UTF8.GetBytes($$"""{"protocol":"{{name}}","version":1}""" + "\u001e"), WebSocketMessageType.Text, true, cancel);
            var answer = Encoding.UTF8.GetString(await client.NextRecord(handshake: true, cancel));
            if (answer != "{}\u001e") throw new InvalidOperationException($"the relay refused the handshake: {answer}");
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    public async Task<RelayLoginResponse> Login(string authorization, string hostName, CancellationToken cancel) =>
        (RelayLoginResponse)(await Invoke(nameof(IStyxServer.Authenticate), [new RelayLogin { Authorization = authorization, HostName = hostName }],
            typeof(RelayLoginResponse), cancel))!;

    // a blocking invocation: sent with an id, and answered once the relay completes it
    public async Task<object?> Invoke(string target, object?[] arguments, Type returns, CancellationToken cancel)
    {
        var id = $"i{++_invocations}";
        _binder.Returns[id] = returns;
        await SendFrame(Frame(new InvocationMessage(id, target, arguments)), cancel);
        while (true)
        {
            var (message, _) = await Next(cancel);
            if (message is not CompletionMessage completion || completion.InvocationId != id) continue;
            if (completion.Error is { } error) throw new HubException(error);
            return completion.Result;
        }
    }

    /// <summary>A whole record as this client's protocol writes it.</summary>
    public byte[] Frame(HubMessage message)
    {
        var writer = new ArrayBufferWriter<byte>();
        _protocol.WriteMessage(message, writer);
        return writer.WrittenSpan.ToArray();
    }

    // in WebSocket fragments, which the relay reads as one stream: a client masks each frame in a buffer it rents, and
    // one the size of a whole record would be on the large object heap
    public async Task SendFrame(byte[] frame, CancellationToken cancel)
    {
        var type = _messagePack ? WebSocketMessageType.Binary : WebSocketMessageType.Text;
        for (var offset = 0; offset < frame.Length; offset += Fragment)
        {
            var count = Math.Min(Fragment, frame.Length - offset);
            await _socket.SendAsync(frame.AsMemory(offset, count), type, offset + count == frame.Length, cancel);
        }
    }

    /// <summary>The next record, parsed, with the exact bytes it arrived as.</summary>
    public async Task<(HubMessage Message, byte[] Record)> Next(CancellationToken cancel)
    {
        var record = await NextRecord(handshake: false, cancel);
        var sequence = new ReadOnlySequence<byte>(record);
        if (!_protocol.TryParseMessage(ref sequence, _binder, out var message))
            throw new InvalidOperationException("a record the protocol could not parse");
        return (message, record);
    }

    public async Task<(InvocationMessage Invocation, byte[] Record)> NextInvocationOf(string target, CancellationToken cancel)
    {
        while (true)
        {
            var (message, record) = await Next(cancel);
            if (message is InvocationMessage invocation && invocation.Target == target) return (invocation, record);
        }
    }

    // a handshake answer ends at a record separator in either protocol; afterwards a MessagePack record is length-prefixed
    private async Task<byte[]> NextRecord(bool handshake, CancellationToken cancel)
    {
        while (true)
        {
            var length = handshake || !_messagePack ? SeparatedLength() : PrefixedLength();
            if (length > 0)
            {
                var record = _pending[..length];
                Buffer.BlockCopy(_pending, length, _pending, 0, _held - length);
                _held -= length;
                return record;
            }

            var result = await _socket.ReceiveAsync(_received.AsMemory(), cancel);
            if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("the relay closed the connection");
            if (_held + result.Count > _pending.Length) Array.Resize(ref _pending, Math.Max(_pending.Length * 2, _held + result.Count));
            _received.AsSpan(0, result.Count).CopyTo(_pending.AsSpan(_held));
            _held += result.Count;
        }
    }

    // the record up to and including its separator, or 0 while it has not all arrived
    private int SeparatedLength() => _pending.AsSpan(0, _held).IndexOf(RecordSeparator) + 1;

    // a varint length, seven bits a byte, least significant first, then that many bytes; 0 while it has not all arrived
    private int PrefixedLength()
    {
        long length = 0;
        for (var i = 0; i < Math.Min(_held, 5); i++)
        {
            length |= (long)(_pending[i] & 0x7f) << (7 * i);
            if ((_pending[i] & 0x80) != 0) continue;
            var whole = i + 1 + length;
            return whole <= _held ? (int)whole : 0;
        }
        return 0;
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Abort();
        _socket.Dispose();
        await ValueTask.CompletedTask;
    }

    // what the relay may send a client, and what each of this client's invocations returns
    private sealed class Binder : IInvocationBinder
    {
        public Dictionary<string, Type> Returns { get; } = [];

        public Type GetReturnType(string invocationId) => Returns[invocationId];

        public IReadOnlyList<Type> GetParameterTypes(string methodName) => methodName switch
        {
            nameof(IStyxClient.Receive) => [typeof(string), typeof(string), typeof(byte[])],
            nameof(IStyxClient.Peers) => [typeof(string[])],
            nameof(IStyxClient.Kicked) => [typeof(string)],
            _ => throw new InvalidOperationException($"the relay invoked {methodName}"),
        };

        public Type GetStreamItemType(string streamId) => throw new InvalidOperationException("the relay streams nothing");
    }
}
