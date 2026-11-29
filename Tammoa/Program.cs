using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Photino.NET;
using Photino.NET.Server;
using Tammoa.Api;
using Tammoa.Helper;
using Tammoa.Repositories;
using Tammoa.Services;
using Tammoa.Services.Cards;
using Tammoa.Services.Tools;

namespace Tammoa;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Packaged apps are not launched from their own folder; the static server resolves wwwroot from the cwd.
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);

        // This already built the host, so its DI container is sealed: app services get their own container.
        var app = PhotinoServer.CreateStaticFileServer(args, out string baseUrl);
        var apiUrl = baseUrl; // release: the UI and the API are served by the same server
#if DEBUG
        // Dev only: the Vite proxy needs a known API address. 8000 (or TAMMOA_PORT) if free, else up to 5 random ports, else give up.
        // The UI of a packaged app is served by the static server itself (baseUrl, a free port of its own), so release binds nothing extra.
        int apiPort;
        try { apiPort = PortFinder.Choose(PortFinder.PreferredFrom(Environment.GetEnvironmentVariable(PortFinder.PortEnvVar))); }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.ExitCode = 1;
            return;
        }
        app.Urls.Add($"http://localhost:{apiPort}");
        apiUrl = $"http://localhost:{apiPort}"; // the UI is on the Vite server in dev: the API has its own address
        PortFinder.WritePortFile(PortFinder.PortFile(), apiPort);
        Console.WriteLine($"API: http://localhost:{apiPort}");
#endif

        DataPaths.RestrictToOwner(DataPaths.DataDir()); // the database holds connection keys
        var services = new ServiceCollection();
        services.AddSingleton<IAppInfoService, AppInfoService>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IFlowRepository>(_ => new FlowRepository(DataPaths.DatabaseFile()));
        services.AddSingleton<IFlowService, FlowService>();
        services.AddSingleton<ISettingsRepository>(_ => new SettingsRepository(Path.Combine(DataPaths.DataDir(), "settings.json")));
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IFolderOpener, FolderOpener>();
        services.AddSingleton<ITemplateEngine, TemplateEngine>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<ICardType, ManualTriggerCard>();
        services.AddSingleton<ICardType, SetValueCard>();
        services.AddSingleton<ICardType, ScriptCard>();
        services.AddSingleton<ICardType, IfCard>();
        services.AddSingleton<ICardType, WaitCard>();
        services.AddSingleton<ICardType, HttpRequestCard>();
        services.AddSingleton<ICardType, JsonCard>();
        services.AddSingleton<ICardType, MergeCard>();
        services.AddSingleton<ICardType, ReadFileCard>();
        services.AddSingleton<ICardType, WriteFileCard>();
        services.AddSingleton<ICardType, OllamaCard>();
        services.AddSingleton<ICardType, DataStoreCard>();
        services.AddSingleton<ICardType, ScheduleTriggerCard>();
        services.AddSingleton<ICardType, ChatTriggerCard>();
        services.AddSingleton<ICardType, ChatReplyCard>();
        services.AddSingleton<ICardType, GeminiCard>();
        services.AddSingleton<IDataRepository>(_ => new DataRepository(DataPaths.DataDir()));
        services.AddSingleton<IDataService, DataService>();
        services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan }); // cards enforce their own timeouts
        services.AddSingleton<IHttpRequestRunner, HttpRequestRunner>();
        services.AddSingleton<IOllamaClient, OllamaClient>();
        services.AddSingleton<IGeminiClient, GeminiClient>();
        services.AddSingleton<ITool, ReadFileTool>();
        services.AddSingleton<ITool, WriteFileTool>();
        services.AddSingleton<ITool, HttpRequestTool>();
        services.AddSingleton<ITool, RunScriptTool>();
        services.AddSingleton<ITool, CheckPageTool>();
        services.AddSingleton<IToolRegistry, ToolRegistry>();
        services.AddSingleton<IToolLoop, ToolLoop>();
        services.AddSingleton<IConnectionRepository>(_ => new ConnectionRepository(DataPaths.DatabaseFile()));
        services.AddSingleton<IConnectionService, ConnectionService>();
        services.AddSingleton<ICardOptionsService, CardOptionsService>();
        services.AddSingleton<ICardRegistry, CardRegistry>();
        services.AddSingleton<IFlowDefinitionValidator, FlowDefinitionValidator>();
        services.AddSingleton<IUpdateService>(sp => new UpdateService(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IAppInfoService>(), UpdateService.RepositoryUrlOf(typeof(Program).Assembly)));
        services.AddSingleton<IBackupService>(sp => new BackupService(sp.GetRequiredService<IFlowService>(), sp.GetRequiredService<IConnectionService>(), sp.GetRequiredService<IDataService>(),
            sp.GetRequiredService<IAppInfoService>(), sp.GetRequiredService<IFolderOpener>(), sp.GetRequiredService<TimeProvider>(), Path.Combine(DataPaths.DataDir(), "backups")));
        services.AddSingleton<IFlowTemplateService, FlowTemplateService>();
        services.AddSingleton<IAgentAccessRepository>(_ => new AgentAccessRepository(Path.Combine(DataPaths.DataDir(), "agent-access.json")));
        services.AddSingleton<IAgentAccessService>(sp => new AgentAccessService(sp.GetRequiredService<IAgentAccessRepository>(), sp.GetRequiredService<ICardRegistry>(), apiUrl));
        services.AddSingleton<IFlowExecutor, FlowExecutor>();
        services.AddSingleton<IRunRepository, RunRepository>();
        services.AddSingleton<IRunEventBus, RunEventBus>();
        services.AddSingleton<IRunService, RunService>();
        services.AddSingleton<IChatRepository>(_ => new ChatRepository(DataPaths.DatabaseFile()));
        services.AddSingleton<IChatService, ChatService>();
        services.AddSingleton<ISchedulerService, SchedulerService>();
        using var provider = services.BuildServiceProvider();

        app.UseAgentAccess(provider.GetRequiredService<IAgentAccessService>()); // before the endpoints: it scopes requests that carry an agent token
        app.MapAppEndpoints(provider.GetRequiredService<IAppInfoService>());
        app.MapFlowEndpoints(provider.GetRequiredService<IFlowService>());
        app.MapCardEndpoints(provider.GetRequiredService<ICardRegistry>(), provider.GetRequiredService<ICardOptionsService>());
        app.MapConnectionEndpoints(provider.GetRequiredService<IConnectionService>());
        app.MapDataEndpoints(provider.GetRequiredService<IDataService>());
        app.MapRunEndpoints(provider.GetRequiredService<IRunService>(), provider.GetRequiredService<IRunEventBus>());
        app.MapAppSupportEndpoints(provider.GetRequiredService<ISettingsService>(), provider.GetRequiredService<IUpdateService>(), provider.GetRequiredService<IBackupService>(), provider.GetRequiredService<IFlowTemplateService>());
        app.MapChatEndpoints(provider.GetRequiredService<IChatService>(), provider.GetRequiredService<ISchedulerService>());
        app.MapAgentEndpoints(provider.GetRequiredService<IAgentAccessService>());

#if DEBUG
        var appUrl = "http://localhost:5173"; // Vite dev server (hot reload)
#else
        // The ?v= cache-buster: the WebView HTTP cache survives restarts and would serve a stale index.html.
        var appUrl = $"{baseUrl}/index.html?v={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
#endif

        var window = new PhotinoWindow()
            .SetTitle("Tammoa")
            .SetIconFile(Path.Combine(AppContext.BaseDirectory, "AppIcon", "app.ico"))
            .SetSize(new System.Drawing.Size(1280, 800))
            .Center()
            .SetResizable(true);

        app.RunAsync();
        var scheduler = provider.GetRequiredService<ISchedulerService>();
        scheduler.Start(); // schedule triggers run while the window is open
        window.Load(appUrl);
        window.WaitForClose();
        scheduler.Stop();
#if DEBUG
        try { File.Delete(PortFinder.PortFile()); } catch (IOException) { /* best effort: a stale file only points at a closed port */ }
#endif
    }
}
