using FastGithub.Configuration;
using FastGithub.DomainResolve;
using FastGithub.FlowAnalyze;
using FastGithub.HttpServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;

namespace FastGithub
{
    /// <summary>
    /// 启动项
    /// </summary>
    static class Startup
    {
        private const string FASTGITHUB = "FastGithub";
        // 刷新预算：UI侧HttpClient超时为120秒，这里给足测速余量，避免48个域名在预算处被截断成"部分完成"
        private static readonly TimeSpan refreshTimeout = TimeSpan.FromSeconds(95d);
        private static readonly JsonSerializerOptions jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>
        /// 配置通用主机
        /// </summary>
        /// <param name="builder"></param>
        public static void ConfigureHost(this WebApplicationBuilder builder)
        {
            builder.Host.UseSystemd().UseWindowsService();
            builder.Host.UseSerilog((hosting, logger) =>
            {
                var template = "{Timestamp:O} [{Level:u3}]{NewLine}{SourceContext}{NewLine}{Message:lj}{NewLine}{Exception}{NewLine}";
                logger
                    .ReadFrom.Configuration(hosting.Configuration)
                    .Enrich.FromLogContext()
                    .WriteTo.Console(outputTemplate: template)
                    .WriteTo.File(Path.Combine("logs", @"log.txt"), rollingInterval: RollingInterval.Day, outputTemplate: template);
            });
        }

        /// <summary>
        /// 配置web主机
        /// </summary>
        /// <param name="builder"></param>
        public static void ConfigureWebHost(this WebApplicationBuilder builder)
        {
            builder.WebHost.UseShutdownTimeout(TimeSpan.FromSeconds(1d));
            builder.WebHost.UseKestrel(kestrel =>
            {
                kestrel.NoLimit();
                if (OperatingSystem.IsWindows())
                {
                    if (WindowsRuntimeMode.PacFallback == true)
                    {
                        // 无管理员：不依赖WinDivert，监听本地HTTP正向代理，由PAC把GitHub域名导入
                        kestrel.ListenHttpProxy();
                        kestrel.ListenHttpReverseProxy();
                        kestrel.ListenSshReverseProxy();
                        kestrel.ListenGitReverseProxy();
                    }
                    else
                    {
                        kestrel.ListenHttpsReverseProxy();
                        kestrel.ListenHttpReverseProxy();
                        kestrel.ListenSshReverseProxy();
                        kestrel.ListenGitReverseProxy();
                    }
                }
                else
                {
                    kestrel.ListenHttpProxy();
                }
                kestrel.ListenLocalhost(GlobalListener.UiHttpPort);
            });
        }


        /// <summary>
        /// 配置配置
        /// </summary>
        /// <param name="builder"></param>
        public static void ConfigureConfiguration(this WebApplicationBuilder builder)
        {
            const string APPSETTINGS = "appsettings";
            if (Directory.Exists(APPSETTINGS) == true)
            {
                foreach (var file in Directory.GetFiles(APPSETTINGS, "appsettings.*.json"))
                {
                    var jsonFile = Path.Combine(APPSETTINGS, Path.GetFileName(file));
                    builder.Configuration.AddJsonFile(jsonFile, true, true);
                }
            }
        }


        /// <summary>
        /// 配置服务
        /// </summary>
        /// <param name="builder"></param>
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<string, DomainConfig>))]
        public static void ConfigureServices(this WebApplicationBuilder builder)
        {
            var services = builder.Services;
            var configuration = builder.Configuration;

            services.Configure<AppOptions>(configuration);
            services.Configure<FastGithubOptions>(configuration.GetSection(nameof(FastGithub)));

            services.AddConfiguration();
            services.AddDomainResolve();
            services.AddHttpClient();
            services.AddReverseProxy();
            services.AddFlowAnalyze();
            services.AddHostedService<AppHostedService>();

            if (OperatingSystem.IsWindows())
            {
                if (WindowsRuntimeMode.PacFallback == false)
                {
                    services.AddPacketIntercept();
                }
                else
                {
                    services.AddHostedService<PacFallbackHostedService>();
                }
            }
        }

        /// <summary>
        /// 配置应用
        /// </summary>
        /// <param name="app"></param>
        public static void ConfigureApp(this WebApplication app)
        {
            app.UseHttpProxyPac();
            app.UseRequestLogging();
            app.UseHttpReverseProxy();

            app.UseRouting();
            app.DisableRequestLogging();

            app.MapGet("/flowStatistics", context =>
            {
                var flowStatistics = context.RequestServices.GetRequiredService<IFlowAnalyzer>().GetFlowStatistics();
                var json = JsonSerializer.Serialize(flowStatistics, FlowStatisticsContext.Default.FlowStatistics);
                return context.Response.WriteAsync(json);
            });

            // UI探测后端内部通信端口
            app.MapGet("/ping", context => context.Response.WriteAsync(FASTGITHUB));

            // 无管理员PAC降级模式使用的代理自动配置脚本
            app.MapGet("/proxy.pac", async context =>
            {
                var fastGithubConfig = context.RequestServices.GetRequiredService<FastGithubConfig>();
                var options = context.RequestServices.GetRequiredService<IOptions<FastGithubOptions>>().Value;
                var proxyHost = new HostString("127.0.0.1", options.HttpProxyPort);
                var pac = ProxyPac.Create(fastGithubConfig, proxyHost);
                context.Response.ContentType = "application/x-ns-proxy-autoconfig; charset=utf-8";
                context.Response.Headers.CacheControl = "no-cache, no-store";
                await context.Response.WriteAsync(pac);
            });

            // 触发IP刷新：清空所有缓存，优先使用在线hosts源并重新测速
            app.MapGet("/refresh-ip", async context =>
            {
                var resolver = context.RequestServices.GetRequiredService<IDomainResolver>();
                var logger = context.RequestServices.GetRequiredService<ILogger<IDomainResolver>>();
                // 不与请求的生命周期绑定，避免UI超时或断开导致刷新半途终止
                using var timeoutTokenSource = new CancellationTokenSource(refreshTimeout);

                RefreshIpResult result;
                try
                {
                    result = await resolver.RefreshHostsAsync(timeoutTokenSource.Token);
                }
                catch (OperationCanceledException)
                {
                    // 已完成的域名已经在内部生效，这里只需要给出结构化结果，不能让UI拿到500
                    logger.LogWarning("IP刷新在预算内未完成，返回已完成的结果");
                    result = new RefreshIpResult { TimedOut = true };
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "IP刷新异常");
                    result = new RefreshIpResult { Error = ex.Message };
                }

                context.Response.ContentType = "application/json;charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(result, jsonOptions));
            });

            // 触发指定站点分组的IP刷新（github/steam）
            app.MapGet("/refresh-site/{siteGroup}", async (string siteGroup, HttpContext context) =>
            {
                if (string.IsNullOrEmpty(siteGroup) ||
                    (string.Equals(siteGroup, "github", StringComparison.OrdinalIgnoreCase) == false &&
                     string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase) == false))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsync("{\"error\":\"InvalidSiteGroup\"}");
                    return;
                }

                var resolver = context.RequestServices.GetRequiredService<IDomainResolver>();
                var logger = context.RequestServices.GetRequiredService<ILogger<IDomainResolver>>();
                using var timeoutTokenSource = new CancellationTokenSource(refreshTimeout);

                RefreshIpResult result;
                try
                {
                    result = await resolver.RefreshSiteGroupAsync(siteGroup, timeoutTokenSource.Token);
                }
                catch (OperationCanceledException)
                {
                    logger.LogWarning($"{siteGroup} 分组IP刷新在预算内未完成，返回已完成的结果");
                    result = new RefreshIpResult { TimedOut = true };
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, $"{siteGroup} 分组IP刷新异常");
                    result = new RefreshIpResult { Error = ex.Message };
                }

                context.Response.ContentType = "application/json;charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(result, jsonOptions));
            });

            // 各站点分组的加速状态
            app.MapGet("/site-status", context =>
            {
                var resolver = context.RequestServices.GetRequiredService<IDomainResolver>();
                var status = resolver.GetSiteGroupStatus();
                var json = JsonSerializer.Serialize(status, jsonOptions);
                context.Response.ContentType = "application/json;charset=utf-8";
                return context.Response.WriteAsync(json);
            });

            // 指定站点分组的每域名明细（供设置页详细状态展示）
            app.MapGet("/site-detail/{siteGroup}", (string siteGroup, HttpContext context) =>
            {
                if (string.IsNullOrEmpty(siteGroup) ||
                    (string.Equals(siteGroup, "github", StringComparison.OrdinalIgnoreCase) == false &&
                     string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase) == false))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return context.Response.WriteAsync("{\"error\":\"InvalidSiteGroup\"}");
                }

                var resolver = context.RequestServices.GetRequiredService<IDomainResolver>();
                var detail = resolver.GetSiteDetail(siteGroup);
                var json = JsonSerializer.Serialize(detail, jsonOptions);
                context.Response.ContentType = "application/json;charset=utf-8";
                return context.Response.WriteAsync(json);
            });

            // 获取站点分组开关状态
            app.MapGet("/site-groups", context =>
            {
                var config = context.RequestServices.GetRequiredService<FastGithubConfig>();
                var groups = config.GetSiteGroups();
                var json = JsonSerializer.Serialize(groups, jsonOptions);
                context.Response.ContentType = "application/json;charset=utf-8";
                return context.Response.WriteAsync(json);
            });

            // 设置站点分组开关（写入 appsettings.sitegroups.json，触发热重载）
            app.MapPost("/site-groups/{siteGroup}", async (string siteGroup, HttpContext context) =>
            {
                if (string.IsNullOrEmpty(siteGroup) ||
                    (string.Equals(siteGroup, "github", StringComparison.OrdinalIgnoreCase) == false &&
                     string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase) == false))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsync("{\"error\":\"InvalidSiteGroup\"}");
                    return;
                }

                // 读取请求体中的 enabled 字段
                string body;
                using (var reader = new StreamReader(context.Request.Body))
                {
                    body = await reader.ReadToEndAsync();
                }

                bool enabled;
                try
                {
                    var doc = JsonDocument.Parse(body);
                    enabled = doc.RootElement.TryGetProperty("enabled", out var prop) && prop.GetBoolean();
                }
                catch (JsonException)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsync("{\"error\":\"InvalidBody\"}");
                    return;
                }

                // 写入配置文件
                var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings", "appsettings.sitegroups.json");
                try
                {
                    var config = new Dictionary<string, object>
                    {
                        ["FastGithub"] = new Dictionary<string, object>
                        {
                            ["SiteGroups"] = new Dictionary<string, bool>
                            {
                                ["github"] = string.Equals(siteGroup, "github", StringComparison.OrdinalIgnoreCase) ? enabled : GetExistingGroup(configPath, "github"),
                                ["steam"] = string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase) ? enabled : GetExistingGroup(configPath, "steam"),
                            }
                        }
                    };
                    var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(configPath, json);
                }
                catch (Exception ex)
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    await context.Response.WriteAsync($"{{\"error\":\"{ex.Message}\"}}");
                    return;
                }

                context.Response.ContentType = "application/json;charset=utf-8";
                await context.Response.WriteAsync($"{{\"success\":true,\"siteGroup\":\"{siteGroup}\",\"enabled\":{enabled.ToString().ToLower()}}}");
            });
        }

        /// <summary>
        /// 从配置文件读取指定分组的当前状态（用于保留另一个分组的值）
        /// </summary>
        private static bool GetExistingGroup(string configPath, string group)
        {
            try
            {
                if (File.Exists(configPath) == false)
                {
                    return true;
                }

                var json = File.ReadAllText(configPath);
                var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("FastGithub", out var fg) &&
                    fg.TryGetProperty("SiteGroups", out var sg) &&
                    sg.TryGetProperty(group, out var val))
                {
                    return val.GetBoolean();
                }
            }
            catch (Exception)
            {
            }

            return true;
        }
    }
}
