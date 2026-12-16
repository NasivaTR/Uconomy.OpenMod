using System;
using System.Drawing;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Localization;
using OpenMod.API.Commands;
using OpenMod.API.Permissions;
using OpenMod.API.Users;
using OpenMod.Core.Commands;
using OpenMod.Core.Permissions;
using OpenMod.Core.Users;
using OpenMod.Unturned.Commands;
using OpenMod.Unturned.Users;
using SDG.Unturned;
using Uconomy.OpenMod.Services;

namespace Uconomy.OpenMod.Commands
{
    internal static class EconomyMessageHelper
    {
        public static string Plain(string text) => (text ?? string.Empty).Replace("<", string.Empty).Replace(">", string.Empty);

        public static async UniTask SendAsync(ICommandActor actor, IConfiguration configuration, string message)
        {
            if (actor is UnturnedUser user)
            {
                string? icon = configuration.GetValue<string>("chatIconUrl");
                string iconUrl = string.IsNullOrWhiteSpace(icon) ? Provider.configData.Browser.Icon : icon!.Trim();
                await user.PrintMessageAsync(message, Color.White, true, iconUrl);
            }
            else
            {
                await actor.PrintMessageAsync(Regex.Replace(message, "<.*?>", string.Empty));
            }
        }
    }

    [Command("wallet")]
    [CommandDescription("Displays your wallet balance or another player's balance.")]
    [CommandSyntax("[player|steamId]")]
    [RegisterCommandPermission("other", Description = "Allows checking another player's wallet balance.")]
    public class WalletCommand : UnturnedCommand
    {
        private readonly IEconomyDatabaseService _database;
        private readonly IUserManager _userManager;
        private readonly IPermissionChecker _permissionChecker;
        private readonly IConfiguration _configuration;
        private readonly IStringLocalizer _localizer;

        public WalletCommand(
            IEconomyDatabaseService database,
            IUserManager userManager,
            IPermissionChecker permissionChecker,
            IConfiguration configuration,
            IStringLocalizer localizer,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _database = database;
            _userManager = userManager;
            _permissionChecker = permissionChecker;
            _configuration = configuration;
            _localizer = localizer;
        }

        protected override async UniTask OnExecuteAsync()
        {
            ulong targetId;
            string displayName;

            if (Context.Parameters.Length == 0)
            {
                if (Context.Actor is not UnturnedUser self)
                {
                    await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["player_not_found"]);
                    return;
                }

                targetId = self.SteamId.m_SteamID;
                displayName = self.DisplayName;
            }
            else
            {
                if (Context.Actor is UnturnedUser &&
                    await CheckPermissionAsync("other") != PermissionGrantResult.Grant)
                {
                    await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["wallet_no_permission"]);
                    return;
                }

                string query = Context.Parameters[0];
                if (query.Length == 17 && ulong.TryParse(query, out ulong parsedId))
                {
                    targetId = parsedId;
                    IUser? found = await _userManager.FindUserAsync(KnownActorTypes.Player, query, UserSearchMode.FindById);
                    displayName = found?.DisplayName ?? parsedId.ToString();
                }
                else
                {
                    IUser? found = await _userManager.FindUserAsync(KnownActorTypes.Player, query, UserSearchMode.FindByNameOrId);
                    if (found == null || !ulong.TryParse(found.Id, out targetId))
                    {
                        await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["player_not_found"]);
                        return;
                    }

                    displayName = found.DisplayName;
                }
            }

            try
            {
                await UniTask.SwitchToThreadPool();
                decimal balance = await _database.GetBalanceAsync(targetId);
                await UniTask.SwitchToMainThread();

                string currency = _database.CurrencyName;
                bool isSelf = Context.Actor.Id == targetId.ToString();
                string message = isSelf
                    ? _localizer["wallet_self", new { Balance = balance.ToString("N2"), Currency = currency }]
                    : _localizer["wallet_other", new { Player = EconomyMessageHelper.Plain(displayName), Balance = balance.ToString("N2"), Currency = currency }];

                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, message);
            }
            catch
            {
                await UniTask.SwitchToMainThread();
                await EconomyMessageHelper.SendAsync(Context.Actor, _configuration, _localizer["database_error"]);
            }
        }
    }
}
