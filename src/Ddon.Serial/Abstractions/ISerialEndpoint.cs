using System.Threading;
using System.Threading.Tasks;

namespace Ddon.Serial.Abstractions
{
    public interface ISerialEndpoint
    {
        string Name { get; }

        string PortName { get; }

        bool IsRunning { get; }

        /// <summary>底层串口 Worker，提供写入能力。</summary>
        ISerialWorker Worker { get; }

        Task StartAsync(CancellationToken cancellationToken = default);

        Task StopAsync(CancellationToken cancellationToken = default);
    }
}
