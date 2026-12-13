using System.Runtime.InteropServices;
using static Hydra.Platform.Linux.Wayland.WaylandClientNativeMethods;
using static Hydra.Platform.Linux.Wayland.WaylandProtocols;

namespace Hydra.Platform.Linux.Wayland;

// a few same-size ARGB8888 wl_buffers in one memfd-backed wl_shm pool, mapped for us to draw into: premultiplied
// ARGB32 rows, cairo's own layout. a buffer handed to the compositor is busy until it releases it, and only a free one
// is drawn into, so a frame never changes under the compositor's read
internal sealed class WaylandShmBuffers : IDisposable
{
    private const uint FormatArgb8888 = 0;

    private readonly WaylandClient _client;
    private readonly ShmBuffer[] _buffers;
    private readonly nint _pool;
    private readonly nint _memory;
    private readonly nuint _size;
    private readonly int _fd;

    internal int Stride { get; }

    // the buffers are made by the caller (AddBuffers), so a failure part way leaves Dispose to free what was made
    private WaylandShmBuffers(WaylandClient client, int fd, nint memory, nuint size, nint pool, int stride, int count)
    {
        _client = client;
        _fd = fd;
        _memory = memory;
        _size = size;
        _pool = pool;
        Stride = stride;
        _buffers = new ShmBuffer[count];
    }

    private void AddBuffers(int width, int height)
    {
        var bytes = Stride * height;
        for (var i = 0; i < _buffers.Length; i++)
        {
            var buffer = new ShmBuffer(_memory + i * bytes);
            _buffers[i] = buffer;
            buffer.Proxy = _client.Create(_pool, ShmPoolCreateBuffer, WaylandProtocols.Buffer, (opcode, _) => { if (opcode == BufferRelease) buffer.Busy = false; },
                WaylandArgs.NewId(), WaylandArgs.Int(i * bytes), WaylandArgs.Int(width), WaylandArgs.Int(height), WaylandArgs.Int(Stride),
                WaylandArgs.UInt(FormatArgb8888));
        }
    }

    // count buffers of width × height pixels on the compositor's wl_shm
    internal static WaylandShmBuffers Create(WaylandClient client, nint shm, int width, int height, int count)
    {
        var stride = width * 4;
        var size = (nuint)(stride * height * count);
        var fd = memfd_create("hydra-shm", MFD_CLOEXEC);
        if (fd < 0) throw new InvalidOperationException($"memfd_create failed (errno {Marshal.GetLastPInvokeError()})");
        nint memory = MAP_FAILED, pool = 0;
        try
        {
            if (ftruncate(fd, (long)size) != 0) throw new InvalidOperationException($"ftruncate of the shm pool failed (errno {Marshal.GetLastPInvokeError()})");
            memory = mmap(0, size, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
            if (memory == MAP_FAILED) throw new InvalidOperationException("mmap of the shm pool failed");
            pool = client.Create(shm, ShmCreatePool, ShmPool, null, WaylandArgs.NewId(), WaylandArgs.Fd(fd), WaylandArgs.Int((int)size));
        }
        catch
        {
            if (pool != 0) client.Destroy(pool, ShmPoolDestroy);
            if (memory != MAP_FAILED) _ = munmap(memory, size);
            _ = EvdevNativeMethods.Close(fd);
            throw;
        }
        var buffers = new WaylandShmBuffers(client, fd, memory, size, pool, stride, count);
        try
        {
            buffers.AddBuffers(width, height);
            return buffers;
        }
        catch
        {
            buffers.Dispose();
            throw;
        }
    }

    // a buffer the compositor is not reading, marked busy until it releases it; null while every one is busy
    internal ShmBuffer? Take()
    {
        foreach (var buffer in _buffers)
        {
            if (buffer.Busy) continue;
            buffer.Busy = true;
            return buffer;
        }
        return null;
    }

    public void Dispose()
    {
        foreach (var buffer in _buffers)
            if (buffer is { Proxy: not 0 }) _client.Destroy(buffer.Proxy, BufferDestroy);
        _client.Destroy(_pool, ShmPoolDestroy);
        _client.Flush();
        _ = munmap(_memory, _size);
        _ = EvdevNativeMethods.Close(_fd);
    }
}

// one wl_buffer of a WaylandShmBuffers and the memory it shows
internal sealed class ShmBuffer(nint pixels)
{
    private volatile bool _busy;

    internal nint Proxy { get; set; }
    internal nint Pixels { get; } = pixels;

    // set when handed to the compositor, cleared by its wl_buffer.release on the dispatch thread
    internal bool Busy
    {
        get => _busy;
        set => _busy = value;
    }
}
