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
        private readonly ExperienceSyncService _experienceSync;

        public EconomyLifecycleListener(
            IEconomyDatabaseService database,
            ExperienceSyncService experienceSync)
        {
            _database = database;
            _experienceSync = experienceSync;
        }

        public async Task HandleEventAsync(object? sender, UnturnedUserConnectedEvent @event)
        {
            ulong steamId = @event.User.SteamId.m_SteamID;
            await _database.EnsureAccountAsync(steamId).ConfigureAwait(false);
            await _experienceSync.SyncPlayerOnJoinAsync(steamId);
        }

        public Task HandleEventAsync(object? sender, UnturnedUserDisconnectedEvent @event)
        {
            _database.EvictCache(@event.User.SteamId.m_SteamID);
            return Task.CompletedTask;
        }
    }
}
