using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ddon.Socket.Abstractions;
using Ddon.Socket.Builder;
using Ddon.Socket.Configuration;

namespace Ddon.Socket.Core
{
    public class SocketManager : ISocketManager
    {
        private readonly ConcurrentDictionary<string, ISocketEndpoint> _endpoints = new ConcurrentDictionary<string, ISocketEndpoint>();

        private readonly IEnumerable<Action<SocketBuilder>> _configureActions;

        private readonly IServiceProvider? _serviceProvider;

        /// <summary>服务端监听实例集合，支持同时监听多个端口。</summary>
        private readonly List<SocketServer> _servers = new List<SocketServer>();

        public SocketManager()
        {
            _configureActions = Enumerable.Empty<Action<SocketBuilder>>();
        }

        public SocketManager(IEnumerable<Action<SocketBuilder>> configureActions)
        {
            _configureActions = configureActions;
        }

        public SocketManager(IServiceProvider serviceProvider, IEnumerable<Action<SocketBuilder>>? configureActions = null)
        {
            _serviceProvider = serviceProvider;
            _configureActions = configureActions ?? Enumerable.Empty<Action<SocketBuilder>>();
        }

        public ISocketEndpoint AddEndpoint(string name, Action<SocketEndpointBuilder> configure)
        {
            if (_endpoints.ContainsKey(name))
                throw new InvalidOperationException($"Endpoint '{name}' already exists.");

            var builder = new SocketEndpointBuilder(name, _serviceProvider);
            configure(builder);
            var endpoint = builder.Build();

            _endpoints[name] = endpoint;
            return endpoint;
        }

        public ISocketEndpoint AddEndpoint(string name, ISocketEndpoint endpoint)
        {
            if (!_endpoints.TryAdd(name, endpoint))
                throw new InvalidOperationException($"Endpoint '{name}' already exists.");
            return endpoint;
        }

        public bool RemoveEndpoint(string name)
        {
            return _endpoints.TryRemove(name, out _);
        }

        public ISocketEndpoint? GetEndpoint(string name)
        {
            _endpoints.TryGetValue(name, out var endpoint);
            return endpoint;
        }

        public IEnumerable<ISocketEndpoint> GetAllEndpoints()
        {
            return _endpoints.Values;
        }

        public void UseServer(string name, Action<SocketServerOptions> configureOptions, Action<SocketEndpointBuilder> configureEndpoint)
        {
            var options = new SocketServerOptions();
            configureOptions(options);

            _servers.Add(new SocketServer(name, options, configureEndpoint, this, _serviceProvider));
        }

        public async Task StartAllAsync(CancellationToken cancellationToken = default)
        {
            var builder = new SocketBuilder(this, _serviceProvider);
            foreach (var action in _configureActions)
            {
                action(builder);
            }

            // 各端点并行启动：某个端点连接失败进入重试时不能阻塞其他端点启动
            var startTasks = new List<Task>(_servers.Count + _endpoints.Count);
            foreach (var server in _servers)
            {
                startTasks.Add(server.StartAsync(cancellationToken));
            }

            foreach (var endpoint in _endpoints.Values)
            {
                startTasks.Add(endpoint.StartAsync(cancellationToken));
            }

            await Task.WhenAll(startTasks);
        }

        public async Task StopAllAsync(CancellationToken cancellationToken = default)
        {
            foreach (var server in _servers)
            {
                await server.StopAsync();
            }

            foreach (var endpoint in _endpoints.Values)
            {
                await endpoint.StopAsync(cancellationToken);
            }
        }
    }
}
