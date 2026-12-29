using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Griffin.Common.Hosting;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.PcapParser;
using Serilog;
using System.Reflection;

namespace Griffin.GameServer
{
    public static class GameServerExtensions
    {
        public static IServiceCollection AddGameServer(this IServiceCollection services)
        {
            // Local copy is only used to enumerate handler types for registration below;
            // the resolvable singleton is registered via factory so it gets the host logger.
            var registry = new PacketHandlerRegistry(new[] { typeof(GameServerExtensions).Assembly });

            services.AddSingleton(sp => new PacketHandlerRegistry(
                new[] { typeof(GameServerExtensions).Assembly },
                sp.GetService<ILogger<PacketHandlerRegistry>>()));

            // Scoped so each handler is resolved inside the dispatcher's per-packet scope.
            foreach (var handlerType in registry.HandlerTypes)
                services.AddScoped(handlerType);

            RegisterScopedServicesByConvention(
                services,
                typeof(GameServerExtensions).Assembly);

            services.AddScoped<IRawPacketHandler, Services.Darkov.DarkovRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.Darkov.BattlepassCommonRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.CustomwallRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.BarrackBackgroundRawHandler>();
            services.AddScoped<IRawPacketHandler, Handlers.FriendSettingRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.ChatNodeRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.LobbyHallRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.LobbyOuterInterRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.LobbyGameClientDataRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.LobbyFitnessTrainingResetRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.ActivityPopupRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.AnniversaryCakeRawHandler>();
            services.AddScoped<IRawPacketHandler, Services.GuildWarDistrictRawHandler>();
            services.AddScoped<IFallbackResponder, Services.PreferenceResponder>();
            services.AddScoped<IFallbackResponder, Services.QueryResponder>();
            services.AddScoped<IFallbackResponder, Services.EchoResponder>();
            services.AddScoped<IFallbackResponder, Services.AckResponder>();
            services.AddScoped<IFallbackResponder, Services.ClosedModeResponder>();

            services.AddSingleton<PacketDispatcher>();
            Services.AutoRewardWindow.Install();
            Griffin.Common.Packets.PacketDispatcher.AccountScope = connection => Services.FreshStartOptions.Enter(connection.Account?.Uid);
            services.AddSingleton<ConnectionManager>();

            services.AddHostedService<GameServerHostedService>();
            services.AddHostedService<Services.OfficialVersionWatcher>();
            services.AddHostedService<Services.AchievementWarmup>();

             //var _ = PcapUtils.GetPacketFromPcap<SC_Guns>(MsgId.MsgScGuns, PacketType.RESPONSE);

            return services;
        }

        private static void RegisterScopedServicesByConvention(
            IServiceCollection services,
            Assembly assembly)
        {
            var allTypes = assembly.GetTypes();
            var serviceInterfaces = allTypes
                .Where(type => type.IsInterface)
                .Where(type => type != typeof(Services.IGameService))
                .Where(type => typeof(Services.IGameService).IsAssignableFrom(type));

            foreach (var serviceInterface in serviceInterfaces)
            {
                var implementation = allTypes.FirstOrDefault(type =>
                    type.IsClass
                    && !type.IsAbstract
                    && serviceInterface.IsAssignableFrom(type));

                if (implementation is not null)
                {
                    services.TryAddScoped(serviceInterface, implementation);
                    Log.Information("Registered GameService {ServiceInterface} -> {Implementation}", serviceInterface.Name, implementation.Name);
                }
            }
        }
    }
}
