using Ddon.VitrinPLC.Abstractions;
using Ddon.VitrinPLC.SyncEngine;
using Ddon.VitrinPLC.TagEngine;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace Ddon.VitrinPLC
{
    internal static class PlcServiceFactory
    {
        internal static PlcServiceGroup Build(
            IPlcClient client,
            PlcHostOptions options,
            IServiceProvider sp)
        {
            var registry = new TagRegistry(client.Parser);
            foreach (var tag in options.Tags)
                registry.Register(tag);

            var mirror = new PlcMemoryMirror(options.Endian);
            foreach (var r in options.Regions)
                mirror.RegisterRegion(r.Key, r.Area);
            foreach (var tag in registry.GetCompiled())
            {
                try { mirror.RegisterRegion(tag.RegionKey, tag.Area); }
                catch { }
            }

            var notifier = new ChangeNotifier();

            var engine = ActivatorUtilities.CreateInstance<PlcSyncEngine>(sp, client, mirror, registry, notifier, options.ScanInterval, options.ScanTimeout);

            var session = ActivatorUtilities.CreateInstance<PlcSession>(sp, registry, mirror, notifier, client, options.Endian);

            return new PlcServiceGroup(registry, mirror, notifier, engine, session);
        }

        internal sealed record PlcServiceGroup(
            TagRegistry Registry,
            PlcMemoryMirror Mirror,
            ChangeNotifier Notifier,
            PlcSyncEngine Engine,
            PlcSession Session);
    }
}
