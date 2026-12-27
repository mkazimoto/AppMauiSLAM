using System.Text;
using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class Esp32LidarSessionTests
{
    [Fact]
    public void ReadsSplitScanLinesAndWritesCommands()
    {
        using var transport = new FakeTransport();
        using var session = new Esp32LidarSession(transport);
        using var scanReceived = new ManualResetEventSlim();
        IReadOnlyList<System.Drawing.PointF>? received = null;
        session.ScanReceived += scan =>
        {
            received = scan;
            scanReceived.Set();
        };

        session.Start();
        transport.Enqueue(Encoding.UTF8.GetBytes("350,10"));
        transport.Enqueue(Encoding.UTF8.GetBytes("00\n10,2000\n"));

        Assert.True(scanReceived.Wait(TimeSpan.FromSeconds(3)));
        var point = Assert.Single(received!);
        Assert.Equal(1000, Math.Round(Math.Sqrt(point.X * point.X + point.Y * point.Y) * 1000));

        session.SendCommand("FRENTE");
        Assert.Equal("FRENTE\n", transport.WrittenText);
    }

    private sealed class FakeTransport : ILidarTransport
    {
        private readonly Queue<byte[]> _chunks = new();
        private readonly MemoryStream _written = new();
        private readonly object _sync = new();
        private readonly AutoResetEvent _available = new(false);

        public event Action? Disconnected
        {
            add { }
            remove { }
        }

        public string WrittenText
        {
            get
            {
                lock (_sync)
                {
                    return Encoding.ASCII.GetString(_written.ToArray());
                }
            }
        }

        public void Enqueue(byte[] data)
        {
            lock (_sync)
            {
                _chunks.Enqueue(data);
            }

            _available.Set();
        }

        public int Read(byte[] buffer, int timeoutMilliseconds)
        {
            _available.WaitOne(Math.Min(timeoutMilliseconds, 20));
            lock (_sync)
            {
                if (_chunks.Count == 0)
                {
                    return 0;
                }

                var chunk = _chunks.Dequeue();
                Array.Copy(chunk, buffer, chunk.Length);
                return chunk.Length;
            }
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            lock (_sync)
            {
                _written.Write(data);
            }
        }

        public void Dispose() => _available.Dispose();
    }
}
