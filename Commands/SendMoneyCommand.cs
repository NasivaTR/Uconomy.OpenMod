using System;
using System.Globalization;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using OpenMod.API.Users;
using OpenMod.Core.Commands;
using OpenMod.Core.Users;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using Uconomy.OpenMod.Services;

namespace Uconomy.OpenMod.Commands
{
    [Command("sendmoney")]
    [CommandDescription("Transfers money from your wallet to another player.")]
    [CommandSyntax("<player|steamId> <amount>")]
    public class SendMoneyCommand : UnturnedCommand
    {
        private readonly IEconomyDatabaseService _database;
        private readonly IExperienceSyncService _experienceSync;
        private readonly IUserManager _userManager;
        private readonly IConfiguration _configuration;
        private readonly IStringLocalizer _localizer;
        private readonly ILogger<SendMoneyCommand> _logger;

        public SendMoneyCommand(
            IEconomyDatabaseService database,
            IExperienceSyncService experienceSync,
            IUserManager userManager,
            IConfiguration configuration,
            IStringLocalizer localizer,
            ILogger<SendMoneyCommand> logger,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _database = database;
            _experienceSync = experienceSync;
            _userManager = userManager;
            _configuration = configuration;
            _localizer = localizer;
            _logger = logger;
        }

        protected override async UniTask OnExecuteAsync()
        {
            if (Context.Parameters.Length != 2)
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["sendmoney_usage"]);
                return;
            }

            string query = Context.Parameters[0];
            IUser? targetUser = await _userManager.FindUserAsync(KnownActorTypes.Player, query, UserSearchMode.FindByNameOrId);
            ulong targetId;
            string targetName;

            if (targetUser != null && ulong.TryParse(targetUser.Id, out targetId))
            {
                targetName = EconomyMessageHelper.Plain(targetUser.DisplayName);
            }
            else if (query.Length == 17 && ulong.TryParse(query, out targetId))
            {
                targetName = targetId.ToString();
            }
            else
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["player_not_found"]);
                return;
            }

            if (Context.Actor is UnturnedUser sender && sender.SteamId.m_SteamID == targetId)
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["sendmoney_self"]);
                return;
            }

            if (!decimal.TryParse(Context.Parameters[1], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out decimal amount) || decimal.Round(amount, 2) <= 0m)
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["invalid_amount"]);
                return;
            }

            amount = decimal.Round(amount, 2);
            string currency = _database.CurrencyName;

            try
            {
                if (Context.Actor is not UnturnedUser playerSender)
                {
                    await UniTask.SwitchToThreadPool();
                    await _database.AddBalanceAsync(targetId, amount, "ConsoleGrant");
                    await UniTask.SwitchToMainThread();

                    _logger.LogInformation("Console granted {Amount} {Currency} to {Target}.", amount.ToString("N2"), currency, targetName);
                    if (targetUser is UnturnedUser onlineReceiver)
                    {
                        await EconomyMessageHelper.SendAsync(onlineReceiver, _configuration,
                            _localizer["sendmoney_system", new { Amount = amount.ToString("N2"), Currency = currency }]);
                    }
                    return;
                }

                await UniTask.SwitchToThreadPool();
                (bool success, _, decimal senderNew, _, decimal receiverNew) = await _database.TryTransferAsync(playerSender.SteamId.m_SteamID, targetId, amount);
                await UniTask.SwitchToMainThread();

                if (!success)
                {
                    await EconomyMessageHelper.SendAsync(playerSender, _configuration, _localizer["insufficient_funds"]);
                    return;
                }

                bool syncExp = _configuration.GetValue("syncExperience", false);
                if (syncExp)
                {
                    _experienceSync.SetPlayerExperienceSilently(playerSender.Player.Player, ExperienceSyncService.ClampExperience(senderNew));
                }

                await EconomyMessageHelper.SendAsync(playerSender, _configuration,
                    _localizer["sendmoney_sent", new { Amount = amount.ToString("N2"), Currency = currency, Target = targetName }]);

                if (targetUser is UnturnedUser receiver)
                {
                    if (syncExp)
                    {
                        _experienceSync.SetPlayerExperienceSilently(receiver.Player.Player, ExperienceSyncService.ClampExperience(receiverNew));
                    }
                    await EconomyMessageHelper.SendAsync(receiver, _configuration,
                        _localizer["sendmoney_received", new { Sender = EconomyMessageHelper.Plain(playerSender.DisplayName), Amount = amount.ToString("N2"), Currency = currency }]);
                }
            }
            catch
            {
                await UniTask.SwitchToMainThread();
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["database_error"]);
            }
        }
    }
}
