using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using OpenMod.API.Ioc;
using OpenMod.API.Plugins;
using OpenMod.API.Prioritization;
using OpenMod.Extensions.Economy.Abstractions;

namespace Uconomy.OpenMod.Services
{
    [ServiceImplementation(Lifetime = ServiceLifetime.Singleton, Priority = Priority.High)]
    public sealed class UconomyEconomyProvider : IEconomyProvider
    {
        private readonly IPluginAccessor<UconomyPlugin> _pluginAccessor;

        public UconomyEconomyProvider(IPluginAccessor<UconomyPlugin> pluginAccessor)
        {
            _pluginAccessor = pluginAccessor;
        }

        private IEconomyDatabaseService Database =>
            _pluginAccessor.Instance?.Database ?? throw new InvalidOperationException("Uconomy.OpenMod is not loaded.");

        public string CurrencyName => _pluginAccessor.Instance?.Database.CurrencyName ?? "Credits";
        public string CurrencySymbol => _pluginAccessor.Instance?.Database.CurrencySymbol ?? "$";

        public async Task<decimal> GetBalanceAsync(string ownerId, string ownerType)
        {
            ulong steamId = ParseSteamId(ownerId);
            return await Database.GetBalanceAsync(steamId).ConfigureAwait(false);
        }

        public async Task<decimal> UpdateBalanceAsync(string ownerId, string ownerType, decimal changeAmount, string? reason)
        {
            ulong steamId = ParseSteamId(ownerId);
            if (changeAmount < 0m)
            {
                decimal amount = -changeAmount;
                (bool success, _, decimal newBalance) = await Database.TryWithdrawAsync(steamId, amount, reason).ConfigureAwait(false);
                if (!success)
                {
                    throw new NotEnoughBalanceException("Insufficient balance.", newBalance);
                }
                return newBalance;
            }

            (_, decimal updated) = await Database.AddBalanceAsync(steamId, changeAmount, reason).ConfigureAwait(false);
            return updated;
        }

        public async Task SetBalanceAsync(string ownerId, string ownerType, decimal balance)
        {
            ulong steamId = ParseSteamId(ownerId);
            await Database.SetBalanceAsync(steamId, balance).ConfigureAwait(false);
        }

        private static ulong ParseSteamId(string ownerId)
        {
            if (!ulong.TryParse(ownerId, out ulong steamId) || steamId == 0)
            {
                throw new ArgumentException($"Invalid SteamID64 ownerId: {ownerId}", nameof(ownerId));
            }
            return steamId;
        }
    }
}
