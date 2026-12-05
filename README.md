# 💰 Uconomy.OpenMod

**Fast MySQL economy with cached balances, safe transfers and role salaries.**

![OpenMod](https://img.shields.io/badge/OpenMod-3.8%2B-7c3aed?style=for-the-badge) [![NuGet](https://img.shields.io/nuget/v/Uconomy.OpenMod?style=for-the-badge&color=16a34a)](https://www.nuget.org/packages/Uconomy.OpenMod) [![License](https://img.shields.io/badge/License-MIT-64748b?style=for-the-badge)](https://github.com/NasivaTR/Uconomy.OpenMod/blob/main/LICENSE)

[**⬇️ Download**](https://github.com/NasivaTR/Uconomy.OpenMod/releases/latest) · [RocketMod version](https://github.com/NasivaTR/Uconomy)

## ✨ Features

- Pooled async MySQL with an in-memory balance cache.
- Atomic transfers that can never go negative.
- Batched salaries by role and optional experience sync.
- Registers as an OpenMod `IEconomyProvider`, so shop plugins work with it.

## ⚡ Setup

```text
openmod install Uconomy.OpenMod
openmod reload
```

Settings are created in `OpenMod/plugins/Uconomy.OpenMod/`. Manual install: put the DLL files from [Releases](https://github.com/NasivaTR/Uconomy.OpenMod/releases/latest) into `OpenMod/plugins/`.

## 🎮 Commands

| Command | Permission | What it does |
| --- | --- | --- |
| `/wallet [player\|steamId]` | `Uconomy.OpenMod:commands.wallet` | Shows a balance. |
| `/sendmoney <player\|steamId> <amount>` | `Uconomy.OpenMod:commands.sendmoney` | Sends money. |
| `/setmoney <player\|steamId> <amount>` | `Uconomy.OpenMod:commands.setmoney` | Sets a balance. |
| *(permission)* | `Uconomy.OpenMod:commands.wallet.other` | Checks other players' balances. |

Permission example:

```yaml
# Players
- Uconomy.OpenMod:commands.wallet
- Uconomy.OpenMod:commands.sendmoney

# Staff only
- Uconomy.OpenMod:commands.setmoney
```

## ⚙️ Configuration

`config.yaml`

```yaml
# Print startup and database logs
debugMode: false
# MySQL server
databaseHost: "localhost"
# MySQL port
databasePort: 3306
# Database
databaseName: "unturned"
# User
databaseUsername: "unturned"
# Change this
databasePassword: "password"
# Table name
databaseTable: "economy_accounts"
# Pooled connections
maxPoolSize: 20
# Connection timeout
connectionTimeoutSeconds: 5
# Starting balance
initialBalance: 100
# Currency name
currencyName: "Credits"
# Currency symbol
currencySymbol: "$"
# Mirror experience as money
syncExperience: false
# Sync interval
experienceSyncIntervalSeconds: 10
# Pay salaries
enableSalaries: false
# Pay interval
salaryIntervalSeconds: 900
# Highest matching role wins
salaryTiers:
  - groupId: "default"
    amount: 15
  - groupId: "vip"
    amount: 40
  - groupId: "moderator"
    amount: 60
# Fallback chat colour
messageColor: "#4ade80"
# Chat icon
chatIconUrl: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1fa99.png"
```

## 💬 Translations

`translations.yaml`

```yaml
wallet_self: "<color=#4ade80><b>[Uconomy]</b></color> <color=#e2e8f0>Your wallet balance is</color> <color=#facc15><b>{Balance} {Currency}</b></color><color=#e2e8f0>.</color>"
wallet_other: "<color=#38bdf8><b>[Uconomy]</b></color> <color=#facc15><b>{Player}</b></color> <color=#e2e8f0>currently holds</color> <color=#4ade80><b>{Balance} {Currency}</b></color><color=#e2e8f0>.</color>"
wallet_no_permission: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>You do not have permission to inspect another player's wallet.</color>"
player_not_found: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>Player not found. Try an exact name or SteamID64.</color>"
sendmoney_usage: "<color=#facc15><b>[Uconomy]</b></color> <color=#e2e8f0>Usage:</color> <color=#38bdf8>/sendmoney &lt;player|steamId&gt; &lt;amount&gt;</color>"
sendmoney_self: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>You cannot transfer funds to yourself.</color>"
invalid_amount: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>Please enter a valid positive amount.</color>"
insufficient_funds: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>Insufficient balance for this transfer.</color>"
sendmoney_sent: "<color=#4ade80><b>[Uconomy]</b></color> <color=#e2e8f0>Sent</color> <color=#facc15><b>{Amount} {Currency}</b></color> <color=#e2e8f0>to</color> <color=#38bdf8><b>{Target}</b></color><color=#e2e8f0>.</color>"
sendmoney_received: "<color=#4ade80><b>[Uconomy]</b></color> <color=#38bdf8><b>{Sender}</b></color> <color=#e2e8f0>sent you</color> <color=#facc15><b>{Amount} {Currency}</b></color><color=#e2e8f0>.</color>"
sendmoney_system: "<color=#4ade80><b>[Uconomy]</b></color> <color=#e2e8f0>You received</color> <color=#facc15><b>{Amount} {Currency}</b></color> <color=#e2e8f0>from the server.</color>"
setmoney_usage: "<color=#a855f7><b>[Uconomy Admin]</b></color> <color=#e2e8f0>Usage:</color> <color=#38bdf8>/setmoney &lt;player|steamId&gt; &lt;amount&gt;</color>"
setmoney_invalid_amount: "<color=#f87171><b>[Uconomy Admin]</b></color> <color=#e2e8f0>Balance must be 0 or greater.</color>"
setmoney_updated: "<color=#a855f7><b>[Uconomy Admin]</b></color> <color=#e2e8f0>Set</color> <color=#38bdf8><b>{Target}</b></color><color=#e2e8f0>'s balance to</color> <color=#facc15><b>{Balance} {Currency}</b></color><color=#e2e8f0>.</color>"
setmoney_target: "<color=#a855f7><b>[Uconomy]</b></color> <color=#e2e8f0>Your wallet balance was set to</color> <color=#facc15><b>{Balance} {Currency}</b></color><color=#e2e8f0>.</color>"
salary_received: "<color=#4ade80><b>[Uconomy]</b></color> <color=#e2e8f0>Payday! Earned</color> <color=#facc15><b>{Amount} {Currency}</b></color> <color=#94a3b8>({Role})</color><color=#e2e8f0>.</color>"
database_error: "<color=#f87171><b>[Uconomy]</b></color> <color=#e2e8f0>Economy database is temporarily unavailable.</color>"
```

## 📌 Good to Know

- Needs a reachable MySQL or MariaDB server. The table is created automatically.

## 🤝 Support & Contact

Discord: `nasiva` · [Report an issue](https://github.com/NasivaTR/Uconomy.OpenMod/issues)

MIT licensed, provided "as is" without warranty. Default chat icons are [Twemoji](https://github.com/twitter/twemoji) graphics, CC-BY 4.0. Bundles `MySqlConnector` (MIT). Adapted and rewritten from [RestoreMonarchyPlugins/Uconomy](https://github.com/RestoreMonarchyPlugins/Uconomy), originally by `fr34kyn01535`.
