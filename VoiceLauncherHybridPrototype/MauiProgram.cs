using DataAccessLibrary;
using DataAccessLibrary.Configuration;
using DataAccessLibrary.Models;
using DataAccessLibrary.Repositories;
using SampleApplication.Repositories;
using SampleApplication.Services;
using DataAccessLibrary.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using RazorClassLibrary.Pages;
using RazorClassLibrary.Services;
using Blazored.Toast;
using Blazored.Modal;
using VoiceLauncher.Repositories;
using VoiceLauncher.Services;
using VoiceLauncherHybridPrototype.Services;

namespace VoiceLauncherHybridPrototype;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        var diagnosticsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceLauncherHybridPrototype");
        Directory.CreateDirectory(diagnosticsDirectory);
        var diagnosticsPath = Path.Combine(diagnosticsDirectory, "prototype-diagnostics.log");
        builder.Logging.AddProvider(new PrototypeFileLoggerProvider(diagnosticsPath));
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.UseMauiApp<App>().ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddSingleton<PrototypeWindowService>();
        builder.Services.AddHttpClient();
        builder.Services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>().CreateClient());
        builder.Services.AddBlazoredToast();
        builder.Services.AddBlazoredModal();
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<ComponentCacheService>();

        var dbPath = DatabaseConfiguration.GetDatabasePath();
        builder.Services.AddDbContextFactory<ApplicationDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
        builder.Services.AddAutoMapper(cfg => { }, AppDomain.CurrentDomain.GetAssemblies());
        builder.Services.AddSingleton<ApplicationMappingService>();
        builder.Services.AddSingleton<IWindowsService, MauiWindowsService>();
        builder.Services.AddSingleton<IExternalUriLauncher, MauiExternalUriLauncher>();
        builder.Services.AddSingleton<IFolderWalkerPlatformService, MauiFolderWalkerPlatformService>();
        builder.Services.AddSingleton<SpeechFileSearchService>();
        builder.Services.AddSingleton<ISpeechFileSearchPlatformService, MauiSpeechFileSearchPlatformService>();

        builder.Services.AddScoped<ICustomIntelliSenseRepository, CustomIntelliSenseRepository>();
        builder.Services.AddScoped<ICustomIntelliSenseDataService, CustomIntelliSenseDataService>();
        builder.Services.AddScoped<ILanguageRepository, LanguageRepository>();
        builder.Services.AddScoped<ILanguageDataService, LanguageDataService>();
        builder.Services.AddScoped<LanguageService>();
        builder.Services.AddScoped<GeneralLookupService>();
        builder.Services.AddScoped<ComputerService>();
        builder.Services.AddScoped<AdditionalCommandService>();
        builder.Services.AddScoped<CustomIntellisenseService>();

        builder.Services.AddScoped<IPromptRepository, PromptRepository>();
        builder.Services.AddScoped<IQuickPromptRepository, QuickPromptRepository>();
        builder.Services.AddScoped<IPromptDataService, PromptDataService>();
        builder.Services.AddScoped<IQuickPromptDataService, QuickPromptDataService>();
        builder.Services.AddScoped<ITalonVoiceCommandDataService, TalonVoiceCommandDataService>();
        builder.Services.AddScoped<ILauncherRepository, LauncherRepository>();
        builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
        builder.Services.AddScoped<ICategoryDataService, CategoryDataService>();
        builder.Services.AddScoped<IValueToInsertRepository, ValueToInsertRepository>();
        builder.Services.AddScoped<IValueToInsertDataService, ValueToInsertDataService>();
        builder.Services.AddScoped<ILauncherDataService, LauncherDataService>();
        builder.Services.AddScoped<CategoryService>();
        builder.Services.AddScoped<LauncherMultipleLauncherBridgeDataService>();
        builder.Services.AddScoped<LauncherService>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
