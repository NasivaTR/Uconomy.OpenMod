using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenMod.API.Eventing;
using OpenMod.Unturned.Users.Events;
using Uconomy.OpenMod.Services;

namespace Uconomy.OpenMod.Listeners
{
    public sealed class EconomyLifecycleListener :
        IEventListener<UnturnedUserConnectedEvent>,
        IEventListener<UnturnedUserDisconnectedEvent>
    {
        private readonly IEconomyDatabaseService _database;
        private readonly IExperienceSyncService _experienceSync;

        public EconomyLifecycleListener(
            IEconomyDatabaseService database,
            IExperienceSyncService experienceSync)
        {
            _database = database;
            _experienceSync = experienceSync;
        }

        public Task HandleEventAsync(object? sender, UnturnedUserConnectedEvent @event)
        {
            // OpenMod raises this event while blocking the main thread, so nothing here may be waited
            // for: the experience sync needs the main thread and the database may be slow.
            ulong steamId = @event.User.SteamId.m_SteamID;
            _ = Task.Run(async () =>
            {
                await _database.EnsureAccountAsync(steamId).ConfigureAwait(false);
                await _experienceSync.SyncPlayerOnJoinAsync(steamId);
            });
            return Task.CompletedTask;
        }

        public Task HandleEventAsync(object? sender, UnturnedUserDisconnectedEvent @event)
        {
            _database.EvictCache(@event.User.SteamId.m_SteamID);
            return Task.CompletedTask;
        }
    }
}
