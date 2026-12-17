using System.Collections.Specialized;
using System.IO.Compression;
using System.Text;

namespace Puppet.Core.Web
{
    /// <summary>
    /// Puppet HTTP 响应模型：处理器填充 Buffer/StatusCode/Headers，由内建引擎或 Hub 收尾。
    /// </summary>
    public class WebResponse
    {
        private static readonly byte[] NotFoundHtml = Encoding.UTF8.GetBytes(
            "<html style='height:100%'><body style='margin:0;padding:0;height:100%;display:flex;justify-content:center;align-content:center'>" +
            "<center style='margin:auto'>[Page Not Found!]</center></body></html>");

        public byte[] Buffer = null;

        public NameValueCollection Headers = new();

        public bool UseCompression = false;

        /// <summary>请求的 Accept-Encoding 值，由底层引擎在处理请求前从请求头复制而来。</summary>
        public string AcceptEncoding { get; set; }

        /// <summary>处理状态：该请求是否已经生成输出内容。</summary>
        public bool HasOutput => Buffer != null;

        /// <summary>处理状态：该请求是否被设置了200或204状态码。</summary>
        public bool IsGood => StatusCode is 200 or 204;

        /// <summary>默认值保留 0：由 <see cref="ConcludeStatusCode"/> 按 Buffer 补 200/404。</summary>
        public int StatusCode { get; set; }

        public WebResponse AddHttpBasicHeaders()
        {
            Headers["Cache-Control"] = "no-cache";
            Headers.Set("Access-Control-Allow-Headers", "Content-Type,Content-Length,Authorization,Accept,X-Requested-With");
            return this;
        }

        public WebResponse AddHttpCrossDomainHeaders()
        {
            Headers.Set("Access-Control-Allow-Origin", "*");
            Headers.Set("Access-Control-Allow-Methods", "GET,POST,PUT,DELETE,OPTIONS");
            Headers.Set("Access-Control-Allow-Credentials", "true");
            Headers.Set("Access-Control-Max-Age", "3600");
            return this;
        }

        public WebResponse AppendHttpCharSet()
        {
            var ct = Headers["Content-Type"];
            if (ct?.Contains("charset=utf-8", StringComparison.OrdinalIgnoreCase) != true)
            {
                Headers.Set("Content-Type", (ct ?? "text/html") + "; charset=utf-8");
            }
            return this;
        }

        public WebResponse CompressBr()
        {
            // 默认 quality 取 4（Fastest 级）：默认 quality=11 对大响应体单次压缩要几十秒
            var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(Buffer.Length)];
            using var encoder = new BrotliEncoder(4, 22);
            var s = encoder.Compress(Buffer, compressed, out _, out int bytesWritten, true);
            if (s == System.Buffers.OperationStatus.Done)
            {
                SetBrEncoding();
                Buffer = compressed[..bytesWritten];
            }
            return this;
        }

        public WebResponse CompressGzip()
        {
            SetGzipEncoding();
            Buffer = GzipHelper.Compress(Buffer);
            return this;
        }

        public WebResponse ConcludeStatusCode()
        {
            if (StatusCode == 0)
            {
                if (Buffer == null) SetStatus404();
                else SetStatus200();
            }
            return this;
        }

        public WebResponse OutputCompressed()
        {
            if (Buffer?.Length > 0)
            {
                if (UseCompression && !string.IsNullOrEmpty(AcceptEncoding))
                {
                    var acceptEncoding = AcceptEncoding.ToLowerInvariant();
                    if (acceptEncoding.Contains("br")) CompressBr();
                    else if (acceptEncoding.Contains("gzip")) CompressGzip();
                }
                Headers.Set("Content-Length", Buffer.Length.ToString());
            }
            return this;
        }

        public WebResponse SetBrEncoding()
        {
            Headers.Set("Content-Encoding", "br");
            return this;
        }

        public WebResponse SetCachePrivate()
        {
            Headers["Cache-Control"] = "private";
            return this;
        }

        public WebResponse SetGzipEncoding()
        {
            Headers.Set("Content-Encoding", "gzip");
            return this;
        }

        public WebResponse SetJsonContent()
        {
            Headers.Set("Content-Type", MimeJson);
            return this;
        }

        public void SetStatus200() => StatusCode = 200;

        public WebResponse SetStatus204()
        {
            StatusCode = 204;
            Buffer = null;
            return this;
        }

        public WebResponse SetStatus404()
        {
            SetTextContent();
            StatusCode = 404;
            Buffer = NotFoundHtml;
            return this;
        }

        public WebResponse SetTextContent()
        {
            Headers.Set("Content-Type", "text/html");
            return this;
        }

        /// <summary>JSON 响应的 Content-Type（charset 由 EnsureUtf8JsonContentType 补）。</summary>
        public const string MimeJson = "application/json";
    }
}
