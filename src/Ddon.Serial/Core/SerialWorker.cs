using System;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using Ddon.Serial.Abstractions;
using Ddon.Serial.Configuration;

namespace Ddon.Serial.Core
{
    public class SerialWorker : ISerialWorker
    {
        private readonly SerialPort _serialPort;
        private readonly CancellationTokenSource _receiveCts = new CancellationTokenSource();
        // 串行化简写，避免多线程同时写串口导致字节交错
        private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
        private Task? _receiveTask;
        private bool _disposed;

        public SerialWorker(SerialPortOptions options)
        {
            PortName = options.PortName;

            _serialPort = new SerialPort(options.PortName, options.BaudRate, options.Parity, options.DataBits, options.StopBits)
            {
                Handshake = options.Handshake,
                ReadTimeout = options.ReadTimeout,
                WriteTimeout = options.WriteTimeout,
                DtrEnable = options.DtrEnable,
                RtsEnable = options.RtsEnable,
            };
        }

        public string PortName { get; }

        public bool IsOpen => _serialPort.IsOpen;

        public event EventHandler<byte[]>? DataReceived;

        public event EventHandler<Exception>? ErrorOccurred;

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            if (_serialPort.IsOpen)
                return Task.CompletedTask;

            _serialPort.Open();

            _receiveTask = ReceiveLoopAsync(_receiveCts.Token);

            return Task.CompletedTask;
        }

        public async Task CloseAsync(CancellationToken cancellationToken = default)
        {
            _receiveCts.Cancel();

            if (_receiveTask != null)
            {
                try { await _receiveTask; } catch { }
            }

            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }
        }

        public async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            return await _serialPort.BaseStream.ReadAsync(buffer, offset, count, cancellationToken);
        }

        public async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                _serialPort.Write(buffer, offset, count);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[4096];

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var bytesRead = await _serialPort.BaseStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken);

                    if (bytesRead > 0)
                    {
                        var data = new byte[bytesRead];
                        Array.Copy(buffer, data, bytesRead);
                        DataReceived?.Invoke(this, data);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (TimeoutException)
                {
                }
                catch (Exception ex)
                {
                    ErrorOccurred?.Invoke(this, ex);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _receiveCts.Cancel();
            _receiveCts.Dispose();
            _writeLock.Dispose();

            if (_serialPort.IsOpen)
                _serialPort.Close();

            _serialPort.Dispose();
        }
    }
}
