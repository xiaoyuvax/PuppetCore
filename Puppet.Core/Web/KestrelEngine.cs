using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Wima.Log;

namespace Puppet.Core.Web
{
    /// <summary>
    /// Puppet 内建 HTTP 引擎（Kestrel 轻量宿主）。
    /// </summary>
    public sealed class NanoKestrel : IHttpEngine
    {
        private IServiceProvider _serviceProvider;
        private readonly KestrelWebApp _application;

        public NanoKestrel(IPEndPoint endPoint, PuppetHttpServer host, string contentRoot = "/wwwroot", X509Certificate2 certificate = null)
        {
            EndPoint = endPoint;
            _serverCertificate = certificate;

            var services = new ServiceCollection();
            services.AddLogging(b => b.AddWimaLogger());
            services.AddKestrel(host.InstanceName, contentRoot);
            services.Configure<KestrelServerOptions>(options =>
            {
                options.AllowSynchronousIO = true;
                options.ApplicationServices ??= _serviceProvider;
                options.Listen(endPoint, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http1AndHttp2AndHttp3;
                    if (_serverCertificate != null) listenOptions.UseHttps(_serverCertificate);
                });
            });

            services.AddSingleton<IConnectionListenerFactory, SocketTransportFactory>();
            services.AddSingleton<IHostApplicationLifetime, ApplicationLifetime>();
            services.AddTransient<IHttpContextFactory, DefaultHttpContextFactory>();
            services.AddSingleton<DiagnosticSource>(new DiagnosticListener(nameof(NanoKestrel)));

            _serviceProvider = services.BuildServiceProvider();
            Server = _serviceProvider.GetRequiredService<IServer>();
            _application = new KestrelWebApp(host, _serviceProvider.GetRequiredService<IHttpContextFactory>());
        }

        public IPEndPoint EndPoint { get; set; }

        public IServer Server { get; set; }

        public HttpEngineState State { get; set; } = HttpEngineState.Stopped;

        public bool UseSSL => _serverCertificate != null;

        private X509Certificate2 _serverCertificate { get; set; }

        public void Dispose()
        {
            try
            {
                Server?.Dispose();
                Server = null;
                _serverCertificate = null;
                EndPoint = null;
                (_serviceProvider as IDisposable)?.Dispose();
                _serviceProvider = null;
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
            GC.SuppressFinalize(this);
        }

        public void Start() => StartAsync().GetAwaiter().GetResult();

        public async Task StartAsync()
        {
            State = HttpEngineState.Starting;
            if (Server == null) return;
            await Server.StartAsync(_application, default).ConfigureAwait(false);
            State = HttpEngineState.Started;
        }

        public void Stop() => StopAsync().GetAwaiter().GetResult();

        public async Task StopAsync()
        {
            State = HttpEngineState.Stopping;
            if (Server != null) await Server.StopAsync(new CancellationToken()).ConfigureAwait(false);
            State = HttpEngineState.Stopped;
        }
    }

    /// <summary>Kestrel 与 Puppet 请求模型的适配：HttpContext → WebRequest → ProcessWebRequest → HttpContext。</summary>
    public sealed class KestrelWebApp : IHttpApplication<HttpContext>
    {
        private readonly PuppetHttpServer _host;
        private readonly IHttpContextFactory _httpContextFactory;

        public KestrelWebApp(PuppetHttpServer host, IHttpContextFactory httpContextFactory)
        {
            _host = host;
            _httpContextFactory = httpContextFactory;
        }

        public HttpContext CreateContext(IFeatureCollection contextFeatures) => _httpContextFactory.Create(contextFeatures);

        public void DisposeContext(HttpContext context, Exception exception) => _httpContextFactory.Dispose(context);

        public async Task ProcessRequestAsync(HttpContext context)
        {
            NameValueCollection Dict2NVCollection(IHeaderDictionary dict)
            {
                var nv = new NameValueCollection();
                foreach (var kv in dict) nv.Add(kv.Key, kv.Value);
                return nv;
            }

            NameValueCollection Query2NVCollection(HttpRequest request)
            {
                var nv = new NameValueCollection();
                if (request.Query?.Count > 0) foreach (var kv in request.Query) nv.Add(kv.Key, kv.Value);
                if (request.HasFormContentType && request.Form?.Count > 0) foreach (var kv in request.Form) nv.Add(kv.Key, kv.Value);
                return nv;
            }

            var req = new WebRequest
            {
                IsHttps = context.Request.IsHttps,
                Headers = Dict2NVCollection(context.Request.Headers),
                InputStream = context.Request.Body,
                Method = context.Request.Method,
                ContentLength = context.Request.ContentLength,
                Path = context.Request.Path.Value,
                Queries = Query2NVCollection(context.Request),
                Files = context.Request.HasFormContentType
                    ? context.Request.Form?.Files?.OfType<IFormFile>()
                        .Select(i => new WebFile((int)i.Length, i.ContentType, i.FileName, i.OpenReadStream())).ToList()
                    : null,
                RemoteEndPoint = context.Connection.RemoteIpAddress != null
                    ? $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}"
                    : null,
                Response = new WebResponse()
            };
            req.Response.AcceptEncoding = req.Headers?[PuppetHttpServer.HTTP_ACCEPT_ENCODING];

            WebResponse webResponse = _host.ProcessWebRequest(req).ConcludeStatusCode();

            if (webResponse.Headers?.Count > 0)
                foreach (var k in webResponse.Headers.AllKeys) context.Response.Headers.TryAdd(k, webResponse.Headers[k]);

            context.Response.StatusCode = webResponse.StatusCode;
            if (webResponse.Buffer != null) await context.Response.Body.WriteAsync(webResponse.Buffer);

            _host.UpdateActiveTime();
        }
    }

    internal static class KestrelHelper
    {
        public static IServiceCollection AddKestrel(this IServiceCollection serviceCollection, string applicationName, string contentRoot)
        {
            serviceCollection.AddSingleton<IHostEnvironment>(new MyHostEnvironment
            {
                ApplicationName = applicationName,
                ContentRootPath = contentRoot
            });

            serviceCollection.AddSingleton<IMeterFactory, MyMeterFactory>();

            var builder = new MyBuilder(serviceCollection);
            builder.UseKestrel();
            return serviceCollection;
        }

        private sealed class MyMeterFactory : IMeterFactory
        {
            public Meter Create(MeterOptions options) => new(options);

            public void Dispose()
            {
            }
        }

        private sealed class MyHostEnvironment : IHostEnvironment
        {
            public string EnvironmentName
            {
                get => throw new NotSupportedException("此实现不支持 EnvironmentName 属性");
                set => throw new NotSupportedException("此实现不支持 EnvironmentName 属性");
            }

            public string ApplicationName { get; set; }

            public string ContentRootPath { get; set; }

            public IFileProvider ContentRootFileProvider
            {
                get => throw new NotSupportedException("此实现不支持 ContentRootFileProvider 属性");
                set => throw new NotSupportedException("此实现不支持 ContentRootFileProvider 属性");
            }
        }

        private sealed class MyBuilder(IServiceCollection serviceCollection) : IWebHostBuilder
        {
            private readonly IServiceCollection _serviceCollection = serviceCollection;

            IWebHostBuilder IWebHostBuilder.ConfigureServices(Action<IServiceCollection> configureServices)
            {
                configureServices(_serviceCollection);
                return this;
            }

            IWebHost IWebHostBuilder.Build() => throw new NotSupportedException("此实现不支持 Build 方法，Kestrel 通过依赖注入配置");

            IWebHostBuilder IWebHostBuilder.ConfigureAppConfiguration(Action<WebHostBuilderContext, IConfigurationBuilder> configureDelegate)
                => throw new NotSupportedException("此实现不支持 ConfigureAppConfiguration 方法");

            IWebHostBuilder IWebHostBuilder.ConfigureServices(Action<WebHostBuilderContext, IServiceCollection> configureServices)
                => throw new NotSupportedException("此实现不支持带上下文的 ConfigureServices 方法");

            string IWebHostBuilder.GetSetting(string key) => throw new NotSupportedException("此实现不支持 GetSetting 方法");

            IWebHostBuilder IWebHostBuilder.UseSetting(string key, string value) => throw new NotSupportedException("此实现不支持 UseSetting 方法");
        }
    }
}
