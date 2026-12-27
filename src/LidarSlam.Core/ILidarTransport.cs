namespace LidarSlam.Core;

internal sealed record LidarDeviceInfo(string Id, string DisplayName);

internal interface ILidarDeviceService
{
    Task<IReadOnlyList<LidarDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default);

    Task<ILidarTransport> OpenAsync(LidarDeviceInfo device, int baudRate, CancellationToken cancellationToken = default);
}

internal interface ILidarTransport : IDisposable
{
    event Action? Disconnected;

    int Read(byte[] buffer, int timeoutMilliseconds);

    void Write(ReadOnlySpan<byte> data);
}
