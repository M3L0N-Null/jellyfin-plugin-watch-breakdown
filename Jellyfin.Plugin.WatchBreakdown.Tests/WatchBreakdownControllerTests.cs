using System.Reflection;
using Jellyfin.Plugin.WatchBreakdown.Api;
using Jellyfin.Plugin.WatchBreakdown.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.WatchBreakdown.Tests;

public class WatchBreakdownControllerTests
{
    [Fact]
    public void AllApiEndpointsRequireAdministratorElevationPolicy()
    {
        var controllerType = typeof(WatchBreakdownController);
        var apiMethods = new[]
        {
            nameof(WatchBreakdownController.GetOverview),
            nameof(WatchBreakdownController.GetItemBreakdown),
            nameof(WatchBreakdownController.GetUserDetail),
            nameof(WatchBreakdownController.GetSettings),
            nameof(WatchBreakdownController.UpdateSettings)
        };

        foreach (var methodName in apiMethods)
        {
            var method = controllerType.GetMethod(methodName);
            Assert.NotNull(method);
            var auth = method!.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(auth);
            Assert.Equal("RequiresElevation", auth!.Policy);
        }

        var clientScriptMethod = controllerType.GetMethod(nameof(WatchBreakdownController.GetClientScript));
        Assert.NotNull(clientScriptMethod);
        Assert.NotNull(clientScriptMethod!.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public void GetClientScript_ReturnsEmbeddedJavaScriptWithConfigHeader()
    {
        var controller = new WatchBreakdownController(Mock.Of<IWatchBreakdownService>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

        var result = controller.GetClientScript();
        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal("application/javascript; charset=utf-8", content.ContentType);
        Assert.NotNull(content.Content);
        Assert.Contains("window.__jfWatchBreakdownConfig =", content.Content);
        Assert.Contains("jf-watch-breakdown-menu-item", content.Content);
        Assert.Contains("IsAdministrator", content.Content);
    }

    [Fact]
    public void EmbeddedWebResourcesExistInPluginAssembly()
    {
        var pluginAssembly = typeof(Plugin).Assembly;
        var resources = pluginAssembly.GetManifestResourceNames();

        Assert.Contains("Jellyfin.Plugin.WatchBreakdown.Web.watchBreakdown.html", resources);
        Assert.Contains("Jellyfin.Plugin.WatchBreakdown.Web.client.js", resources);
    }
}
