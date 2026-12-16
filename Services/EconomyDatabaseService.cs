using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using OpenMod.API.Eventing;
using OpenMod.API.Ioc;
using OpenMod.API.Plugins;
using OpenMod.Core.Users;
using OpenMod.Extensions.Economy.Abstractions;

namespace Uconomy.OpenMod.Services
{
    [PluginServiceImplementation(Lifetime = ServiceLifetime.Singleton)]
    public sealed class EconomyDatabaseService : IEconomyDatabaseService
    {
        private static readonly Regex SafeIdentifierRegex = new Regex("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

        private readonly IConfiguration _configuration;
        private readonly ILogger<EconomyDatabaseService> _logger;
        private readonly IEventBus _eventBus;
        private readonly IPluginAccessor<UconomyPlugin> _pluginAccessor;
        private readonly ConcurrentDictionary<ulong, decimal> _cache = new ConcurrentDictionary<ulong, decimal>();
        private readonly CancellationTokenSource _shutdownCts = new CancellationTokenSource();

        public EconomyDatabaseService(
            IConfiguration configuration,
            ILogger<EconomyDatabaseService> logger,
            IEventBus eventBus,
            IPluginAccessor<UconomyPlugin> pluginAccessor)
        {
            _configuration = configuration;
            _logger = logger;
            _eventBus = eventBus;
            _pluginAccessor = pluginAccessor;
        }

        public string CurrencyName => _configuration.GetValue<string>("currencyName") ?? "Credits";
        public string CurrencySymbol => _configuration.GetValue<string>("currencySymbol") ?? "$";

        private decimal InitialBalance => _configuration.GetValue("initialBalance", 100m);

        private string TableName
        {
            get
            {
                string? raw = _configuration.GetValue<string>("databaseTable");
                return !string.IsNullOrWhiteSpace(raw) && SafeIdentifierRegex.IsMatch(raw.Trim())
                    ? raw.Trim()
                    : "economy_accounts";
            }
        }

        private string BuildConnectionString()
        {
            var builder = new MySqlConnectionStringBuilder
            {
                Server = _configuration.GetValue<string>("databaseHost") ?? "localhost",
                Port = (uint)Math.Max(1, _configuration.GetValue("databasePort", 3306)),
                Database = _configuration.GetValue<string>("databaseName") ?? "unturned",
                UserID = _configuration.GetValue<string>("databaseUsername") ?? "unturned",
                Password = _configuration.GetValue<string>("databasePassword") ?? "password",
                Pooling = true,
                MinimumPoolSize = 1,
                MaximumPoolSize = (uint)Math.Max(1, _configuration.GetValue("maxPoolSize", 20)),
                ConnectionTimeout = (uint)Math.Max(1, _configuration.GetValue("connectionTimeoutSeconds", 5)),
                DefaultCommandTimeout = 10
            };

            return builder.ConnectionString;
        }

        public async Task InitializeSchemaAsync()
        {
            string sql = $@"
                CREATE TABLE IF NOT EXISTS `{TableName}` (
                    `steam_id` BIGINT UNSIGNED NOT NULL,
                    `balance` DECIMAL(15,2) NOT NULL DEFAULT 0.00,
                    `updated_at` TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
                    PRIMARY KEY (`steam_id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;";

            CancellationToken token = _shutdownCts.Token;
            bool logged = false;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var conn = new MySqlConnection(BuildConnectionString());
                    await conn.OpenAsync(token).ConfigureAwait(false);
                    using var cmd = new MySqlCommand(sql, conn);
                    await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (!logged)
                    {
                        logged = true;
                        _logger.LogError(ex, "Uconomy MySQL initialization failed. Retrying every 10 seconds.");
                    }
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        public async Task EnsureAccountAsync(ulong steamId)
        {
            if (steamId == 0)
            {
                return;
            }

            try
            {
                string sql = $@"
                    INSERT IGNORE INTO `{TableName}` (`steam_id`, `balance`)
                    VALUES (@steamId, @initialBalance);
                    SELECT `balance` FROM `{TableName}` WHERE `steam_id` = @steamId;";

                using var conn = new MySqlConnection(BuildConnectionString());
                await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
                using var cmd = new MySqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@steamId", steamId);
                cmd.Parameters.AddWithValue("@initialBalance", InitialBalance);

                object? result = await cmd.ExecuteScalarAsync(_shutdownCts.Token).ConfigureAwait(false);
                if (result != null && result != DBNull.Value)
                {
                    _cache[steamId] = Convert.ToDecimal(result);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_configuration.GetValue("debugMode", false))
                {
                    _logger.LogDebug(ex, "EnsureAccountAsync failed for {SteamId}", steamId);
                }
            }
        }

        public async Task<decimal> GetBalanceAsync(ulong steamId)
        {
            if (steamId == 0)
            {
                return 0m;
            }

            string sql = $"SELECT `balance` FROM `{TableName}` WHERE `steam_id` = @steamId;";
            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@steamId", steamId);

            object? result = await cmd.ExecuteScalarAsync(_shutdownCts.Token).ConfigureAwait(false);
            if (result == null || result == DBNull.Value)
            {
                await EnsureAccountAsync(steamId).ConfigureAwait(false);
                return _cache.TryGetValue(steamId, out decimal cached) ? cached : InitialBalance;
            }

            decimal balance = Convert.ToDecimal(result);
            _cache[steamId] = balance;
            return balance;
        }

        public async Task<(decimal OldBalance, decimal NewBalance)> AddBalanceAsync(ulong steamId, decimal delta, string? reason = null)
        {
            if (steamId == 0)
            {
                return (0m, 0m);
            }

            decimal oldBalance = _cache.TryGetValue(steamId, out decimal cached)
                ? cached
                : await GetBalanceAsync(steamId).ConfigureAwait(false);

            string sql = $@"
                INSERT INTO `{TableName}` (`steam_id`, `balance`)
                VALUES (@steamId, GREATEST(0, @initialBalance + @delta))
                ON DUPLICATE KEY UPDATE `balance` = GREATEST(0, `balance` + @delta);
                SELECT `balance` FROM `{TableName}` WHERE `steam_id` = @steamId;";

            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@steamId", steamId);
            cmd.Parameters.AddWithValue("@initialBalance", InitialBalance);
            cmd.Parameters.AddWithValue("@delta", delta);

            object? result = await cmd.ExecuteScalarAsync(_shutdownCts.Token).ConfigureAwait(false);
            decimal newBalance = result != null && result != DBNull.Value ? Convert.ToDecimal(result) : 0m;
            _cache[steamId] = newBalance;

            RaiseBalanceUpdated(steamId, oldBalance, newBalance, reason);
            return (oldBalance, newBalance);
        }

        public async Task<(bool Success, decimal OldBalance, decimal NewBalance)> TryWithdrawAsync(ulong steamId, decimal amount, string? reason = null)
        {
            if (steamId == 0 || amount < 0m)
            {
                return (false, 0m, 0m);
            }

            if (amount == 0m)
            {
                decimal current = await GetBalanceAsync(steamId).ConfigureAwait(false);
                return (true, current, current);
            }

            bool hasCached = _cache.TryGetValue(steamId, out decimal oldBalance);
            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);

            if (!hasCached)
            {
                string ensureSql = $"INSERT IGNORE INTO `{TableName}` (`steam_id`, `balance`) VALUES (@steamId, @initialBalance);";
                using var ensureCmd = new MySqlCommand(ensureSql, conn);
                ensureCmd.Parameters.AddWithValue("@steamId", steamId);
                ensureCmd.Parameters.AddWithValue("@initialBalance", InitialBalance);
                await ensureCmd.ExecuteNonQueryAsync(_shutdownCts.Token).ConfigureAwait(false);
            }

            string sql = $@"
                UPDATE `{TableName}`
                SET `balance` = `balance` - @amount
                WHERE `steam_id` = @steamId AND `balance` >= @amount;
                SELECT ROW_COUNT(), `balance` FROM `{TableName}` WHERE `steam_id` = @steamId;";

            using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@steamId", steamId);
            cmd.Parameters.AddWithValue("@amount", amount);

            int affected = 0;
            decimal newBalance = 0m;
            using (var reader = await cmd.ExecuteReaderAsync(_shutdownCts.Token).ConfigureAwait(false))
            {
                if (await reader.ReadAsync(_shutdownCts.Token).ConfigureAwait(false))
                {
                    affected = reader.GetInt32(0);
                    newBalance = reader.GetDecimal(1);
                }
            }

            _cache[steamId] = newBalance;
            if (affected == 0)
            {
                return (false, newBalance, newBalance);
            }

            if (!hasCached)
            {
                oldBalance = newBalance + amount;
            }

            RaiseBalanceUpdated(steamId, oldBalance, newBalance, reason);
            return (true, oldBalance, newBalance);
        }

        public async Task<(decimal OldBalance, decimal NewBalance)> SetBalanceAsync(ulong steamId, decimal balance)
        {
            if (steamId == 0)
            {
                return (0m, 0m);
            }

            decimal oldBalance = _cache.TryGetValue(steamId, out decimal cached)
                ? cached
                : await GetBalanceAsync(steamId).ConfigureAwait(false);

            decimal clamped = Math.Max(0m, balance);
            string sql = $@"
                INSERT INTO `{TableName}` (`steam_id`, `balance`)
                VALUES (@steamId, @balance)
                ON DUPLICATE KEY UPDATE `balance` = @balance;";

            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@steamId", steamId);
            cmd.Parameters.AddWithValue("@balance", clamped);
            await cmd.ExecuteNonQueryAsync(_shutdownCts.Token).ConfigureAwait(false);

            _cache[steamId] = clamped;
            RaiseBalanceUpdated(steamId, oldBalance, clamped, "SetBalance");
            return (oldBalance, clamped);
        }

        public async Task<(bool Success, decimal SenderOld, decimal SenderNew, decimal ReceiverOld, decimal ReceiverNew)> TryTransferAsync(ulong senderId, ulong receiverId, decimal amount)
        {
            if (senderId == 0 || receiverId == 0 || senderId == receiverId || amount <= 0m)
            {
                return (false, 0m, 0m, 0m, 0m);
            }

            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var tx = await conn.BeginTransactionAsync(_shutdownCts.Token).ConfigureAwait(false);

            try
            {
                decimal senderOld = await GetBalanceInternalAsync(conn, senderId, tx).ConfigureAwait(false);
                string deductSql = $@"
                    UPDATE `{TableName}`
                    SET `balance` = `balance` - @amount
                    WHERE `steam_id` = @senderId AND `balance` >= @amount;";

                using (var deductCmd = new MySqlCommand(deductSql, conn, tx))
                {
                    deductCmd.Parameters.AddWithValue("@senderId", senderId);
                    deductCmd.Parameters.AddWithValue("@amount", amount);
                    int rows = await deductCmd.ExecuteNonQueryAsync(_shutdownCts.Token).ConfigureAwait(false);
                    if (rows == 0)
                    {
                        await tx.RollbackAsync(_shutdownCts.Token).ConfigureAwait(false);
                        _cache[senderId] = senderOld;
                        return (false, senderOld, senderOld, 0m, 0m);
                    }
                }

                decimal receiverOld = await GetBalanceInternalAsync(conn, receiverId, tx).ConfigureAwait(false);
                string creditSql = $@"
                    INSERT INTO `{TableName}` (`steam_id`, `balance`)
                    VALUES (@receiverId, @initialBalance + @amount)
                    ON DUPLICATE KEY UPDATE `balance` = `balance` + @amount;";

                using (var creditCmd = new MySqlCommand(creditSql, conn, tx))
                {
                    creditCmd.Parameters.AddWithValue("@receiverId", receiverId);
                    creditCmd.Parameters.AddWithValue("@initialBalance", InitialBalance);
                    creditCmd.Parameters.AddWithValue("@amount", amount);
                    await creditCmd.ExecuteNonQueryAsync(_shutdownCts.Token).ConfigureAwait(false);
                }

                decimal senderNew = await GetBalanceInternalAsync(conn, senderId, tx).ConfigureAwait(false);
                decimal receiverNew = await GetBalanceInternalAsync(conn, receiverId, tx).ConfigureAwait(false);
                await tx.CommitAsync(_shutdownCts.Token).ConfigureAwait(false);

                _cache[senderId] = senderNew;
                _cache[receiverId] = receiverNew;

                RaiseBalanceUpdated(senderId, senderOld, senderNew, $"Transfer to {receiverId}");
                RaiseBalanceUpdated(receiverId, receiverOld, receiverNew, $"Transfer from {senderId}");

                return (true, senderOld, senderNew, receiverOld, receiverNew);
            }
            catch
            {
                try
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
                throw;
            }
        }

        public async Task<Dictionary<ulong, decimal>> GetBalancesBatchAsync(IReadOnlyList<ulong> steamIds)
        {
            var result = new Dictionary<ulong, decimal>();
            if (steamIds == null || steamIds.Count == 0)
            {
                return result;
            }

            var paramNames = new string[steamIds.Count];
            for (int i = 0; i < steamIds.Count; i++)
            {
                paramNames[i] = $"@p{i}";
            }

            string sql = $"SELECT `steam_id`, `balance` FROM `{TableName}` WHERE `steam_id` IN ({string.Join(",", paramNames)});";
            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var cmd = new MySqlCommand(sql, conn);
            for (int i = 0; i < steamIds.Count; i++)
            {
                cmd.Parameters.AddWithValue(paramNames[i], steamIds[i]);
            }

            using var reader = await cmd.ExecuteReaderAsync(_shutdownCts.Token).ConfigureAwait(false);
            while (await reader.ReadAsync(_shutdownCts.Token).ConfigureAwait(false))
            {
                ulong id = reader.GetUInt64(0);
                decimal bal = reader.GetDecimal(1);
                result[id] = bal;
                _cache[id] = bal;
            }

            return result;
        }

        public async Task BatchAddBalanceAsync(IReadOnlyList<KeyValuePair<ulong, decimal>> payouts)
        {
            if (payouts == null || payouts.Count == 0)
            {
                return;
            }

            using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(_shutdownCts.Token).ConfigureAwait(false);
            using var tx = await conn.BeginTransactionAsync(_shutdownCts.Token).ConfigureAwait(false);

            try
            {
                string sql = $@"
                    INSERT INTO `{TableName}` (`steam_id`, `balance`)
                    VALUES (@steamId, GREATEST(0, @initialBalance + @delta))
                    ON DUPLICATE KEY UPDATE `balance` = GREATEST(0, `balance` + @delta);";

                using var cmd = new MySqlCommand(sql, conn, tx);
                var pSteamId = cmd.Parameters.Add("@steamId", MySqlDbType.UInt64);
                var pInitial = cmd.Parameters.Add("@initialBalance", MySqlDbType.Decimal);
                var pDelta = cmd.Parameters.Add("@delta", MySqlDbType.Decimal);
                pInitial.Value = InitialBalance;

                foreach (KeyValuePair<ulong, decimal> entry in payouts)
                {
                    pSteamId.Value = entry.Key;
                    pDelta.Value = entry.Value;
                    await cmd.ExecuteNonQueryAsync(_shutdownCts.Token).ConfigureAwait(false);
                }

                await tx.CommitAsync(_shutdownCts.Token).ConfigureAwait(false);
                await GetBalancesBatchAsync(payouts.Select(p => p.Key).ToList()).ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
                throw;
            }
        }

        public void EvictCache(ulong steamId) => _cache.TryRemove(steamId, out _);

        public void Shutdown()
        {
            if (!_shutdownCts.IsCancellationRequested)
            {
                _shutdownCts.Cancel();
            }
            _shutdownCts.Dispose();
            _cache.Clear();
        }

        private async Task<decimal> GetBalanceInternalAsync(MySqlConnection conn, ulong steamId, MySqlTransaction? tx = null)
        {
            string sql = $"SELECT `balance` FROM `{TableName}` WHERE `steam_id` = @steamId;";
            using var cmd = new MySqlCommand(sql, conn, tx);
            cmd.Parameters.AddWithValue("@steamId", steamId);
            object? res = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return res != null && res != DBNull.Value ? Convert.ToDecimal(res) : 0m;
        }

        // The event is raised on the main thread without making the caller wait for it: a plugin that
        // waits for a balance change on the main thread would otherwise deadlock the server.
        private void RaiseBalanceUpdated(ulong steamId, decimal oldBalance, decimal newBalance, string? reason)
        {
            UconomyPlugin? plugin = _pluginAccessor.Instance;
            if (plugin == null)
            {
                return;
            }

            UniTask.Void(async () =>
            {
                try
                {
                    await UniTask.SwitchToMainThread();
                    var evt = new BalanceUpdatedEvent(steamId.ToString(), KnownActorTypes.Player, oldBalance, newBalance, reason);
                    await _eventBus.EmitAsync(plugin, this, evt);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "A balance-changed event handler failed.");
                }
            });
        }
    }
}
