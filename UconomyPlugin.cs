using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenMod.API.Plugins;
using OpenMod.Unturned.Plugins;
using Uconomy.OpenMod.Services;

[assembly: PluginMetadata("Uconomy.OpenMod", DisplayName = "Uconomy", Description = "Async MySQL-backed economy provider for Unturned OpenMod.")]

namespace Uconomy.OpenMod
{
    public class UconomyPlugin : OpenModUnturnedPlugin
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<UconomyPlugin> _logger;
        private readonly IEconomyDatabaseService _database;
        private readonly ISalaryBatchService _salaryBatch;
        private readonly IExperienceSyncService _experienceSync;

        public IEconomyDatabaseService Database => _database;

        public UconomyPlugin(
            IConfiguration configuration,
            ILogger<UconomyPlugin> logger,
            IEconomyDatabaseService database,
            ISalaryBatchService salaryBatch,
            IExperienceSyncService experienceSync,
            IServiceProvider serviceProvider) : base(serviceProvider)
        {
            _configuration = configuration;
            _logger = logger;
            _database = database;
            _salaryBatch = salaryBatch;
            _experienceSync = experienceSync;
        }

        protected override async UniTask OnLoadAsync()
        {
            _ = Task.Run(() => _database.InitializeSchemaAsync());
            await UniTask.SwitchToMainThread();
            _salaryBatch.Start();
            _experienceSync.Start();

            if (_configuration.GetValue("debugMode", false))
            {
                _logger.LogInformation("Uconomy.OpenMod loaded.");
            }
        }

        protected override UniTask OnUnloadAsync()
        {
            _salaryBatch.Stop();
            _experienceSync.Stop();
            _database.Shutdown();

            if (_configuration.GetValue("debugMode", false))
            {
                _logger.LogInformation("Uconomy.OpenMod unloaded.");
            }

            return UniTask.CompletedTask;
        }
    }
}
