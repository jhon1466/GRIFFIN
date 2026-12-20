using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Counts a quest condition from deep inside a service (spending gold, an arena fight) without a dependency cycle and after the reply of the
    /// request: the client takes the first message with the request's sequence as its reply (R-87), so the counter pushes wait a moment and run in
    /// their own scope (R-103).
    /// </summary>
    public static class DeferredConditions
    {
        public static void Add(IServiceProvider services, uint uid, uint conditionClass, string? link, uint amount = 1)
        {
            if (conditionClass == 0 || amount == 0)
                return;
            IServiceScopeFactory? factory = services.GetService<IServiceScopeFactory>();
            if (factory is null)
                return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(300);
                    using IServiceScope scope = factory.CreateScope();
                    scope.ServiceProvider.GetService<IDailyQuestProgressService>()?.AddCondition(uid, conditionClass, link, amount);
                }
                catch (Exception e)
                {
                    Log.Warning(e, "Quest condition {Class}/{Link} of account {Uid} not counted.", conditionClass, link, uid);
                }
            });
        }
    }
}
