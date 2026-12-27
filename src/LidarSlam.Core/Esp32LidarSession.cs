using System.Drawing;
using System.Text;

namespace LidarSlam.Core;

internal sealed class Esp32LidarSession : IDisposable
{
    private const int ReadTimeoutMilliseconds = 200;
    private readonly ILidarTransport _transport;
    private readonly LidarScanParser _parser = new();
    private readonly object _writeLock = new();
    private readonly byte[] _readBuffer = new byte[1024];
    private readonly char[] _characterBuffer = new char[2048];
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private Thread? _reader;
    private volatile bool _stopping;

    public Esp32LidarSession(ILidarTransport transport)
    {
        _transport = transport;
        _parser.ScanCompleted += scan => ScanReceived?.Invoke(scan);
        _parser.ProtocolError += message => ProtocolError?.Invoke(message);
        _transport.Disconnected += OnTransportDisconnected;
    }

    public event Action<IReadOnlyList<PointF>>? ScanReceived;
    public event Action<string>? ProtocolError;
    public event Action<Exception>? ReadError;
    public event Action? ConnectionLost;

    public void Start()
    {
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "Leitura ESP32" };
        _reader.Start();
    }

    public void SendCommand(string command)
    {
        var bytes = Encoding.ASCII.GetBytes(command + "\n");
        lock (_writeLock)
        {
            _transport.Write(bytes);
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _reader?.Join();
        _transport.Disconnected -= OnTransportDisconnected;
        _transport.Dispose();
    }

    // A leitura bloqueante fica fora do thread pool para não competir com as tarefas da UI.
    private void ReadLoop()
    {
        while (!_stopping)
        {
            try
            {
                var count = _transport.Read(_readBuffer, ReadTimeoutMilliseconds);
                if (count <= 0)
                {
                    continue;
                }

                var characters = _decoder.GetChars(_readBuffer, 0, count, _characterBuffer, 0, flush: false);
                _parser.Process(_characterBuffer.AsSpan(0, characters));
            }
            catch (TimeoutException)
            {
            }
            catch (Exception ex) when (
                ex is IOException or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!_stopping)
                {
                    ReadError?.Invoke(ex);
                }

                return;
            }
        }
    }

    private void OnTransportDisconnected()
    {
        if (!_stopping)
        {
            ConnectionLost?.Invoke();
        }
    }
}
