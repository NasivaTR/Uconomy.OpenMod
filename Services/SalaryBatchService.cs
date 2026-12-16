using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using OpenMod.API.Ioc;
using OpenMod.API.Permissions;
using OpenMod.Unturned.Users;
using SDG.Unturned;
using UnityEngine;

namespace Uconomy.OpenMod.Services
{
    public sealed class SalaryTierConfig
    {
        public string GroupId { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    [global::OpenMod.API.Ioc.Service]
    public interface ISalaryBatchService
    {
        void Start();
        void Stop();
    }

    [PluginServiceImplementation(Lifetime = ServiceLifetime.Singleton)]
    public sealed class SalaryBatchService : ISalaryBatchService, IDisposable
    {
        private readonly IConfiguration _configuration;
        private readonly IEconomyDatabaseService _database;
        private readonly IUnturnedUserDirectory _userDirectory;
        private readonly IPermissionRoleStore _roleStore;
        private readonly IStringLocalizer _localizer;
        private readonly ILogger<SalaryBatchService> _logger;
        private CancellationTokenSource? _cts;

        public SalaryBatchService(
            IConfiguration configuration,
            IEconomyDatabaseService database,
            IUnturnedUserDirectory userDirectory,
            IPermissionRoleStore roleStore,
            IStringLocalizer localizer,
            ILogger<SalaryBatchService> logger)
        {
            _configuration = configuration;
            _database = database;
            _userDirectory = userDirectory;
            _roleStore = roleStore;
            _localizer = localizer;
            _logger = logger;
        }

        public void Start()
        {
            Stop();
            if (!_configuration.GetValue("enableSalaries", false))
            {
                return;
            }

            _cts = new CancellationTokenSource();
            RunLoopAsync(_cts.Token).Forget();
        }

        public void Stop()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }

        private async UniTaskVoid RunLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                float interval = Math.Max(10f, _configuration.GetValue("salaryIntervalSeconds", 900f));
                try
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(interval), cancellationToken: token);
                    await PayOnlinePlayersAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Salary batch loop error.");
                }
            }
        }

        private async Task PayOnlinePlayersAsync(CancellationToken token)
        {
            var tiers = _configuration.GetSection("salaryTiers").Get<List<SalaryTierConfig>>() ?? new List<SalaryTierConfig>();
            var orderedTiers = tiers
                .Where(t => !string.IsNullOrWhiteSpace(t.GroupId) && t.Amount > 0m)
                .OrderByDescending(t => t.Amount)
                .ToList();

            if (orderedTiers.Count == 0)
            {
                return;
            }

            await UniTask.SwitchToMainThread(token);
            var onlineUsers = _userDirectory.GetOnlineUsers().ToList();
            if (onlineUsers.Count == 0)
            {
                return;
            }

            var payouts = new List<KeyValuePair<ulong, decimal>>();
            var notifications = new List<(UnturnedUser User, decimal Amount, string RoleName)>();

            foreach (UnturnedUser user in onlineUsers)
            {
                IReadOnlyCollection<IPermissionRole> roles = await _roleStore.GetRolesAsync(user, inherit: true);
                foreach (SalaryTierConfig tier in orderedTiers)
                {
                    IPermissionRole? match = roles.FirstOrDefault(r =>
                        string.Equals(r.Id, tier.GroupId, StringComparison.OrdinalIgnoreCase));

                    if (match != null)
                    {
                        payouts.Add(new KeyValuePair<ulong, decimal>(user.SteamId.m_SteamID, tier.Amount));
                        notifications.Add((user, tier.Amount, match.DisplayName ?? match.Id));
                        break;
                    }
                }
            }

            if (payouts.Count == 0)
            {
                return;
            }

            await UniTask.SwitchToThreadPool();
            await _database.BatchAddBalanceAsync(payouts).ConfigureAwait(false);
            await UniTask.SwitchToMainThread(token);

            string currency = _database.CurrencyName;
            string? icon = _configuration.GetValue<string>("chatIconUrl");
            string iconUrl = string.IsNullOrWhiteSpace(icon) ? Provider.configData.Browser.Icon : icon!.Trim();

            foreach ((UnturnedUser user, decimal amount, string roleName) in notifications)
            {
                string msg = _localizer["salary_received", new { Amount = amount.ToString("N2"), Currency = currency, Role = roleName }];
                await user.PrintMessageAsync(msg, System.Drawing.Color.White, true, iconUrl);
            }
        }

        public void Dispose() => Stop();
    }
}
