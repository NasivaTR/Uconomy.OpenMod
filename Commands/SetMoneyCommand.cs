using System;
using System.Globalization;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Localization;
using OpenMod.API.Users;
using OpenMod.Core.Commands;
using OpenMod.Core.Users;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using Uconomy.OpenMod.Services;

namespace Uconomy.OpenMod.Commands
{
    [Command("setmoney")]
    [CommandDescription("Sets a player's wallet balance directly.")]
    [CommandSyntax("<player|steamId> <amount>")]
    public class SetMoneyCommand : UnturnedCommand
    {
        private readonly IEconomyDatabaseService _database;
        private readonly IUserManager _userManager;
        private readonly IConfiguration _configuration;
        private readonly IStringLocalizer _localizer;

        public SetMoneyCommand(
            IEconomyDatabaseService database,
            IUserManager userManager,
            IConfiguration configuration,
            IStringLocalizer localizer,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _database = database;
            _userManager = userManager;
            _configuration = configuration;
            _localizer = localizer;
        }

        protected override async UniTask OnExecuteAsync()
        {
            if (Context.Parameters.Length != 2)
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["setmoney_usage"]);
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

            if (!decimal.TryParse(Context.Parameters[1], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out decimal amount) || amount < 0m)
            {
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["setmoney_invalid_amount"]);
                return;
            }

            amount = decimal.Round(amount, 2);
            string currency = _database.CurrencyName;

            try
            {
                await UniTask.SwitchToThreadPool();
                (_, decimal newBalance) = await _database.SetBalanceAsync(targetId, amount);
                await UniTask.SwitchToMainThread();

                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration,
                    _localizer["setmoney_updated", new { Target = targetName, Balance = newBalance.ToString("N2"), Currency = currency }]);

                if (targetUser is UnturnedUser receiver && Context.Actor.Id != targetId.ToString())
                {
                    await EconomyMessageHelper.SendAsync(receiver, _configuration,
                        _localizer["setmoney_target", new { Balance = newBalance.ToString("N2"), Currency = currency }]);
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
