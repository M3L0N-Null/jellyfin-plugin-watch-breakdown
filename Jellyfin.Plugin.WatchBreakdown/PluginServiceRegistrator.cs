using Jellyfin.Plugin.WatchBreakdown.Middleware;
using Jellyfin.Plugin.WatchBreakdown.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.WatchBreakdown;

/// <summary>
/// Registers Watch Breakdown services and ASP.NET Core script-injection middleware with Jellyfin DI.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<IItemAccessChecker, JellyfinItemAccessChecker>();
        serviceCollection.AddSingleton<IWatchBreakdownService, WatchBreakdownService>();
        serviceCollection.AddSingleton<IStartupFilter, ScriptInjectionStartupFilter>();
    }
}
