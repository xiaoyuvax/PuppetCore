using System.Net;
using Wima.Log;

namespace Puppet.Core.Web
{
    /// <summary>
    /// Puppet 内建 HTTP 服务器基类：管理 Kestrel 引擎生命周期，负责请求瀑布前的公共响应头与开关。
    /// 只服务 Puppet 端点，不提供静态文件。
    /// </summary>
    public abstract class PuppetHttpServer
    {
        /// <summary>请求头名：Accept-Encoding（压缩判断依据）。</summary>
        public const string HTTP_ACCEPT_ENCODING = "Accept-Encoding";

        public bool AllowCompression { get; set; }

        public bool AllowCrossDomain { get; set; }

        public bool AllowHealthCheckPing { get; set; }

        public virtual string InstanceName { get; set; }

        public virtual bool IsRunning { get; set; }

        /// <summary>Web 后台服务最后一次活动时间。</summary>
        public virtual DateTime LastWebServerActiveTime { get; protected set; } = DateTime.Now;

        public WimaLogger LogMan { get; set; }

        /// <summary>状态文字，用于界面显示服务器的一些即时状态。</summary>
        public virtual string StatusText { get; set; }

        /// <summary>内嵌 Web 服务器引擎；未启动时为 null。</summary>
        public IHttpEngine WebEngine { get; protected set; } = null;

        public PuppetHttpServer UseCompression()
        {
            AllowCompression = true;
            return this;
        }

        public PuppetHttpServer UseCrossDomain()
        {
            AllowCrossDomain = true;
            return this;
        }

        public PuppetHttpServer UseHealthCheckPing()
        {
            AllowHealthCheckPing = true;
            return this;
        }

        /// <summary>更新 Web 服务器最新活动时间。</summary>
        public virtual void UpdateActiveTime() => LastWebServerActiveTime = DateTime.Now;

        /// <summary>
        /// 请求瀑布入口：补公共响应头、压缩开关与跨域预检/健康检查。
        /// 子类重写时通常先调用 base.ProcessWebRequest(req)，再处理自己的端点。
        /// </summary>
        public virtual WebResponse ProcessWebRequest(WebRequest req)
        {
            req.Response.AddHttpBasicHeaders().AddHttpCrossDomainHeaders().AppendHttpCharSet();
            req.Response.UseCompression = AllowCompression;

            if (AllowCrossDomain && req.Method == "OPTIONS") req.Response.SetStatus204();
            else if (AllowHealthCheckPing && req.Path == "/ping") req.Response.SetStatus200();

            return req.Response;
        }

        /// <summary>
        /// 启动 Web 引擎（Kestrel）。端点无法解析或启动抛错时返回 false。
        /// </summary>
        /// <param name="listenEp">监听端点，如 "0.0.0.0:9090"。</param>
        /// <param name="reuseAddress">保留参数（Kestrel 不需要）。</param>
        public virtual bool StartWebEngine(string listenEp = "0.0.0.0:80", bool reuseAddress = false)
        {
            if (!IsRunning) return false;

            if (!EndpointBinder.TryParse(listenEp, out var address, out int port))
            {
                LogMan?.Warn($"Web服务启动失败：无法解析监听端点 {listenEp}");
                return false;
            }

            try
            {
                WebEngine = new NanoKestrel(new IPEndPoint(address, port), this);
                WebEngine.State = HttpEngineState.Starting;
                WebEngine.Start();
                StatusText = $"Web服务已启动，绑定于：{WebEngine.EndPoint}";
                LogMan?.Info(StatusText);
                WebEngine.State = HttpEngineState.Started;
                LastWebServerActiveTime = DateTime.Now;
                return true;
            }
            catch (Exception ex)
            {
                LogMan?.Error("Web服务启动错误：", ex);
                try
                {
                    if (WebEngine != null)
                    {
                        WebEngine.State = HttpEngineState.Stopped;
                        WebEngine.Dispose();
                    }
                }
                catch { /* 释放失败不掩盖原始异常 */ }
                WebEngine = null;
                return false;
            }
        }

        /// <summary>停止 Web 引擎。</summary>
        /// <returns>是否成功执行。</returns>
        protected virtual bool StopWebEngine(bool dispose = false)
        {
            if (WebEngine != null)
            {
                try
                {
                    WebEngine.State = HttpEngineState.Stopping;
                    if (dispose) WebEngine.Dispose();
                    else WebEngine.Stop();
                }
                catch (Exception ex)
                {
                    StatusText = "Web服务器服务停止错误：";
                    LogMan?.Error("Web服务器服务停止错误：", ex);
                    return false;
                }
            }

            StatusText = "Web服务已停止！";
            if (WebEngine != null) WebEngine.State = HttpEngineState.Stopped;
            return true;
        }
    }
}
