using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.Models;
using Microsoft.Extensions.Logging;

namespace Ddon.VitrinPLC.SyncEngine
{
    public sealed class PlcSyncEngine : IPlcSyncEngine, IAsyncDisposable
    {
        private const int FailureLogInterval = 50;
        private static readonly TimeSpan MinReconnectDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);

        private readonly IPlcClient _client;
        private readonly IPlcMemoryMirror _mirror;
        private readonly ITagRegistry _registry;
        private readonly IChangeNotifier _notifier;
        private readonly IPlcFailureClassifier _classifier;
        private readonly int _scanInterval;
        private readonly int _scanTimeout;
        private readonly ILogger<PlcSyncEngine> _logger;

        private readonly ConcurrentDictionary<string, RegionFault> _faults = new(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyList<PlcRegionPlan> _plan;
        private CancellationTokenSource _cts;
        private Task _runTask;

        private bool _linkDown;
        private bool _hasConnectedOnce;
        private int _reconnectAttempts;
        private DateTime _nextReconnectUtc = DateTime.MinValue;

        public bool IsRunning => _runTask is { IsCompleted: false };
        public bool IsLinkDown => Volatile.Read(ref _linkDown);
        public event EventHandler<ScanCompletedEventArgs> ScanCompleted;

        public PlcSyncEngine(
            IPlcClient client,
            IPlcMemoryMirror mirror,
            ITagRegistry registry,
            IChangeNotifier notifier,
            int scanInterval,
            int scanTimeout,
            ILogger<PlcSyncEngine> logger)
        {
            _client = client;
            _mirror = mirror;
            _registry = registry;
            _notifier = notifier;
            _classifier = client as IPlcFailureClassifier;
            _scanInterval = scanInterval;
            _scanTimeout = scanTimeout;
            _logger = logger;

            _registry.TagRegistered += OnTagsChanged;
            _registry.TagUnregistered += OnTagsChanged;
        }

        public async Task StartAsync(CancellationToken ct = default)
        {
            if (IsRunning) return;

            await _client.ConnectAsync(ct);
            _hasConnectedOnce = true;
            _linkDown = false;
            _logger.LogInformation("PLC 已连接，启动同步引擎（周期 {Interval}ms）。", _scanInterval);

            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _runTask = RunLoopAsync(_cts.Token);
        }

        public async Task StopAsync(CancellationToken ct = default)
        {
            if (!IsRunning) return;
            _logger.LogInformation("正在停止同步引擎...");
            await _cts.CancelAsync();
            try { await _runTask; }
            catch (OperationCanceledException) { }
            await _client.DisconnectAsync(ct);
            _logger.LogInformation("同步引擎已停止。");
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    if (await EnsureLinkAsync(ct))
                        await ScanOnceAsync(ct);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "扫描异常，下个周期重试。");
                }

                var delay = TimeSpan.FromMilliseconds(_scanInterval) - sw.Elapsed;
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, ct);
            }
        }

        private async Task<bool> EnsureLinkAsync(CancellationToken ct)
        {
            if (!_linkDown && _hasConnectedOnce && !_client.IsConnected)
                OnLinkFailure(null);

            if (!_linkDown) return true;
            if (DateTime.UtcNow < _nextReconnectUtc) return false;

            var attempt = ++_reconnectAttempts;
            try
            {
                try { await _client.DisconnectAsync(ct); }
                catch (Exception ex) { _logger.LogDebug(ex, "重连前断开旧连接失败（忽略）。"); }

                await _client.ConnectAsync(ct);

                _linkDown = false;
                _reconnectAttempts = 0;
                _nextReconnectUtc = DateTime.MinValue;
                _faults.Clear();
                _logger.LogInformation("PLC 重连成功（第 {Attempt} 次尝试）。", attempt);
                return true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _nextReconnectUtc = DateTime.UtcNow + NextReconnectDelay(attempt);
                _logger.LogWarning(ex, "PLC 重连失败（第 {Attempt} 次），{Delay:F0}s 后重试。",
                    attempt, NextReconnectDelay(attempt).TotalSeconds);
                return false;
            }
        }

        private void OnLinkFailure(Exception exception)
        {
            if (_linkDown) return;

            _linkDown = true;
            _reconnectAttempts = 0;
            _nextReconnectUtc = DateTime.UtcNow + MinReconnectDelay;

            if (exception is null)
                _logger.LogWarning("检测到 PLC 连接已断开，进入重连流程（最小间隔 {Delay:F0}s）。", MinReconnectDelay.TotalSeconds);
            else
                _logger.LogError(exception, "PLC 连接异常，进入重连流程（最小间隔 {Delay:F0}s）。", MinReconnectDelay.TotalSeconds);
        }

        private static TimeSpan NextReconnectDelay(int attempt)
        {
            var factor = Math.Min(attempt - 1, 10);
            var ticks = Math.Min(MaxReconnectDelay.Ticks, MinReconnectDelay.Ticks * (1L << factor));
            return TimeSpan.FromTicks(ticks);
        }

        public async Task ScanOnceAsync(CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            var changes = new List<TagChange>();
            var failedRegions = new List<string>();
            var plan = GetPlan();

            using var budget = _scanTimeout > 0
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : null;
            budget?.CancelAfter(_scanTimeout);
            var token = budget?.Token ?? ct;

            for (var i = 0; i < plan.Count; i++)
            {
                var region = plan[i];
                BufferSlice newData;

                try
                {
                    newData = await ReadRegionAsync(region, token);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    failedRegions.Add(region.RegionKey);
                    _logger.LogWarning("单轮扫描预算 {Budget}ms 用尽，跳过剩余 {Count} 个区域（自 {Region} 起）。",
                        _scanTimeout, plan.Count - i, region.RegionKey);
                    AddRemainingRegions(plan, i + 1, failedRegions);
                    break;
                }
                catch (Exception ex)
                {
                    failedRegions.Add(region.RegionKey);

                    if (Classify(ex) == PlcFailureKind.Connection)
                    {
                        OnLinkFailure(ex);
                        AddRemainingRegions(plan, i + 1, failedRegions);
                        break;
                    }

                    OnRegionFailed(region, ex);
                    continue;
                }

                OnRegionSucceeded(region);

                var oldData = _mirror.ApplySnapshot(region.RegionKey, newData);

                foreach (var tag in region.Tags)
                {
                    try
                    {
                        var oldV = ReadValue(oldData, tag);
                        var newV = ReadValue(newData, tag);

                        if (!ValuesEqual(oldV, newV))
                        {
                            changes.Add(new TagChange
                            {
                                Tag = tag.Definition,
                                OldValue = oldV,
                                NewValue = newV
                            });
                            _logger.LogTrace("变化: {Tag} {Old} → {New}", tag.Name, oldV, newV);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "变化检测失败: {Tag}", tag.Name);
                    }
                }
            }

            if (changes.Count > 0)
                _notifier.NotifyChanges(changes);

            ScanCompleted?.Invoke(this, new ScanCompletedEventArgs
            {
                Version = _mirror.Version,
                CompletedAt = DateTime.UtcNow,
                Elapsed = sw.Elapsed,
                Changes = changes,
                FailedRegions = failedRegions
            });
        }

        private static void AddRemainingRegions(IReadOnlyList<PlcRegionPlan> plan, int from, List<string> failedRegions)
        {
            for (var j = from; j < plan.Count; j++)
                failedRegions.Add(plan[j].RegionKey);
        }

        private PlcFailureKind Classify(Exception exception) =>
            _classifier?.Classify(exception)
            ?? (_client.IsConnected ? PlcFailureKind.Configuration : PlcFailureKind.Connection);

        private IReadOnlyList<PlcRegionPlan> GetPlan()
        {
            var cached = Volatile.Read(ref _plan);
            if (cached is not null) return cached;

            var built = _client.Planner.Plan(_registry.GetCompiled());
            Volatile.Write(ref _plan, built);
            return built;
        }

        private void OnTagsChanged(object sender, object e) => Volatile.Write(ref _plan, null);

        private void OnRegionFailed(PlcRegionPlan region, Exception ex)
        {
            var fault = _faults.GetOrAdd(region.RegionKey, _ => new RegionFault());
            var failures = fault.Fail();

            if (failures == 1)
            {
                _logger.LogError(ex,
                    "区域 {Region} 读取失败（{Tags} 个点位），本轮跳过，其它区域继续；后续每 {Interval} 次失败记录一次。",
                    region.RegionKey, region.Tags.Count, FailureLogInterval);
            }
            else if (failures % FailureLogInterval == 0)
            {
                _logger.LogWarning(ex, "区域 {Region} 连续读取失败 {Count} 次。", region.RegionKey, failures);
            }
            else
            {
                _logger.LogDebug(ex, "区域 {Region} 读取失败（第 {Count} 次）。", region.RegionKey, failures);
            }
        }

        private void OnRegionSucceeded(PlcRegionPlan region)
        {
            if (_faults.TryGetValue(region.RegionKey, out var fault) && fault.ConsecutiveFailures > 0)
            {
                _logger.LogInformation("区域 {Region} 读取已恢复（此前连续失败 {Count} 次）。",
                    region.RegionKey, fault.ConsecutiveFailures);
                fault.Reset();
            }
        }

        private async Task<BufferSlice> ReadRegionAsync(PlcRegionPlan region, CancellationToken ct)
        {
            if (region.Blocks.Count == 1)
            {
                var block = region.Blocks[0];
                var raw = await _client.ReadBytesAsync(block.Area, block.StartOffset, block.Length, ct);
                if (block.StartOffset == region.StartOffset && raw.Length == region.Length)
                    return new BufferSlice(raw, region.StartOffset);

                var single = new byte[region.Length];
                CopyBlock(single, region.StartOffset, block, raw);
                return new BufferSlice(single, region.StartOffset);
            }

            var buffer = new byte[region.Length];
            foreach (var block in region.Blocks)
            {
                var raw = await _client.ReadBytesAsync(block.Area, block.StartOffset, block.Length, ct);
                CopyBlock(buffer, region.StartOffset, block, raw);
            }
            return new BufferSlice(buffer, region.StartOffset);
        }

        private static void CopyBlock(byte[] buffer, int regionStart, PlcReadBlock block, byte[] raw)
        {
            if (raw is null || raw.Length == 0) return;

            var offset = block.StartOffset - regionStart;
            if (offset < 0 || offset >= buffer.Length) return;

            var count = Math.Min(raw.Length, Math.Min(block.Length, buffer.Length - offset));
            if (count > 0)
                Buffer.BlockCopy(raw, 0, buffer, offset, count);
        }

        private object ReadValue(BufferSlice data, CompiledTag tag)
        {
            var addr = tag.Address;
            var endian = _mirror.Endian;

            return tag.Type switch
            {
                PlcDataType.Bool => PlcCodec.Read<bool>(data, addr, 0, endian),
                PlcDataType.Byte => PlcCodec.Read<byte>(data, addr, 0, endian),
                PlcDataType.Int16 => PlcCodec.Read<short>(data, addr, 0, endian),
                PlcDataType.UInt16 => PlcCodec.Read<ushort>(data, addr, 0, endian),
                PlcDataType.Int32 => PlcCodec.Read<int>(data, addr, 0, endian),
                PlcDataType.UInt32 => PlcCodec.Read<uint>(data, addr, 0, endian),
                PlcDataType.Float => PlcCodec.Read<float>(data, addr, 0, endian),
                PlcDataType.Double => PlcCodec.Read<double>(data, addr, 0, endian),
                PlcDataType.String => PlcCodec.Read<string>(data, addr, tag.Length, endian),
                PlcDataType.Bytes => PlcCodec.Read<byte[]>(data, addr, tag.Length, endian),
                _ => throw new NotSupportedException()
            };
        }

        private static bool ValuesEqual(object oldValue, object newValue)
        {
            if (oldValue is byte[] oldBytes && newValue is byte[] newBytes)
            {
                if (ReferenceEquals(oldBytes, newBytes)) return true;
                if (oldBytes.Length != newBytes.Length) return false;
                for (var i = 0; i < oldBytes.Length; i++)
                {
                    if (oldBytes[i] != newBytes[i]) return false;
                }
                return true;
            }
            return Equals(oldValue, newValue);
        }

        public async ValueTask DisposeAsync()
        {
            _registry.TagRegistered -= OnTagsChanged;
            _registry.TagUnregistered -= OnTagsChanged;
            await StopAsync();
        }

        private sealed class RegionFault
        {
            private int _consecutiveFailures;

            public int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

            public int Fail() => Interlocked.Increment(ref _consecutiveFailures);

            public void Reset() => Interlocked.Exchange(ref _consecutiveFailures, 0);
        }
    }
}
