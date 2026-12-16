using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenMod.API.Ioc;
using SDG.Unturned;
using Steamworks;

namespace Uconomy.OpenMod.Services
{
    [global::OpenMod.API.Ioc.Service]
    public interface IExperienceSyncService
    {
        void Start();
        void Stop();
        UniTask SyncPlayerOnJoinAsync(ulong steamId);
        void SetPlayerExperienceSilently(Player player, uint experience);
    }

    [PluginServiceImplementation(Lifetime = ServiceLifetime.Singleton)]
    public sealed class ExperienceSyncService : IExperienceSyncService, IDisposable
    {
        private readonly IConfiguration _configuration;
        private readonly IEconomyDatabaseService _database;
        private readonly ILogger<ExperienceSyncService> _logger;
        private CancellationTokenSource? _cts;
        private bool _attached;

        public ExperienceSyncService(
            IConfiguration configuration,
            IEconomyDatabaseService database,
            ILogger<ExperienceSyncService> logger)
        {
            _configuration = configuration;
            _database = database;
            _logger = logger;
        }

        public void Start()
        {
            Stop();
            if (!_configuration.GetValue("syncExperience", false))
            {
                return;
            }

            _attached = true;
            if (Provider.modeConfigData?.Players != null)
            {
                Provider.modeConfigData.Players.Lose_Experience_PvP = 1f;
                Provider.modeConfigData.Players.Lose_Experience_PvE = 1f;
            }

            PlayerSkills.OnExperienceChanged_Global += OnExperienceChanged;
            _cts = new CancellationTokenSource();
            SyncLoopAsync(_cts.Token).Forget();
        }

        public void Stop()
        {
            if (_attached)
            {
                _attached = false;
                PlayerSkills.OnExperienceChanged_Global -= OnExperienceChanged;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }

        public async UniTask SyncPlayerOnJoinAsync(ulong steamId)
        {
            if (!_attached)
            {
                return;
            }

            try
            {
                await UniTask.SwitchToThreadPool();
                decimal balance = await _database.GetBalanceAsync(steamId).ConfigureAwait(false);
                await UniTask.SwitchToMainThread();
                Player? player = PlayerTool.getPlayer(new CSteamID(steamId));
                if (player != null)
                {
                    SetPlayerExperienceSilently(player, ClampExperience(balance));
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to sync experience on join for {SteamId}", steamId);
            }
        }

        public void SetPlayerExperienceSilently(Player player, uint experience)
        {
            if (player?.skills == null)
            {
                return;
            }

            PlayerSkills.OnExperienceChanged_Global -= OnExperienceChanged;
            try
            {
                player.skills.ServerSetExperience(experience);
            }
            finally
            {
                if (_attached)
                {
                    PlayerSkills.OnExperienceChanged_Global += OnExperienceChanged;
                }
            }
        }

        private async UniTaskVoid SyncLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                float interval = Math.Max(1f, _configuration.GetValue("experienceSyncIntervalSeconds", 10f));
                try
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(interval), cancellationToken: token);
                    await SyncAllAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Experience sync loop error.");
                }
            }
        }

        private async Task SyncAllAsync(CancellationToken token)
        {
            await UniTask.SwitchToMainThread(token);
            var ids = Provider.clients
                .Where(c => c?.playerID is not null) // SteamPlayerID.operator== throws on null
                .Select(c => c.playerID.steamID.m_SteamID)
                .ToList();

            if (ids.Count == 0)
            {
                return;
            }

            await UniTask.SwitchToThreadPool();
            Dictionary<ulong, decimal> balances = await _database.GetBalancesBatchAsync(ids).ConfigureAwait(false);

            await UniTask.SwitchToMainThread(token);
            PlayerSkills.OnExperienceChanged_Global -= OnExperienceChanged;
            try
            {
                foreach (KeyValuePair<ulong, decimal> entry in balances)
                {
                    Player? player = PlayerTool.getPlayer(new CSteamID(entry.Key));
                    if (player?.skills == null)
                    {
                        continue;
                    }

                    uint expected = ClampExperience(entry.Value);
                    if (player.skills.experience != expected)
                    {
                        player.skills.ServerSetExperience(expected);
                    }
                }
            }
            finally
            {
                if (_attached)
                {
                    PlayerSkills.OnExperienceChanged_Global += OnExperienceChanged;
                }
            }
        }

        private void OnExperienceChanged(PlayerSkills skills, uint previousExperience)
        {
            if (skills?.player?.channel?.owner?.playerID is null)
            {
                return;
            }

            long delta = (long)skills.experience - previousExperience;
            if (delta == 0)
            {
                return;
            }

            ulong steamId = skills.player.channel.owner.playerID.steamID.m_SteamID;
            Task.Run(async () =>
            {
                try
                {
                    await _database.AddBalanceAsync(steamId, delta, "ExperienceSync").ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "OnExperienceChanged sync failed.");
                }
            });
        }

        public static uint ClampExperience(decimal balance)
        {
            if (balance <= 0m) return 0u;
            if (balance >= uint.MaxValue) return uint.MaxValue;
            return (uint)balance;
        }

        public void Dispose() => Stop();
    }
}
