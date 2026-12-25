using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VideoBatchMerger.Downloader;

/// <summary>
/// 核心下载引擎：负责组件探查、平台与元数据智能解析、yt-dlp 驱动与 Google Drive 双模直链加速
/// </summary>
public sealed class DownloadEngine
{
	private static readonly Regex GoogleDriveIdRegex = new Regex(@"(?:/file/d/|id=)([a-zA-Z0-9_-]{20,})", RegexOptions.Compiled);
	private static readonly Regex YtDlpProgressRegex = new Regex(@"\[download\]\s+(\d+(?:\.\d+)?)%\s+of\s+~?([^\s]+)\s+at\s+([^\s]+)\s+ETA\s+([^\s]+)", RegexOptions.Compiled);
	private static readonly Regex YtDlp100ProgressRegex = new Regex(@"\[download\]\s+100%\s+of\s+~?([^\s]+)", RegexOptions.Compiled);
	private static readonly Regex YtDlpDestinationRegex = new Regex(@"\[(?:download|Merger)\]\s+(?:Destination:\s+|Merging formats into\s+""?)(.+?)""?$", RegexOptions.Compiled);
	private static readonly Regex YtDlpAlreadyDownloadedRegex = new Regex(@"\[download\]\s+(.+?)\s+has already been downloaded", RegexOptions.Compiled);
	private static readonly HashSet<string> NonVideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".svg", ".ico", ".tif", ".tiff", ".heic", ".avif",
		".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma",
		".pdf", ".zip", ".rar", ".7z", ".txt", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx"
	};

	public static string FindYtDlpPath()
	{
		string appDir = AppDomain.CurrentDomain.BaseDirectory;
		string p1 = Path.Combine(appDir, "yt-dlp.exe");
		if (File.Exists(p1)) return p1;

		string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string p3 = Path.Combine(localApp, @"Microsoft\WinGet\Packages\yt-dlp.yt-dlp_Microsoft.Winget.Source_8wekyb3d8bbwe\yt-dlp.exe");
		if (File.Exists(p3)) return p3;

		string p4 = Path.Combine(localApp, @"Microsoft\WinGet\Links\yt-dlp.exe");
		if (File.Exists(p4)) return p4;

		// Check PATH
		string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
		foreach (string dir in envPath.Split(Path.PathSeparator))
		{
			try
			{
				string candidate = Path.Combine(dir.Trim(), "yt-dlp.exe");
				if (File.Exists(candidate)) return candidate;
			}
			catch { }
		}

		return string.Empty;
	}

	public static string FindFFmpegPath()
	{
		string appDir = AppDomain.CurrentDomain.BaseDirectory;
		string p1 = Path.Combine(appDir, "ffmpeg.exe");
		if (File.Exists(p1)) return p1;

		string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string p3 = Path.Combine(localApp, @"Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\ffmpeg-9.0.1-full_build\bin\ffmpeg.exe");
		if (File.Exists(p3)) return p3;

		string p4 = Path.Combine(localApp, @"Microsoft\WinGet\Packages\yt-dlp.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\ffmpeg.exe");
		if (File.Exists(p4)) return p4;

		string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
		foreach (string dir in envPath.Split(Path.PathSeparator))
		{
			try
			{
				string candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
				if (File.Exists(candidate)) return candidate;
			}
			catch { }
		}

		return string.Empty;
	}

	public static string FindFFprobePath()
	{
		string appDir = AppDomain.CurrentDomain.BaseDirectory;
		string p1 = Path.Combine(appDir, "ffprobe.exe");
		if (File.Exists(p1)) return p1;

		string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string p3 = Path.Combine(localApp, @"Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\ffmpeg-9.0.1-full_build\bin\ffprobe.exe");
		if (File.Exists(p3)) return p3;

		string p4 = Path.Combine(localApp, @"Microsoft\WinGet\Packages\yt-dlp.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\ffprobe.exe");
		if (File.Exists(p4)) return p4;

		string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
		foreach (string dir in envPath.Split(Path.PathSeparator))
		{
			try
			{
				string candidate = Path.Combine(dir.Trim(), "ffprobe.exe");
				if (File.Exists(candidate)) return candidate;
			}
			catch { }
		}

		// 若未单独安装 ffprobe.exe，自动回退使用已就绪的内置 ffmpeg.exe（软件全流程通过 ffmpeg -i 完成流探测）
		string ffmpegFallback = FindFFmpegPath();
		if (!string.IsNullOrEmpty(ffmpegFallback) && File.Exists(ffmpegFallback)) return ffmpegFallback;

		return string.Empty;
	}

	public static (string Platform, string SourceType) IdentifyPlatform(string url)
	{
		if (string.IsNullOrWhiteSpace(url)) return ("未知平台", "未知类型");
		string lower = url.ToLowerInvariant();

		if (lower.Contains("facebook.com") || lower.Contains("fb.watch") || lower.Contains("fb.com"))
		{
			if (lower.Contains("/reel/") || lower.Contains("reel_id"))
				return ("Facebook", "Reel短视频");
			return ("Facebook", "单视频");
		}
		if (lower.Contains("youtube.com") || lower.Contains("youtu.be"))
		{
			if (lower.Contains("/shorts/"))
				return ("YouTube", "Shorts短视频");
			if (lower.Contains("list="))
				return ("YouTube", "播放列表");
			return ("YouTube", "单视频");
		}
		if (lower.Contains("tiktok.com"))
		{
			return ("TikTok", "短视频");
		}
		if (lower.Contains("drive.google.com"))
		{
			return ("Google Drive", "云端文件");
		}
		if (lower.Contains("instagram.com") || lower.Contains("instagr.am"))
		{
			if (lower.Contains("/reel/")) return ("Instagram", "Reel短视频");
			return ("Instagram", "帖子视频");
		}
		if (lower.Contains("twitter.com") || lower.Contains("x.com"))
		{
			return ("X (Twitter)", "推文视频");
		}
		if (lower.Contains("bilibili.com"))
		{
			return ("Bilibili", "视频");
		}
		if (lower.Contains("muse.ai"))
		{
			return ("Muse AI", "直链视频");
		}
		if (IsDirectMediaUrl(url))
		{
			return ("直链媒体", "直链视频");
		}

		return ("通用流媒体", "网络视频");
	}

	private static readonly HashSet<string> DirectMediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".mp4", ".mov", ".mkv", ".webm", ".m4v", ".avi", ".ts", ".flv", ".mpg", ".mpeg",
		".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus",
		".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
	};

	/// <summary>
	/// 判断是否为可直接通过原生 HTTP(S) 拉取的媒体直链（如 muse.ai/files/.../*.mp4、S3/R2/OSS/CDN 直链等），
	/// 绕过 yt-dlp 对 HTTP 103 Early Hints 等响应头不兼容导致的报错，同时速度更快。
	/// </summary>
	public static bool IsDirectMediaUrl(string url)
	{
		if (string.IsNullOrWhiteSpace(url)) return false;
		if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri)) return false;
		if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
		    !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
			return false;

		string host = (uri.Host ?? string.Empty).ToLowerInvariant();
		if (host.Contains("youtube.com") || host.Contains("youtu.be") ||
		    host.Contains("tiktok.com") || host.Contains("facebook.com") ||
		    host.Contains("fb.watch") || host.Contains("fb.com") ||
		    host.Contains("instagram.com") || host.Contains("instagr.am") ||
		    host.Contains("bilibili.com") || host.Contains("twitter.com") ||
		    host == "x.com" || host.EndsWith(".x.com") ||
		    host.Contains("drive.google.com") || host.Contains("docs.google.com"))
			return false;

		string path = uri.AbsolutePath ?? string.Empty;
		if ((host == "muse.ai" || host.EndsWith(".muse.ai")) &&
		    path.IndexOf("/files/", StringComparison.OrdinalIgnoreCase) >= 0)
			return true;

		string ext = Path.GetExtension(path);
		return !string.IsNullOrEmpty(ext) && DirectMediaExtensions.Contains(ext);
	}

	private static string ComputeShortUrlHash(string url)
	{
		using var sha = SHA256.Create();
		byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes((url ?? string.Empty).Trim()));
		var sb = new StringBuilder(8);
		for (int i = 0; i < 4; i++) sb.Append(hash[i].ToString("x2"));
		return sb.ToString();
	}

	private static bool IsPrivateOrLoopbackHost(string host)
	{
		if (string.IsNullOrWhiteSpace(host)) return true;
		string h = host.Trim().Trim('[', ']').ToLowerInvariant();
		if (h == "localhost" || h.EndsWith(".localhost") || h.EndsWith(".local") || h.EndsWith(".internal"))
			return true;

		if (IPAddress.TryParse(h, out IPAddress ip))
		{
			if (IPAddress.IsLoopback(ip)) return true;
			byte[] b = ip.GetAddressBytes();
			if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && b.Length == 4)
			{
				if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
				if (b[0] == 169 && b[1] == 254) return true; // link-local / cloud metadata
				if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
				if (b[0] == 192 && b[1] == 168) return true;
				if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // CGNAT
			}
			else if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
			{
				if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
				if (b.Length >= 1 && (b[0] & 0xFE) == 0xFC) return true; // fc00::/7 ULA
				if (ip.IsIPv4MappedToIPv6) return IsPrivateOrLoopbackHost(ip.MapToIPv4().ToString());
			}
		}
		return false;
	}

	internal static Uri ValidateSafeExternalHttpUrl(string rawUrl)
	{
		if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri uri))
			throw new InvalidOperationException("直链地址格式无效。");
		if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
			throw new InvalidOperationException("仅允许 HTTP / HTTPS 协议直链。");
		if (IsPrivateOrLoopbackHost(uri.Host))
			throw new InvalidOperationException("安全拦截：拒绝访问本机或内网保留地址。");
		return uri;
	}

	private static HttpClient CreateDirectHttpClient(string proxyUrl, TimeSpan timeout)
	{
		var handler = new HttpClientHandler
		{
			AllowAutoRedirect = false,
			AutomaticDecompression = DecompressionMethods.None
		};
		if (!string.IsNullOrWhiteSpace(proxyUrl))
		{
			handler.Proxy = new WebProxy(proxyUrl.Trim());
			handler.UseProxy = true;
		}
		else
		{
			handler.UseProxy = true;
			handler.Proxy = WebRequest.GetSystemWebProxy();
		}

		var client = new HttpClient(handler) { Timeout = timeout };
		client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
		client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
		return client;
	}

	private static async Task<HttpResponseMessage> SendSafeDirectAsync(
		HttpClient client,
		HttpMethod method,
		string rawUrl,
		CancellationToken ct)
	{
		Uri current = ValidateSafeExternalHttpUrl(rawUrl);
		bool startedHttps = current.Scheme == Uri.UriSchemeHttps;
		for (int hop = 0; hop <= 8; hop++)
		{
			using var req = new HttpRequestMessage(method, current);
			var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
			int code = (int)resp.StatusCode;
			if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
			{
				Uri loc = resp.Headers.Location;
				resp.Dispose();
				if (loc == null || hop == 8)
					throw new InvalidOperationException("直链重定向次数过多或目标无效。");
				Uri next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
				if (startedHttps && next.Scheme != Uri.UriSchemeHttps)
					throw new InvalidOperationException("安全拦截：拒绝 HTTPS 降级重定向至明文 HTTP。");
				current = ValidateSafeExternalHttpUrl(next.AbsoluteUri);
				continue;
			}
			return resp;
		}
		throw new InvalidOperationException("直链重定向异常。");
	}

	/// <summary>
	/// 通用原生 HTTP(S) 直链媒体下载器（支持自动重试、30 秒停滞看门狗、原子 .part 落盘与 HTML 假文件拦截）。
	/// 返回 true 表示成功下载到真实媒体文件；返回 false 表示服务端返回的是网页而非媒体流（可回退 yt-dlp）；
	/// 若服务端明确返回 401/403/404 或重试仍网络异常则抛出中文诊断异常。
	/// </summary>
	public static async Task<bool> TryDownloadDirectHttpFileAsync(
		string url,
		string destFilePath,
		string proxyUrl,
		Action<int, double> progressCallback,
		Action<string> logCallback,
		CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(destFilePath))
			return false;

		string dir = Path.GetDirectoryName(destFilePath);
		if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

		Exception lastErr = null;
		for (int attempt = 1; attempt <= 3; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			string tempPart = destFilePath + ".part";
			try
			{
				using var client = CreateDirectHttpClient(proxyUrl, TimeSpan.FromMinutes(30));
				using var resp = await SendSafeDirectAsync(client, HttpMethod.Get, url.Trim(), ct).ConfigureAwait(false);

				if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
				{
					throw new InvalidOperationException($"直链访问被拒绝 (HTTP {(int)resp.StatusCode})，该链接可能已失效或需要登录权限。");
				}
				if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone)
				{
					throw new InvalidOperationException($"直链文件不存在或已过期 (HTTP {(int)resp.StatusCode})。");
				}
				if (!resp.IsSuccessStatusCode)
				{
					throw new InvalidOperationException($"直链服务器返回错误状态 (HTTP {(int)resp.StatusCode})。");
				}

				string mediaType = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
				if (mediaType.Contains("text/html") || mediaType.Contains("application/xhtml") || mediaType.Contains("text/plain") || mediaType.Contains("application/json"))
				{
					// 返回的是网页/文本而非直链媒体，交由调用方回退 yt-dlp
					return false;
				}

				long? totalBytes = resp.Content.Headers.ContentLength;
				long downloadedBytes = 0;
				var sw = Stopwatch.StartNew();
				long lastBytes = 0;
				long lastMs = 0;

				using (var inputStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
				using (var outputStream = new FileStream(tempPart, FileMode.Create, FileAccess.Write, FileShare.Read))
				{
					byte[] buffer = new byte[64 * 1024];
					bool checkedHeader = false;
					while (true)
					{
						ct.ThrowIfCancellationRequested();
						var readTask = inputStream.ReadAsync(buffer, 0, buffer.Length, ct);
						var timeoutTask = Task.Delay(30000, ct);
						var finished = await Task.WhenAny(readTask, timeoutTask).ConfigureAwait(false);
						if (finished != readTask)
						{
							try { resp.Dispose(); } catch { }
							throw new TimeoutException("直链下载超过 30 秒无数据响应（已自动重置并重试）。");
						}

						int read = await readTask.ConfigureAwait(false);
						if (read <= 0) break;

						if (!checkedHeader)
						{
							checkedHeader = true;
							string headAscii = Encoding.ASCII.GetString(buffer, 0, Math.Min(read, 128)).TrimStart();
							if (headAscii.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
							    headAscii.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
							{
								return false;
							}
						}

						await outputStream.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
						downloadedBytes += read;

						if (progressCallback != null && sw.ElapsedMilliseconds - lastMs >= 350)
						{
							double mbPerSec = (downloadedBytes - lastBytes) / Math.Max(1.0, sw.ElapsedMilliseconds - lastMs) * 1000.0 / (1024.0 * 1024.0);
							int pct = (totalBytes.HasValue && totalBytes.Value > 0)
								? (int)Math.Min(100, downloadedBytes * 100 / totalBytes.Value)
								: -1;
							progressCallback(pct, mbPerSec);
							lastBytes = downloadedBytes;
							lastMs = sw.ElapsedMilliseconds;
						}
					}
				}

				if (!File.Exists(tempPart) || new FileInfo(tempPart).Length < 512)
				{
					try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
					throw new InvalidOperationException("直链下载到的文件过小或为空。");
				}

				if (File.Exists(destFilePath)) { try { File.Delete(destFilePath); } catch { } }
				File.Move(tempPart, destFilePath);
				logCallback?.Invoke($"[直链下载] 完成: {Path.GetFileName(destFilePath)} ({downloadedBytes / (1024.0 * 1024.0):F2} MB)");
				return true;
			}
			catch (OperationCanceledException)
			{
				try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
				throw;
			}
			catch (InvalidOperationException ex) when (ex.Message.Contains("HTTP 401") || ex.Message.Contains("HTTP 403") || ex.Message.Contains("HTTP 404") || ex.Message.Contains("HTTP 410"))
			{
				try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
				throw;
			}
			catch (Exception ex)
			{
				lastErr = ex;
				try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
				if (attempt < 3)
				{
					logCallback?.Invoke($"[直链重试 {attempt}/3] {ex.Message}");
					await Task.Delay(1500 * attempt, ct).ConfigureAwait(false);
				}
			}
		}

		throw lastErr ?? new InvalidOperationException("直链媒体下载失败（重试 3 次仍未成功）。");
	}

	/// <summary>
	/// 仅快速解析元数据（标题、时长等），不执行视频下载
	/// </summary>
	public static async Task<bool> ParseMetadataAsync(
		DownloadItem item,
		string ytDlpPath,
		string proxyUrl,
		Action<string> logCallback,
		CancellationToken ct)
	{
		if (item == null || string.IsNullOrWhiteSpace(item.Url)) return false;

		// 针对 Google Drive 特殊处理：若 yt-dlp 就绪，优先查询真实标题与时长
		if (item.Platform == "Google Drive")
		{
			var match = GoogleDriveIdRegex.Match(item.Url);
			if (match.Success)
			{
				string fileId = match.Groups[1].Value;
				item.Title = $"Google_Drive_{fileId}";
				item.DurationStr = "云端网盘";
				item.Status = "已识别";
				if (string.IsNullOrEmpty(ytDlpPath) || !File.Exists(ytDlpPath))
				{
					logCallback?.Invoke($"[解析] 识别 Google Drive 文件 ID: {fileId}");
					return true;
				}
				// 若 yt-dlp 可用，继续向下执行获取网盘文件的真实完整文件名
			}
		}

		// 针对直链媒体文件（如 muse.ai/files/.../*.mp4、CDN 直链）走轻量 HTTP 头探测，避开 yt-dlp 的 HTTP 103 异常
		if (IsDirectMediaUrl(item.Url))
		{
			try
			{
				item.Status = "解析中...";
				string fallbackName = "direct_media";
				if (Uri.TryCreate(item.Url.Trim(), UriKind.Absolute, out Uri parsedUri))
				{
					string seg = Uri.UnescapeDataString(Path.GetFileName(parsedUri.AbsolutePath) ?? string.Empty);
					if (!string.IsNullOrWhiteSpace(seg)) fallbackName = Path.GetFileNameWithoutExtension(seg);
				}
				item.Title = fallbackName;
				item.DurationStr = "直链媒体";

				using var client = CreateDirectHttpClient(proxyUrl, TimeSpan.FromSeconds(15));
				using var resp = await SendSafeDirectAsync(client, HttpMethod.Head, item.Url.Trim(), ct).ConfigureAwait(false);
				if (resp.IsSuccessStatusCode)
				{
					string hdrName = ExtractHeaderFileName(resp);
					if (!string.IsNullOrWhiteSpace(hdrName))
						item.Title = Path.GetFileNameWithoutExtension(SanitizeFileName(hdrName));
					if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > 0)
						item.FileSizeStr = $"{resp.Content.Headers.ContentLength.Value / (1024.0 * 1024.0):F2} MB";
				}
				item.Status = "就绪";
				logCallback?.Invoke($"[解析成功] 直链媒体: {item.Title}" + (string.IsNullOrEmpty(item.FileSizeStr) ? "" : $" ({item.FileSizeStr})"));
				return true;
			}
			catch (Exception ex)
			{
				item.Status = "就绪";
				logCallback?.Invoke($"[直链解析提示] 将在下载时自动获取详情：{ex.Message}");
				return true;
			}
		}

		if (string.IsNullOrEmpty(ytDlpPath) || !File.Exists(ytDlpPath))
		{
			item.Title = Path.GetFileName(item.Url);
			item.Status = "等待组件就绪";
			return false;
		}

		try
		{
			item.Status = "解析中...";
			logCallback?.Invoke($"[解析] 正在获取媒体元数据: {item.Url}");

			var psi = new ProcessStartInfo
			{
				FileName = ytDlpPath,
				Arguments = BuildYtDlpArgs(item.Url, quality: "best", outputDir: "", proxyUrl: proxyUrl, parseOnly: true),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				StandardOutputEncoding = Encoding.UTF8,
				StandardErrorEncoding = Encoding.UTF8
			};
			psi.EnvironmentVariables["PYTHONUTF8"] = "1";
			psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

			using var proc = new Process { StartInfo = psi };
			proc.Start();

			string output = await proc.StandardOutput.ReadToEndAsync();
			string error = await proc.StandardError.ReadToEndAsync();
			await Task.Run(() => proc.WaitForExit(), ct);

			if (!string.IsNullOrWhiteSpace(output))
			{
				string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
				if (lines.Length > 0)
				{
					string line = lines[0].Trim();
					string[] parts = line.Split('|');
					if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
					{
						item.Title = parts[0].Trim();
					}
					if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]))
					{
						item.DurationStr = parts[1].Trim();
					}
					if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]))
					{
						item.FileSizeStr = parts[2].Trim();
					}
				}
				item.Status = "就绪";
				logCallback?.Invoke($"[解析成功] 标题: {item.Title} | 时长: {item.DurationStr}");
				return true;
			}
			else
			{
				item.Status = "解析失败";
				logCallback?.Invoke($"[解析提示] 无法提取标题，下载时将自动识别。{error}");
				return false;
			}
		}
		catch (Exception ex)
		{
			item.Status = "解析异常";
			logCallback?.Invoke($"[解析异常] {ex.Message}");
			return false;
		}
	}

	/// <summary>
	/// 执行完整下载任务
	/// </summary>
	public static async Task<bool> DownloadAsync(
		DownloadItem item,
		string ytDlpPath,
		string ffmpegPath,
		string outputDir,
		string quality,
		bool resume,
		bool skipExisting,
		bool subfolderByPlatform,
		string proxyUrl,
		Action<string> logCallback,
		CancellationToken ct)
	{
		if (item == null || string.IsNullOrWhiteSpace(item.Url)) return false;

		string targetDir = outputDir;
		if (subfolderByPlatform && !string.IsNullOrWhiteSpace(item.Platform))
		{
			targetDir = Path.Combine(outputDir, SanitizeFolderName(item.Platform));
		}
		Directory.CreateDirectory(targetDir);

		// Google Drive 优先走原文件直链通道，完整保留原始文件名与真实格式（图片保持 .jpg/.png/.webp，视频保持原格式并做 H.264 兼容保障）
		if (item.Platform == "Google Drive")
		{
			var match = GoogleDriveIdRegex.Match(item.Url);
			if (match.Success)
			{
				string fileId = match.Groups[1].Value;
				logCallback?.Invoke($"[Google Drive] 启动云端原格式直连下载通道: {fileId}");
				bool gdriveOk = await DownloadGoogleDriveDirectAsync(item, fileId, targetDir, proxyUrl, logCallback, ct);
				if (gdriveOk)
				{
					if (quality != "audio" && !string.IsNullOrEmpty(item.SaveFilePath) && File.Exists(item.SaveFilePath))
					{
						if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath))
						{
							ffmpegPath = FindFFmpegPath();
						}
						await EnsureUniversalH264VideoAsync(item, ffmpegPath, logCallback, ct);
					}
					item.Status = "成功";
					return true;
				}
				if (item.Status != null && (item.Status.Contains("权限受限") || item.Status.Contains("限流")))
				{
					return false;
				}
			}
		}

		// 直链媒体（如 muse.ai/files/.../*.mp4、CDN/OSS/R2/S3 直链）优先走原生 HTTP(S) 高速直连通道，
		// 彻底绕开 yt-dlp 面对 HTTP 103 Early Hints / 无网页包装直链时的报错
		if (IsDirectMediaUrl(item.Url))
		{
			logCallback?.Invoke($"[{item.Platform}] 检测到媒体直链，启动原生高速直连下载通道...");
			bool directOk = await DownloadDirectHttpItemAsync(item, targetDir, skipExisting, proxyUrl, logCallback, ct);
			if (directOk)
			{
				if (quality != "audio" && !string.IsNullOrEmpty(item.SaveFilePath) && File.Exists(item.SaveFilePath))
				{
					if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath))
					{
						ffmpegPath = FindFFmpegPath();
					}
					await EnsureUniversalH264VideoAsync(item, ffmpegPath, logCallback, ct);
				}
				if (item.Status != "已完成 (已存在)")
				{
					item.Status = "成功";
				}
				return true;
			}
			if (item.Status != null && (item.Status.Contains("权限受限") || item.Status.Contains("不存在")))
			{
				return false;
			}
		}

		if (string.IsNullOrEmpty(ytDlpPath) || !File.Exists(ytDlpPath))
		{
			item.Status = "缺少 yt-dlp 组件";
			logCallback?.Invoke("[错误] 未找到 yt-dlp.exe，请先点击顶部【检测/安装组件】！");
			return false;
		}

		if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath))
		{
			ffmpegPath = FindFFmpegPath();
		}

		item.Status = "下载中";
		item.ProgressPercent = 0;
		logCallback?.Invoke($"[启动下载] [{item.Platform}] {item.Url}");

		string args = BuildYtDlpArgs(
			item.Url,
			quality: quality,
			outputDir: targetDir,
			proxyUrl: proxyUrl,
			parseOnly: false,
			resume: resume,
			skipExisting: skipExisting,
			ffmpegPath: ffmpegPath
		);

		var psi = new ProcessStartInfo
		{
			FileName = ytDlpPath,
			Arguments = args,
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8
		};
		psi.EnvironmentVariables["PYTHONUTF8"] = "1";
		psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

		using var proc = new Process { StartInfo = psi };
		string detectedFilePath = string.Empty;

		proc.OutputDataReceived += (s, e) =>
		{
			if (string.IsNullOrWhiteSpace(e.Data)) return;
			string line = e.Data.Trim();
			logCallback?.Invoke(line);

			// 检查目标文件输出路径
			var destMatch = YtDlpDestinationRegex.Match(line);
			if (destMatch.Success)
			{
				string p = destMatch.Groups[1].Value.Trim();
				if (!string.IsNullOrEmpty(p))
				{
					detectedFilePath = Path.IsPathRooted(p) ? p : Path.Combine(targetDir, p);
					item.SaveFilePath = detectedFilePath;
					item.Title = Path.GetFileNameWithoutExtension(detectedFilePath);
				}
			}

			// 检查进度
			var prgMatch = YtDlpProgressRegex.Match(line);
			if (prgMatch.Success)
			{
				if (double.TryParse(prgMatch.Groups[1].Value, out double pct))
				{
					item.ProgressPercent = (int)Math.Min(100, Math.Max(0, pct));
				}
				item.FileSizeStr = prgMatch.Groups[2].Value;
				item.SpeedStr = prgMatch.Groups[3].Value;
				item.Status = $"下载中 {item.ProgressPercent}% ({item.SpeedStr})";
			}
			else if (YtDlp100ProgressRegex.IsMatch(line))
			{
				item.ProgressPercent = 100;
				item.Status = "处理合并中...";
			}
			else if (line.Contains("has already been downloaded"))
			{
				var existMatch = YtDlpAlreadyDownloadedRegex.Match(line);
				if (existMatch.Success)
				{
					string p = existMatch.Groups[1].Value.Trim().Trim('"');
					if (!string.IsNullOrEmpty(p))
					{
						detectedFilePath = Path.IsPathRooted(p) ? p : Path.Combine(targetDir, p);
						item.SaveFilePath = detectedFilePath;
						item.Title = Path.GetFileNameWithoutExtension(detectedFilePath);
					}
				}
				item.ProgressPercent = 100;
				item.Status = "已完成 (已存在)";
			}
		};

		proc.ErrorDataReceived += (s, e) =>
		{
			if (string.IsNullOrWhiteSpace(e.Data)) return;
			string line = e.Data.Trim();
			logCallback?.Invoke($"[STDERR] {line}");
			if (line.Contains("ERROR:") || line.Contains("HTTP Error"))
			{
				item.ErrorMessage = line;
			}
		};

		proc.Start();
		proc.BeginOutputReadLine();
		proc.BeginErrorReadLine();

		// 支持取消
		using (ct.Register(() =>
		{
			try
			{
				if (!proc.HasExited) proc.Kill();
			}
			catch { }
		}))
		{
			await Task.Run(() => proc.WaitForExit(), ct);
		}

		if (ct.IsCancellationRequested)
		{
			item.Status = "已停止";
			logCallback?.Invoke($"[任务已停止] {item.Url}");
			return false;
		}

		if (proc.ExitCode == 0)
		{
			item.ProgressPercent = 100;
			item.Status = "成功";
			if (string.IsNullOrEmpty(item.SaveFilePath) && !string.IsNullOrEmpty(detectedFilePath))
			{
				item.SaveFilePath = detectedFilePath;
			}
			if (string.IsNullOrEmpty(item.SaveFilePath) || !File.Exists(item.SaveFilePath))
			{
				try
				{
					// 尝试按文件 ID 或最新生成时间定位落盘视频
					var di = new DirectoryInfo(targetDir);
					var files = di.GetFiles("*.*", SearchOption.TopDirectoryOnly)
						.Where(f => f.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
						            f.Extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
						            f.Extension.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
						            f.Extension.Equals(".webm", StringComparison.OrdinalIgnoreCase))
						.OrderByDescending(f => f.LastWriteTime)
						.ToList();

					if (files.Count > 0)
					{
						item.SaveFilePath = files[0].FullName;
						item.Title = Path.GetFileNameWithoutExtension(item.SaveFilePath);
					}
				}
				catch { }
			}

			if (quality != "audio" && !string.IsNullOrEmpty(item.SaveFilePath) && File.Exists(item.SaveFilePath))
			{
				await EnsureUniversalH264VideoAsync(item, ffmpegPath, logCallback, ct);
			}

			item.Status = "成功";
			logCallback?.Invoke($"[下载完成] 成功保存: {item.SaveFilePath}");
			return true;
		}
		else
		{
			if (item.Platform == "Google Drive")
			{
				var gMatch = GoogleDriveIdRegex.Match(item.Url);
				if (gMatch.Success)
				{
					string gFileId = gMatch.Groups[1].Value;
					logCallback?.Invoke($"[Google Drive] yt-dlp 抓取受限(403)，自动切换内置直接下载通道重试: {gFileId}...");
					bool directOk = await DownloadGoogleDriveDirectAsync(item, gFileId, targetDir, proxyUrl, logCallback, ct);
					if (directOk) return true;
				}
			}
			else if (item.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
			         item.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
			{
				// yt-dlp 失败时（例如无扩展名 CDN 直链或 HTTP 103 响应），自动探测并尝试原生 HTTP 直链兜底
				logCallback?.Invoke($"[直链兜底] yt-dlp 解析失败，正在尝试原生 HTTP 直连通道...");
				bool fallbackOk = await DownloadDirectHttpItemAsync(item, targetDir, skipExisting, proxyUrl, logCallback, ct);
				if (fallbackOk)
				{
					if (quality != "audio" && !string.IsNullOrEmpty(item.SaveFilePath) && File.Exists(item.SaveFilePath))
					{
						await EnsureUniversalH264VideoAsync(item, ffmpegPath, logCallback, ct);
					}
					if (item.Status != "已完成 (已存在)") item.Status = "成功";
					return true;
				}
			}

			item.Status = "下载失败";
			logCallback?.Invoke($"[下载失败] 进程退出码: {proc.ExitCode} {item.ErrorMessage}");
			if (item.Platform == "Google Drive" || (item.ErrorMessage != null && item.ErrorMessage.Contains("403")))
			{
				logCallback?.Invoke("💡 [排查指引] 该链接返回 403 Forbidden。通常是因为谷歌网盘分享权限被设为了【受限】。请在 Google 云端硬盘中右键该文件 -> 点击【共享】-> 将常规访问权限从【受限】改为【知道链接的任何人】，即可免登录直接下载！");
			}
			return false;
		}
	}

	/// <summary>
	/// 通用 HTTP(S) 直链媒体下载（muse.ai / CDN / R2 / S3 等直链文件），带短哈希防同名覆盖、30s 停滞重试与 HTML 假文件拦截
	/// </summary>
	private static async Task<bool> DownloadDirectHttpItemAsync(
		DownloadItem item,
		string outputDir,
		bool skipExisting,
		string proxyUrl,
		Action<string> logCallback,
		CancellationToken ct)
	{
		if (item == null || string.IsNullOrWhiteSpace(item.Url)) return false;

		string url = item.Url.Trim();
		string shortHash = ComputeShortUrlHash(url);

		// 先按 URL 推断候选文件名，如果开启 skipExisting 且该 URL 对应的文件已存在则秒跳过
		string urlFileName = string.Empty;
		if (Uri.TryCreate(url, UriKind.Absolute, out Uri parsedUri))
		{
			try { urlFileName = Uri.UnescapeDataString(Path.GetFileName(parsedUri.AbsolutePath) ?? string.Empty); } catch { }
		}
		string urlBase = SanitizeFileName(string.IsNullOrWhiteSpace(urlFileName) ? "video.mp4" : urlFileName);
		string urlExt = Path.GetExtension(urlBase);
		string urlStem = Path.GetFileNameWithoutExtension(urlBase);
		if (string.IsNullOrWhiteSpace(urlExt)) urlExt = ".mp4";
		string preCandidate = Path.Combine(outputDir, $"{urlStem} [{shortHash}]{urlExt}");

		if (skipExisting && File.Exists(preCandidate) && new FileInfo(preCandidate).Length > 1024)
		{
			item.SaveFilePath = preCandidate;
			item.Title = Path.GetFileNameWithoutExtension(preCandidate);
			item.FileSizeStr = $"{new FileInfo(preCandidate).Length / (1024.0 * 1024.0):F2} MB";
			item.ProgressPercent = 100;
			item.Status = "已完成 (已存在)";
			logCallback?.Invoke($"[直链下载] 文件已存在，跳过重复下载: {Path.GetFileName(preCandidate)}");
			return true;
		}

		Exception lastErr = null;
		for (int attempt = 1; attempt <= 3; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			string tempPart = Path.Combine(outputDir, $".direct_{shortHash}.part");
			try
			{
				item.Status = attempt == 1 ? "直连下载中..." : $"直连重试 ({attempt}/3)...";
				using var client = CreateDirectHttpClient(proxyUrl, TimeSpan.FromMinutes(30));
				using var resp = await SendSafeDirectAsync(client, HttpMethod.Get, url, ct).ConfigureAwait(false);

				if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
				{
					item.ErrorMessage = $"HTTP {(int)resp.StatusCode} 访问被拒绝";
					item.Status = "权限受限 (403)";
					logCallback?.Invoke($"[直链下载] 访问被拒绝 (HTTP {(int)resp.StatusCode})：{url}");
					return false;
				}
				if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone)
				{
					item.ErrorMessage = $"HTTP {(int)resp.StatusCode} 文件不存在或已过期";
					item.Status = "文件不存在 (404)";
					logCallback?.Invoke($"[直链下载] 链接文件不存在或已过期 (HTTP {(int)resp.StatusCode})：{url}");
					return false;
				}
				if (!resp.IsSuccessStatusCode)
				{
					throw new InvalidOperationException($"服务器返回 HTTP {(int)resp.StatusCode}");
				}

				string mediaType = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
				if (mediaType.Contains("text/html") || mediaType.Contains("application/xhtml") || mediaType.Contains("text/plain") || mediaType.Contains("application/json"))
				{
					logCallback?.Invoke($"[直链探测] 响应类型为 {mediaType}（非直接媒体流），将回退常规解析。");
					return false;
				}

				string defaultExt = GuessExtensionFromMimeType(mediaType);
				string fileName = ExtractHeaderFileName(resp);
				if (string.IsNullOrWhiteSpace(fileName)) fileName = urlFileName;
				if (string.IsNullOrWhiteSpace(fileName)) fileName = $"video{defaultExt}";
				fileName = SanitizeFileName(fileName);
				string ext = Path.GetExtension(fileName);
				if (string.IsNullOrWhiteSpace(ext) || fileName.EndsWith(".")) ext = defaultExt;
				string stem = Path.GetFileNameWithoutExtension(fileName);
				if (string.IsNullOrWhiteSpace(stem)) stem = "video";

				string finalFileName = $"{stem} [{shortHash}]{ext}";
				string targetFile = Path.Combine(outputDir, finalFileName);
				item.SaveFilePath = targetFile;
				item.Title = Path.GetFileNameWithoutExtension(targetFile);

				if (skipExisting && File.Exists(targetFile) && new FileInfo(targetFile).Length > 1024)
				{
					item.FileSizeStr = $"{new FileInfo(targetFile).Length / (1024.0 * 1024.0):F2} MB";
					item.ProgressPercent = 100;
					item.Status = "已完成 (已存在)";
					logCallback?.Invoke($"[直链下载] 文件已存在，跳过: {finalFileName}");
					return true;
				}

				long? totalBytes = resp.Content.Headers.ContentLength;
				if (totalBytes.HasValue && totalBytes.Value > 0)
				{
					item.FileSizeStr = $"{totalBytes.Value / (1024.0 * 1024.0):F2} MB";
				}
				logCallback?.Invoke($"[直链下载] 开始拉取: {finalFileName}" + (string.IsNullOrEmpty(item.FileSizeStr) ? "" : $" ({item.FileSizeStr})"));

				long downloadedBytes = 0;
				var sw = Stopwatch.StartNew();
				long lastBytes = 0;
				long lastMs = 0;

				using (var inputStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
				using (var outputStream = new FileStream(tempPart, FileMode.Create, FileAccess.Write, FileShare.Read))
				{
					byte[] buffer = new byte[64 * 1024];
					bool checkedHeader = false;
					while (true)
					{
						ct.ThrowIfCancellationRequested();
						var readTask = inputStream.ReadAsync(buffer, 0, buffer.Length, ct);
						var timeoutTask = Task.Delay(30000, ct);
						var finished = await Task.WhenAny(readTask, timeoutTask).ConfigureAwait(false);
						if (finished != readTask)
						{
							try { resp.Dispose(); } catch { }
							throw new TimeoutException("直链下载超过 30 秒无数据响应（连接已重置并重试）");
						}

						int read = await readTask.ConfigureAwait(false);
						if (read <= 0) break;

						if (!checkedHeader)
						{
							checkedHeader = true;
							string headAscii = Encoding.ASCII.GetString(buffer, 0, Math.Min(read, 128)).TrimStart();
							if (headAscii.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
							    headAscii.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
							{
								return false;
							}
						}

						await outputStream.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
						downloadedBytes += read;

						if (sw.ElapsedMilliseconds - lastMs >= 350)
						{
							double speedBps = (downloadedBytes - lastBytes) / Math.Max(1.0, (sw.ElapsedMilliseconds - lastMs) / 1000.0);
							item.SpeedStr = $"{speedBps / (1024 * 1024):F2} MB/s";
							lastBytes = downloadedBytes;
							lastMs = sw.ElapsedMilliseconds;

							if (totalBytes.HasValue && totalBytes.Value > 0)
							{
								item.ProgressPercent = (int)Math.Min(100, (downloadedBytes * 100.0) / totalBytes.Value);
								item.Status = $"下载中 {item.ProgressPercent}% ({item.SpeedStr})";
							}
							else
							{
								item.Status = $"已下载 {downloadedBytes / (1024.0 * 1024.0):F2} MB ({item.SpeedStr})";
							}
						}
					}
				}

				if (!File.Exists(tempPart) || new FileInfo(tempPart).Length < 512)
				{
					try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
					throw new InvalidOperationException("下载结果文件过小或为空");
				}

				if (File.Exists(targetFile)) { try { File.Delete(targetFile); } catch { } }
				File.Move(tempPart, targetFile);

				item.FileSizeStr = $"{downloadedBytes / (1024.0 * 1024.0):F2} MB";
				item.ProgressPercent = 100;
				item.Status = "成功";
				logCallback?.Invoke($"[直链完成] 已保存: {targetFile} ({item.FileSizeStr})");
				return true;
			}
			catch (OperationCanceledException)
			{
				try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
				item.Status = "已停止";
				throw;
			}
			catch (Exception ex)
			{
				lastErr = ex;
				try { if (File.Exists(tempPart)) File.Delete(tempPart); } catch { }
				if (attempt < 3)
				{
					logCallback?.Invoke($"[直链下载重试 {attempt}/3] {ex.Message}");
					await Task.Delay(1500 * attempt, ct).ConfigureAwait(false);
				}
			}
		}

		item.ErrorMessage = lastErr?.Message ?? "直链下载失败";
		logCallback?.Invoke($"[直链下载提示] {item.ErrorMessage}");
		return false;
	}

	/// <summary>
	/// Google Drive 专属大文件确认与直接下载
	/// </summary>
	private static async Task<bool> DownloadGoogleDriveDirectAsync(
		DownloadItem item,
		string fileId,
		string outputDir,
		string proxyUrl,
		Action<string> logCallback,
		CancellationToken ct)
	{
		try
		{
			var cookieJar = new CookieContainer();
			var handler = new HttpClientHandler { CookieContainer = cookieJar };
			if (!string.IsNullOrWhiteSpace(proxyUrl))
			{
				handler.Proxy = new WebProxy(proxyUrl);
				handler.UseProxy = true;
			}
			else
			{
				handler.UseProxy = true;
				handler.Proxy = WebRequest.GetSystemWebProxy();
			}

			using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(60) };
			client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

			string initUrl = $"https://drive.google.com/uc?export=download&id={fileId}";
			logCallback?.Invoke($"[Google Drive] 发起初始握手: {initUrl}");

			var response = await client.GetAsync(initUrl, HttpCompletionOption.ResponseHeadersRead, ct);

			// 检查是否出现 HTML 页面（病毒扫描、大文件确认表单等）
			if (response.Content.Headers.ContentType?.MediaType?.Contains("html") == true)
			{
				string html = await response.Content.ReadAsStringAsync();
				if (html.Contains("accounts.google.com") || html.Contains("Sign in to your Google Account") || html.Contains("ServiceLogin") || response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
				{
					logCallback?.Invoke($"💡 [Google Drive 权限诊断提示]：下载失败(401/403)，该网盘文件当前处于【受限】状态，未开放公开访问。\n👉 解决方案：请在 Google 云端硬盘中右键该文件 -> 选择【共享】-> 将常规访问权限从【受限】更改为【知道链接的任何人可查看】，即可免密直接高速下载！");
					item.Status = "权限受限 (需改为公开)";
					return false;
				}

				if (html.Contains("Quota exceeded") || html.Contains("Too many users have viewed or downloaded") || html.Contains("exceeded the sharing quota"))
				{
					logCallback?.Invoke("💡 [Google Drive 限流诊断]：该分享文件近期下载次数过多，已触发谷歌公共下载配额限制（网页在线看正常，但公共直链被限流，已拦截，未保存假 MP4）。\n👉 解决方法：在谷歌云盘右键该文件 →【创建副本】到自己的云盘后再下载，或等待 24 小时后重试。");
					item.Status = "网盘限流 (配额超限)";
					return false;
				}

				// 策略 A: 提取现代 Google Drive 下载表单 (action + hidden inputs)，并严格校验仅允许 Google 官方受信任 HTTPS 域名，防止 SSRF
				var formMatch = Regex.Match(html, @"<form[^>]*action=""([^""]*)""");
				string rawAction = formMatch.Success ? WebUtility.HtmlDecode(formMatch.Groups[1].Value).Trim() : string.Empty;
				string formAction = IsTrustedGoogleDownloadActionUrl(rawAction)
					? rawAction
					: "https://drive.usercontent.google.com/download";

				var inputMatches = Regex.Matches(html, @"<input[^>]*name=""([^""]*)""[^>]*value=""([^""]*)""");
				if (inputMatches.Count > 0)
				{
					var queryParams = new List<string>();
					foreach (Match inp in inputMatches)
					{
						string k = inp.Groups[1].Value;
						string v = inp.Groups[2].Value;
						queryParams.Add($"{Uri.EscapeDataString(k)}={Uri.EscapeDataString(v)}");
					}
					string downloadUrl = $"{formAction}?{string.Join("&", queryParams)}";
					logCallback?.Invoke($"[Google Drive] 成功解析大文件直接下载流通道，正在拉取数据...");
					response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
				}
				else
				{
					var confirmMatch = Regex.Match(html, @"confirm=([0-9a-zA-Z_]+)");
					if (confirmMatch.Success)
					{
						string token = confirmMatch.Groups[1].Value;
						string downloadUrl = $"https://drive.google.com/uc?export=download&confirm={token}&id={fileId}";
						logCallback?.Invoke($"[Google Drive] 检测到确认令牌: {token}，正在重定向下载...");
						response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
					}
				}
			}

			// 二次响应严禁把 HTML 错误页 / 限流页 / 非 2xx 响应误保存为假 .mp4
			string mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
			if (!response.IsSuccessStatusCode || mediaType.Contains("html"))
			{
				string errHtml = string.Empty;
				try { errHtml = await response.Content.ReadAsStringAsync(); } catch { }
				if (errHtml.Contains("Quota exceeded") || errHtml.Contains("Too many users have viewed or downloaded"))
				{
					logCallback?.Invoke("💡 [Google Drive 限流诊断]：该分享文件已触发谷歌下载配额限制（已拦截，未保存假 MP4）。\n👉 解决方法：在云盘右键【创建副本】到自己云盘后再下载，或稍后重试。");
					item.Status = "网盘限流 (配额超限)";
				}
				else if (errHtml.Contains("accounts.google.com") || errHtml.Contains("Sign in to your Google Account") || response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
				{
					logCallback?.Invoke("💡 [Google Drive 权限诊断]：该文件未开放公开访问权限（已拦截，未保存假 MP4）。请将共享权限改为【知道链接的任何人可查看】。");
					item.Status = "权限受限 (需改为公开)";
				}
				else
				{
					logCallback?.Invoke($"⚠️ [Google Drive 下载拦截]：服务器返回非媒体内容 (HTTP {(int)response.StatusCode}, Content-Type={mediaType})，已阻止保存损坏文件。");
					item.Status = "网盘返回异常页";
				}
				return false;
			}

			string defaultExt = GuessExtensionFromMimeType(mediaType);

			string fileName = ExtractHeaderFileName(response);
			if (string.IsNullOrWhiteSpace(fileName))
			{
				fileName = $"GoogleDrive_{fileId}{defaultExt}";
			}
			fileName = SanitizeFileName(fileName);
			if (!Path.HasExtension(fileName) || fileName.EndsWith("."))
			{
				fileName = fileName.TrimEnd('.') + defaultExt;
			}

			string targetFile = Path.Combine(outputDir, fileName);
			item.SaveFilePath = targetFile;
			item.Title = Path.GetFileNameWithoutExtension(targetFile);

			long? totalBytes = response.Content.Headers.ContentLength;
			if (totalBytes.HasValue)
			{
				item.FileSizeStr = $"{totalBytes.Value / (1024.0 * 1024.0):F1} MB";
			}

			logCallback?.Invoke($"[Google Drive] 开始接收数据流: {fileName} ({item.FileSizeStr})");

			using var inputStream = await response.Content.ReadAsStreamAsync();
			using var outputStream = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.Read);

			byte[] buffer = new byte[64 * 1024];
			long downloadedBytes = 0;
			var sw = Stopwatch.StartNew();
			long lastBytes = 0;
			double lastTime = 0;

			int read;
			bool checkedHeader = false;
			while ((read = await inputStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
			{
				if (!checkedHeader)
				{
					checkedHeader = true;
					string headAscii = Encoding.ASCII.GetString(buffer, 0, Math.Min(read, 128)).TrimStart();
					if (headAscii.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
					    headAscii.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
					{
						outputStream.Dispose();
						try { if (File.Exists(targetFile)) File.Delete(targetFile); } catch { }
						bool isQuota = headAscii.IndexOf("Quota", StringComparison.OrdinalIgnoreCase) >= 0;
						item.Status = isQuota ? "网盘限流 (配额超限)" : "网盘返回异常页";
						logCallback?.Invoke("💡 [Google Drive 拦截]：检测到下载流实为 HTML 提示页而非视频文件，已自动中止并清理假文件。");
						return false;
					}
				}
				await outputStream.WriteAsync(buffer, 0, read, ct);
				downloadedBytes += read;

				if (sw.ElapsedMilliseconds - lastTime > 400)
				{
					double speedBytesPerSec = (downloadedBytes - lastBytes) / ((sw.ElapsedMilliseconds - lastTime) / 1000.0);
					item.SpeedStr = $"{speedBytesPerSec / (1024 * 1024):F2} MB/s";
					lastBytes = downloadedBytes;
					lastTime = sw.ElapsedMilliseconds;

					if (totalBytes.HasValue && totalBytes.Value > 0)
					{
						item.ProgressPercent = (int)Math.Min(100, (downloadedBytes * 100.0) / totalBytes.Value);
						item.Status = $"下载中 {item.ProgressPercent}% ({item.SpeedStr})";
					}
					else
					{
						item.Status = $"已下载 {downloadedBytes / (1024 * 1024):F1} MB ({item.SpeedStr})";
					}
				}
			}

			item.ProgressPercent = 100;
			item.Status = "成功";
			logCallback?.Invoke($"[Google Drive] 下载完成: {targetFile}");
			return true;
		}
		catch (Exception ex)
		{
			logCallback?.Invoke($"[Google Drive 直链提示] {ex.Message}");
			return false;
		}
	}

	private static string GuessExtensionFromMimeType(string mediaType)
	{
		if (string.IsNullOrWhiteSpace(mediaType)) return ".mp4";
		if (mediaType.Contains("image/jpeg") || mediaType.Contains("image/jpg")) return ".jpg";
		if (mediaType.Contains("image/png")) return ".png";
		if (mediaType.Contains("image/webp")) return ".webp";
		if (mediaType.Contains("image/gif")) return ".gif";
		if (mediaType.Contains("image/bmp")) return ".bmp";
		if (mediaType.Contains("image/svg")) return ".svg";
		if (mediaType.Contains("image/avif")) return ".avif";
		if (mediaType.Contains("image/heic")) return ".heic";
		if (mediaType.Contains("audio/mpeg") || mediaType.Contains("audio/mp3")) return ".mp3";
		if (mediaType.Contains("audio/wav") || mediaType.Contains("audio/x-wav")) return ".wav";
		if (mediaType.Contains("audio/mp4") || mediaType.Contains("audio/m4a")) return ".m4a";
		if (mediaType.Contains("audio/ogg")) return ".ogg";
		if (mediaType.Contains("video/webm")) return ".webm";
		if (mediaType.Contains("video/quicktime")) return ".mov";
		if (mediaType.Contains("video/x-matroska")) return ".mkv";
		return ".mp4";
	}

	/// <summary>
	/// 检测落盘视频是否为 AV1 (av01) 或 VP9 等 Windows 默认播放器不兼容的编码；
	/// 若是，则自动调用内置 FFmpeg 极速转码为全平台通用的 H.264 (yuv420p) + AAC MP4，杜绝“有声无画”现象。
	/// 同时自动跳过图片与纯音频文件，绝不将图片转成视频。
	/// </summary>
	private static async Task EnsureUniversalH264VideoAsync(
		DownloadItem item,
		string ffmpegPath,
		Action<string> logCallback,
		CancellationToken ct)
	{
		if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath)) return;
		if (item == null || string.IsNullOrEmpty(item.SaveFilePath) || !File.Exists(item.SaveFilePath)) return;

		string ext = Path.GetExtension(item.SaveFilePath);
		if (!string.IsNullOrEmpty(ext) && NonVideoExtensions.Contains(ext))
		{
			return;
		}

		try
		{
			var probePsi = new ProcessStartInfo
			{
				FileName = ffmpegPath,
				Arguments = $"-hide_banner -i {ScriptBatch.ScriptBatchComposer.QuoteArg(item.SaveFilePath)}",
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardError = true,
				StandardErrorEncoding = Encoding.UTF8
			};

			string info;
			using (var probeProc = new Process { StartInfo = probePsi })
			{
				probeProc.Start();
				info = await probeProc.StandardError.ReadToEndAsync();
				await Task.Run(() => probeProc.WaitForExit(8000), ct);
			}

			var vMatch = Regex.Match(info ?? string.Empty, @"Stream\s+#\d+:\d+.*?Video:\s*([a-zA-Z0-9_]+)", RegexOptions.IgnoreCase);
			if (!vMatch.Success) return;

			string vcodec = vMatch.Groups[1].Value.ToLowerInvariant();
			if (vcodec == "mjpeg" || vcodec == "png" || vcodec == "webp" || vcodec == "gif" || vcodec == "bmp" || vcodec == "tiff")
			{
				return;
			}

			var aMatch = Regex.Match(info ?? string.Empty, @"Stream\s+#\d+:\d+.*?Audio:\s*([a-zA-Z0-9_]+)", RegexOptions.IgnoreCase);
			string acodec = aMatch.Success ? aMatch.Groups[1].Value.ToLowerInvariant() : string.Empty;
			bool isNon8Bit420 = Regex.IsMatch(info ?? string.Empty, @"Video:.*?\b(yuv420p10le|yuv422p10le|yuv444p|yuv422p|gbrp)\b", RegexOptions.IgnoreCase);
			bool needsVideoTranscode = vcodec == "av1" || vcodec == "av01" || vcodec == "hevc" || vcodec == "h265" || vcodec == "vp9" || vcodec == "vp8" || isNon8Bit420;
			bool needsAudioFix = !string.IsNullOrEmpty(acodec) && acodec != "aac" && acodec != "mp3" && acodec != "mp4a" && acodec != "pcm_s16le";

			if (!needsVideoTranscode && !needsAudioFix)
			{
				return;
			}

			string dir = Path.GetDirectoryName(item.SaveFilePath) ?? Path.GetTempPath();
			string nameNoExt = Path.GetFileNameWithoutExtension(item.SaveFilePath);
			string tempOut = Path.Combine(dir, $"{nameNoExt}.compat_temp_{Guid.NewGuid():N}.mp4");
			string quotedIn = ScriptBatch.ScriptBatchComposer.QuoteArg(item.SaveFilePath);
			string quotedOut = ScriptBatch.ScriptBatchComposer.QuoteArg(tempOut);

			bool converted = false;
			if (!needsVideoTranscode && needsAudioFix)
			{
				// 极速音轨兼容修复：画面无损拷贝 (-c:v copy)，仅将 Opus/Vorbis 转为通用 AAC，7分钟视频 < 1 秒完成
				item.Status = "极速修复通用音轨...";
				logCallback?.Invoke($"[音轨兼容] 画面为 {vcodec.ToUpperInvariant()} 无需重编，仅将 {acodec.ToUpperInvariant()} 音轨极速封装为标准 AAC...");
				string audioOnlyArgs = $"-hide_banner -y -i {quotedIn} -map 0:v:0 -map 0:a:0? -c:v copy -c:a aac -b:a 192k -movflags +faststart {quotedOut}";
				converted = await RunFfmpegCompatAsync(ffmpegPath, audioOnlyArgs, ct);
			}
			else
			{
				// 仅对会导致 Windows 黑屏的 AV1 (av01) 进行 H.264 转码，优先尝试 NVENC 显卡硬编，失败自动回退 CPU veryfast
				item.Status = "转码H.264画面中...";
				logCallback?.Invoke($"[兼容转码] 检测到 {vcodec.ToUpperInvariant()} 编码，正在转换为通用 H.264 + AAC 高清画面...");
				string nvencArgs = $"-hide_banner -y -i {quotedIn} -map 0:v:0 -map 0:a:0? -vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v h264_nvenc -preset p4 -cq 20 -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart {quotedOut}";
				converted = await RunFfmpegCompatAsync(ffmpegPath, nvencArgs, ct);
				if (!converted)
				{
					try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
					string cpuArgs = $"-hide_banner -y -i {quotedIn} -map 0:v:0 -map 0:a:0? -vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart {quotedOut}";
					converted = await RunFfmpegCompatAsync(ffmpegPath, cpuArgs, ct);
				}
			}

			if (converted && File.Exists(tempOut) && new FileInfo(tempOut).Length > 1024)
			{
				string finalMp4 = Path.ChangeExtension(item.SaveFilePath, ".mp4");
				try { File.Delete(item.SaveFilePath); } catch { }
				if (File.Exists(finalMp4))
				{
					try { File.Delete(finalMp4); } catch { }
				}
				File.Move(tempOut, finalMp4);
				item.SaveFilePath = finalMp4;
				item.FileSizeStr = $"{new FileInfo(finalMp4).Length / (1024.0 * 1024.0):F1} MB";
				logCallback?.Invoke($"[兼容完成] 已输出通用 MP4 (AAC 音轨，{item.FileSizeStr})，所有播放器均可正常播放画面与声音。");
			}
			else
			{
				try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
			}
		}
		catch (Exception ex)
		{
			logCallback?.Invoke($"[兼容转码提示] {ex.Message}");
		}
	}

	private static async Task<bool> RunFfmpegCompatAsync(string ffmpegPath, string arguments, CancellationToken ct)
	{
		try
		{
			var psi = new ProcessStartInfo
			{
				FileName = ffmpegPath,
				Arguments = arguments,
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardError = true,
				StandardErrorEncoding = Encoding.UTF8
			};
			using var proc = new Process { StartInfo = psi };
			proc.Start();
			var errTask = proc.StandardError.ReadToEndAsync();
			using (ct.Register(() =>
			{
				try { if (!proc.HasExited) proc.Kill(); } catch { }
			}))
			{
				await Task.Run(() => proc.WaitForExit(), ct);
			}
			await errTask;
			return proc.ExitCode == 0;
		}
		catch
		{
			return false;
		}
	}

	private static string BuildYtDlpArgs(
		string url,
		string quality,
		string outputDir,
		string proxyUrl,
		bool parseOnly,
		bool resume = true,
		bool skipExisting = true,
		string ffmpegPath = "")
	{
		var sb = new StringBuilder();

		if (parseOnly)
		{
			sb.Append("--no-playlist --encoding UTF-8 --dump-single-json --js-runtimes node --extractor-args \"youtube:player_client=default,mweb,web\" --print \"%(title)s|%(duration_string)s|%(filesize_approx_str)s\" ");
		}
		else
		{
			sb.Append("--no-playlist --newline --encoding UTF-8 --windows-filenames ");
			if (resume) sb.Append("-c ");
			if (skipExisting) sb.Append("--no-overwrites ");
			// 网络传输加速与分片并发：直连优先 + 分片场景 8 线程并发拉满宽带
			sb.Append("--concurrent-fragments 8 --retries 15 --fragment-retries 20 --file-access-retries 10 ");
			sb.Append("--extractor-args \"youtube:player_client=default,mweb,web\" ");

			// 自动挂载 node.js 运行时以应对复杂的 YouTube 签名加密挑战
			sb.Append("--js-runtimes node ");

			// 极速直连 + 原声保全 + H.264/AAC 优先：
			// 1) proto:https 置顶，优先直连单文件/直连音视频流，彻底避免掉进慢速单线程 m3u8；
			// 2) b[acodec!=none][protocol^=http] 优先保障 TikTok/IG/FB 原生完整混合人声；
			// 3) 横屏 1080p 不误拉 2K/4K，同时兼容 1080x1920 竖屏短视频。
			switch (quality)
			{
				case "1080p":
					sb.Append("-S \"proto:https,vcodec:h264,acodec:m4a,res:1080\" --merge-output-format mp4 -f \"b[width<=1080][height<=1920][acodec!=none][protocol^=http]/b[height<=1080][acodec!=none][protocol^=http]/bv*[height<=1080][protocol^=http]+ba[protocol^=http]/bv*[width<=1080][height<=1920][protocol^=http]+ba[protocol^=http]/b[height<=1080][acodec!=none]/bv*[height<=1080]+ba/b\" ");
					break;
				case "720p":
					sb.Append("-S \"proto:https,vcodec:h264,acodec:m4a,res:720\" --merge-output-format mp4 -f \"b[width<=720][height<=1280][acodec!=none][protocol^=http]/b[height<=720][acodec!=none][protocol^=http]/bv*[height<=720][protocol^=http]+ba[protocol^=http]/bv*[width<=720][height<=1280][protocol^=http]+ba[protocol^=http]/b[height<=720][acodec!=none]/bv*[height<=720]+ba/b\" ");
					break;
				case "audio":
					sb.Append("-x --audio-format mp3 ");
					break;
				default: // best
					sb.Append("-S \"proto:https,vcodec:h264,acodec:m4a,res\" --merge-output-format mp4 -f \"b[acodec!=none][protocol^=http]/bv*[protocol^=http]+ba[protocol^=http]/b[acodec!=none]/bv*+ba/b\" ");
					break;
			}

			// 输出文件名模版：使用按字符安全截断 (%.80S)，避免中文/Emoji 在 UTF-8 字节中间截断导致乱码
			string outTemplate = Path.Combine(outputDir, "%(title).80S [%(id)s].%(ext)s");
			sb.Append($"--output {ScriptBatch.ScriptBatchComposer.QuoteArg(outTemplate)} ");

			if (!string.IsNullOrWhiteSpace(ffmpegPath) && File.Exists(ffmpegPath))
			{
				string ffmpegDir = Path.GetDirectoryName(ffmpegPath);
				sb.Append($"--ffmpeg-location {ScriptBatch.ScriptBatchComposer.QuoteArg(ffmpegDir)} ");
			}
		}

		if (!string.IsNullOrWhiteSpace(proxyUrl))
		{
			string safeProxy = proxyUrl.Replace("\"", "").Replace("\r", "").Replace("\n", "").Trim();
			if (!string.IsNullOrWhiteSpace(safeProxy))
			{
				sb.Append($"--proxy {ScriptBatch.ScriptBatchComposer.QuoteArg(safeProxy)} ");
			}
		}

		// 安全防御：清洗 URL 中的双引号与换行符，并使用 -- 终止选项解析，彻底杜绝 CLI 参数注入
		string cleanUrl = (url ?? string.Empty).Replace("\"", "").Replace("\r", "").Replace("\n", "").Trim();
		sb.Append($"-- \"{cleanUrl}\"");
		return sb.ToString();
	}

	internal static string ExtractHeaderFileName(HttpResponseMessage response)
	{
		if (response?.Content?.Headers == null) return null;

		// 1. 最优先解析原始 Content-Disposition 中的 filename*=UTF-8''... (RFC 5987)，彻底避开 .NET 4.8 Latin-1 乱码
		if (response.Content.Headers.TryGetValues("Content-Disposition", out var rawValues))
		{
			string rawCd = string.Join(";", rawValues);
			var starMatch = Regex.Match(rawCd, @"filename\*\s*=\s*(?:UTF-8|utf-8)''([^;\r\n]+)", RegexOptions.IgnoreCase);
			if (starMatch.Success)
			{
				try
				{
					string decoded = Uri.UnescapeDataString(starMatch.Groups[1].Value.Trim().Trim('"', '\''));
					if (!string.IsNullOrWhiteSpace(decoded)) return decoded;
				}
				catch { }
			}
		}

		// 2. 其次读取解析后的 FileNameStar / FileName，并对 RFC 2047 与 Latin-1 误解码 UTF-8 自动无损还原
		var cd = response.Content.Headers.ContentDisposition;
		string candidate = null;
		if (!string.IsNullOrWhiteSpace(cd?.FileNameStar))
		{
			candidate = cd.FileNameStar.Trim().Trim('"', '\'');
		}
		else if (!string.IsNullOrWhiteSpace(cd?.FileName))
		{
			candidate = cd.FileName.Trim().Trim('"', '\'');
		}
		else if (response.Content.Headers.TryGetValues("Content-Disposition", out var fallbackValues))
		{
			string rawCd = string.Join(";", fallbackValues);
			var fnMatch = Regex.Match(rawCd, @"filename\s*=\s*""?([^"";\r\n]+)""?", RegexOptions.IgnoreCase);
			if (fnMatch.Success)
			{
				candidate = fnMatch.Groups[1].Value.Trim().Trim('"', '\'');
			}
		}

		if (string.IsNullOrWhiteSpace(candidate)) return null;
		if (candidate.Contains("%"))
		{
			try { candidate = Uri.UnescapeDataString(candidate); } catch { }
		}
		candidate = DecodeRfc2047(candidate);
		candidate = RepairLatin1Utf8Mojibake(candidate);
		return candidate;
	}

	internal static string DecodeRfc2047(string input)
	{
		if (string.IsNullOrEmpty(input) || !input.Contains("=?")) return input;
		return Regex.Replace(input, @"=\?([^?]+)\?([BQ])\?([^?]+)\?=", m =>
		{
			try
			{
				string charset = m.Groups[1].Value;
				string mode = m.Groups[2].Value.ToUpperInvariant();
				string payload = m.Groups[3].Value;
				Encoding enc = Encoding.GetEncoding(charset);
				if (mode == "B")
				{
					return enc.GetString(Convert.FromBase64String(payload));
				}
				// Q-encoding
				var bytes = new List<byte>();
				for (int i = 0; i < payload.Length; i++)
				{
					if (payload[i] == '_') bytes.Add((byte)' ');
					else if (payload[i] == '=' && i + 2 < payload.Length &&
					         byte.TryParse(payload.Substring(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
					{
						bytes.Add(b);
						i += 2;
					}
					else bytes.Add((byte)payload[i]);
				}
				return enc.GetString(bytes.ToArray());
			}
			catch
			{
				return m.Value;
			}
		}, RegexOptions.IgnoreCase);
	}

	internal static string RepairLatin1Utf8Mojibake(string input)
	{
		if (string.IsNullOrEmpty(input)) return input;
		// 仅当字符串所有字符均在 0..255 范围内且包含 >=0x80 的扩展字节（典型 UTF-8 被按 ISO-8859-1 误解码特征）时尝试还原
		bool hasHighByte = false;
		for (int i = 0; i < input.Length; i++)
		{
			char ch = input[i];
			if (ch > 255) return input; // 已经包含正常 Unicode 中文/符号，无需转换
			if (ch >= 128) hasHighByte = true;
		}
		if (!hasHighByte) return input;

		try
		{
			byte[] rawBytes = new byte[input.Length];
			for (int i = 0; i < input.Length; i++) rawBytes[i] = (byte)input[i];
			var strictUtf8 = new UTF8Encoding(false, true);
			string restored = strictUtf8.GetString(rawBytes);
			if (!string.IsNullOrEmpty(restored)) return restored;
		}
		catch
		{
			// 不是有效的 UTF-8 字节序列，说明原字符串本来就是正常 Latin-1 字符（如单个 é/ç），原样保留
		}
		return input;
	}

	private static bool IsTrustedGoogleDownloadActionUrl(string url)
	{
		if (string.IsNullOrWhiteSpace(url))
			return false;
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps)
			return false;
		string host = (uri.Host ?? string.Empty).TrimEnd('.').ToLowerInvariant();
		return host == "drive.google.com" ||
		       host == "docs.google.com" ||
		       host == "drive.usercontent.google.com" ||
		       host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase);
	}

	private static string SanitizeFileName(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "downloaded_video.mp4";
		string baseName = Path.GetFileName(name.Replace('\\', '/'));
		string invalidChars = Regex.Escape(new string(Path.GetInvalidFileNameChars()));
		string sanitized = Regex.Replace(baseName ?? string.Empty, "[" + invalidChars + "]", "_").Trim('.', ' ');
		if (sanitized.Length > 180)
		{
			string ext = Path.GetExtension(sanitized);
			string stem = Path.GetFileNameWithoutExtension(sanitized);
			sanitized = stem.Substring(0, Math.Max(1, 180 - ext.Length)) + ext;
		}
		string stemOnly = Path.GetFileNameWithoutExtension(sanitized) ?? string.Empty;
		if (Regex.IsMatch(stemOnly, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase))
		{
			sanitized = "_" + sanitized;
		}
		return string.IsNullOrWhiteSpace(sanitized) ? "downloaded_video.mp4" : sanitized;
	}

	private static string SanitizeFolderName(string name)
	{
		if (string.IsNullOrWhiteSpace(name)) return "Videos";
		string invalidChars = Regex.Escape(new string(Path.GetInvalidFileNameChars()));
		string sanitized = Regex.Replace(name, "[" + invalidChars + "]", "_").Trim('.', ' ');
		return string.IsNullOrWhiteSpace(sanitized) ? "Videos" : sanitized;
	}
}
