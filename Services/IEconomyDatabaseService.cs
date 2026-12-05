using System.Collections.Generic;
using System.Threading.Tasks;
using OpenMod.API.Ioc;

namespace Uconomy.OpenMod.Services
{
    [Service]
    public interface IEconomyDatabaseService
    {
        string CurrencyName { get; }
        string CurrencySymbol { get; }

        Task InitializeSchemaAsync();
        Task EnsureAccountAsync(ulong steamId);
        Task<decimal> GetBalanceAsync(ulong steamId);
        Task<(decimal OldBalance, decimal NewBalance)> AddBalanceAsync(ulong steamId, decimal delta, string? reason = null);
        Task<(bool Success, decimal OldBalance, decimal NewBalance)> TryWithdrawAsync(ulong steamId, decimal amount, string? reason = null);
        Task<(decimal OldBalance, decimal NewBalance)> SetBalanceAsync(ulong steamId, decimal balance);
        Task<(bool Success, decimal SenderOld, decimal SenderNew, decimal ReceiverOld, decimal ReceiverNew)> TryTransferAsync(ulong senderId, ulong receiverId, decimal amount);
        Task<Dictionary<ulong, decimal>> GetBalancesBatchAsync(IReadOnlyList<ulong> steamIds);
        Task BatchAddBalanceAsync(IReadOnlyList<KeyValuePair<ulong, decimal>> payouts);
        void EvictCache(ulong steamId);
        void Shutdown();
    }
}
