using System.Collections.Specialized;
using System.IO.Compression;
using System.Net;

namespace Puppet.Core.Web
{
    /// <summary>路径分段：保留原文（大小写敏感）并提供小写分段视图。</summary>
    public struct WebApiPath
    {
        private readonly string _path;
        private readonly string[] _chunks;

        public WebApiPath(string path)
        {
            _path = path;
            _chunks = path.ToLowerInvariant().Split('/', StringSplitOptions.None);
        }

        public string Path => _path;

        public string[] Chunks => _chunks;

        public readonly string this[int index] => _chunks[index];

        public readonly bool Match(int level, params string[] names) =>
            names.Contains(_chunks[level], StringComparer.InvariantCultureIgnoreCase);
    }

    /// <summary>
    /// Puppet HTTP 请求模型：内建 Kestrel 引擎与 Hub 进程内调用构造同一类型，
    /// 处理器只面向上层语义，不依赖外部 Web 库。
    /// </summary>
    public class WebRequest
    {
        public long? ContentLength { get; set; }

        public List<WebFile> Files { get; set; } = new();

        public NameValueCollection Headers { get; set; } = new();

        public Stream InputStream { get; set; }

        public bool IsHttps { get; set; }

        public string Method { get; set; }

        public NameValueCollection Queries { get; set; } = new();

        public WebResponse Response { get; set; }

        /// <summary>客户端远程端点（IP:Port），由底层引擎填充。</summary>
        public string RemoteEndPoint { get; set; }

        /// <summary>原始大小写路径：B 面 action/state 名需逐字一致。</summary>
        public string PathCaseSensitive => PathChunks.Path;

        private string _loweredPath;

        /// <summary>小写路径（大小写不敏感）；大小写敏感场景用 <see cref="PathCaseSensitive"/>。</summary>
        public string Path
        {
            get => _loweredPath ??= PathChunks.Path.ToLowerInvariant();
            set
            {
                PathChunks = new WebApiPath(value);
                _loweredPath = null;
            }
        }

        public WebApiPath PathChunks { get; private set; } = new WebApiPath("/");
    }

    /// <summary>上传文件（表单文件流）。</summary>
    public class WebFile
    {
        public WebFile(int contentLength, string contentType, string fileName, Stream inputStream)
        {
            FileName = fileName ?? throw new ArgumentNullException(nameof(fileName));
            InputStream = inputStream ?? throw new ArgumentNullException(nameof(inputStream));
            ContentLength = contentLength;
            ContentType = contentType;
        }

        public int ContentLength { get; }

        public string ContentType { get; }

        public string FileName { get; }

        public Stream InputStream { get; }
    }

    /// <summary>监听引擎生命周期状态。</summary>
    public enum HttpEngineState
    {
        None,
        Stopped,
        Stopping,
        Starting,
        Started
    }

    /// <summary>HTTP 监听引擎抽象。</summary>
    public interface IHttpEngine : IDisposable
    {
        IPEndPoint EndPoint { get; set; }

        bool UseSSL { get; }

        HttpEngineState State { get; set; }

        void Start();

        void Stop();
    }

    /// <summary>GZip 压缩/解压辅助。</summary>
    public static class GzipHelper
    {
        public static byte[] Compress(byte[] raw)
        {
            using var memory = new MemoryStream();
            using (var gzip = new GZipStream(memory, CompressionLevel.Optimal))
            {
                gzip.Write(raw, 0, raw.Length);
            }
            return memory.ToArray();
        }

        public static byte[] Decompress(byte[] gzip)
        {
            using var stream = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
}
