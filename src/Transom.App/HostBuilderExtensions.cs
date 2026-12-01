using System.Reflection;

using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Transom.App.Services;
using Transom.App.ViewModels;
using Transom.Core.Credentials;
using Transom.Core.Http;
using Transom.Core.Media;
using Transom.Core.MicroBlog;
using Transom.Core.Providers;
using Transom.Core.Providers.MicroBlog;

using Windows.Storage;

namespace Transom.App;

internal static class HostBuilderExtensions
{
    private static string UserAgent =>
        $"Transom/{Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "0.1"} (+https://github.com/amatern/transom-microblog)";

    public static IHostBuilder ConfigureTransomServices(this IHostBuilder builder)
    {
        return builder.ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddTransient<RedactingLoggingHandler>();

            services.AddHttpClient<MicropubClient>(client =>
            {
                client.BaseAddress = new Uri("https://micro.blog");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            }).AddHttpMessageHandler<RedactingLoggingHandler>();

            services.AddHttpClient<AccountClient>(client =>
            {
                client.BaseAddress = new Uri("https://micro.blog");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            }).AddHttpMessageHandler<RedactingLoggingHandler>();

            services.AddHttpClient<TimelineClient>(client =>
            {
                client.BaseAddress = new Uri("https://micro.blog");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            }).AddHttpMessageHandler<RedactingLoggingHandler>();

            services.AddSingleton(TimeProvider.System);

            // No Authorization header: image hosts never see the Micro.blog token.
            services.AddHttpClient(DiskImageCache.HttpClientName, client =>
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                client.Timeout = TimeSpan.FromSeconds(30);
            }).AddHttpMessageHandler<RedactingLoggingHandler>();

            services.AddSingleton<IImageCache>(sp => new DiskImageCache(
                sp.GetRequiredService<IHttpClientFactory>(),
                Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "images"),
                sp.GetRequiredService<ILogger<DiskImageCache>>(),
                sp.GetRequiredService<TimeProvider>()));

            services.AddSingleton<ICredentialStore, PasswordVaultCredentialStore>();
            services.AddSingleton<IComposerSettings, LocalSettingsComposerSettings>();
            services.AddSingleton<IImageProcessor, WicImageProcessor>();
            services.AddSingleton<AccountStateService>();
            services.AddTransient<IBlogProvider>(sp => new MicroBlogProvider(
                sp.GetRequiredService<MicropubClient>(),
                sp.GetRequiredService<ICredentialStore>(),
                CredentialAccounts.Default));
            services.AddTransient<ITimelineProvider>(sp => new MicroBlogTimelineProvider(
                sp.GetRequiredService<TimelineClient>(),
                sp.GetRequiredService<ICredentialStore>(),
                CredentialAccounts.Default));

            services.AddSingleton<ILinkOpener, LauncherLinkOpener>();
            services.AddSingleton<IClipboardService, ClipboardService>();
            services.AddTransient<TimelineViewModel>();
            services.AddTransient<ComposerViewModel>();
            services.AddTransient<SettingsViewModel>();
        });
    }
}