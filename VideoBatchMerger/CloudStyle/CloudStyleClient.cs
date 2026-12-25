using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VideoBatchMerger.CloudStyle
{
	public static class CloudStyleClient
	{
		public const string BaseUrl = "https://vn-subtitle-cloud.fb-muse-dad32d.workers.dev";
		private const string UserAgentValue = "VideoBatchStudio/10.1.0";

		private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
		private static readonly object PreviewCacheLock = new object();
		private static string _lastPreviewKey = string.Empty;
		private static Dictionary<string, object> _lastPreviewPayload = null;

		static CloudStyleClient()
		{
			try
			{
				ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
			}
			catch { }
		}

		public static string CacheRootDir => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"VideoBatchStudio",
			"CloudStyleCache");

		public static string ItemsCacheDir => Path.Combine(CacheRootDir, "items");
		public static string ElementsCacheDir => Path.Combine(CacheRootDir, "elements");
		public static string FontsCacheDir => Path.Combine(CacheRootDir, "fonts");
		public static string AdventCacheDir => Path.Combine(CacheRootDir, "advent-1");
		public static string KernelsCacheDir => Path.Combine(CacheRootDir, "kernels");
		public static string ActiveKernelManifestPath => Path.Combine(KernelsCacheDir, "active.json");
		public static string BundledKernelDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScriptBatch", "cloud_render", "vk-kernel");

		public static event Action KernelChanged;

		private static void RaiseKernelChanged()
		{
			try { KernelChanged?.Invoke(); } catch { }
		}

		private static bool HasRequiredKernelFiles(string dir)
		{
			if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
			return File.Exists(Path.Combine(dir, "reels-canvas-renderer.js")) &&
				File.Exists(Path.Combine(dir, "reels-overlay.js")) &&
				File.Exists(Path.Combine(dir, "advent-player.js"));
		}

		private static (string Version, int Seq) ReadKernelVersionFile(string dir)
		{
			try
			{
				string verPath = Path.Combine(dir ?? string.Empty, "version.json");
				if (!File.Exists(verPath)) return (string.Empty, 0);
				var d = Json.DeserializeObject(File.ReadAllText(verPath, Encoding.UTF8)) as Dictionary<string, object>;
				return (GetString(d, "engine_version"), GetInt(d, "engine_seq", 0));
			}
			catch
			{
				return (string.Empty, 0);
			}
		}

		/// <summary>
		/// 解析当前生效的云端渲染内核目录：优先使用通过 Ed25519 验签且版本高于内置版的热更新内核，否则自动回落软件内置内核。
		/// </summary>
		public static CloudKernelState GetActiveKernelState()
		{
			string bundledDir = BundledKernelDir;
			var (bundledVer, bundledSeq) = ReadKernelVersionFile(bundledDir);
			var state = new CloudKernelState
			{
				KernelDir = bundledDir,
				EngineVersion = string.IsNullOrWhiteSpace(bundledVer) ? "7.0.2" : bundledVer,
				EngineSeq = bundledSeq > 0 ? bundledSeq : 70002,
				IsHotUpdated = false,
				BundledVersion = string.IsNullOrWhiteSpace(bundledVer) ? "7.0.2" : bundledVer,
				BundledSeq = bundledSeq > 0 ? bundledSeq : 70002
			};

			try
			{
				if (File.Exists(ActiveKernelManifestPath))
				{
					var active = Json.DeserializeObject(File.ReadAllText(ActiveKernelManifestPath, Encoding.UTF8)) as Dictionary<string, object>;
					string relDir = GetString(active, "dir");
					int hotSeq = GetInt(active, "engine_seq", 0);
					string hotVer = GetString(active, "engine_version");
					if (!string.IsNullOrWhiteSpace(relDir) && Regex.IsMatch(relDir, @"^seq_\d+$"))
					{
						string fullHotDir = Path.GetFullPath(Path.Combine(KernelsCacheDir, relDir));
						string rootPrefix = Path.GetFullPath(KernelsCacheDir) + Path.DirectorySeparatorChar;
						if (fullHotDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
							HasRequiredKernelFiles(fullHotDir) &&
							hotSeq >= state.BundledSeq)
						{
							state.KernelDir = fullHotDir;
							state.EngineVersion = string.IsNullOrWhiteSpace(hotVer) ? state.EngineVersion : hotVer;
							state.EngineSeq = hotSeq;
							state.IsHotUpdated = true;
						}
					}
				}
			}
			catch { }

			return state;
		}

		public static CloudRenderRuntimeInfo ResolveRuntimePaths()
		{
			string appDir = AppDomain.CurrentDomain.BaseDirectory;
			string nodeExe = Path.Combine(appDir, "tools", "node", "node.exe");
			string renderScript = Path.Combine(appDir, "ScriptBatch", "cloud_render", "cloud_sub_render.mjs");
			string updaterScript = Path.Combine(appDir, "ScriptBatch", "cloud_render", "cloud_kernel_update.mjs");
			string kernelDir = GetActiveKernelState().KernelDir;
			string canvasDir = Path.Combine(appDir, "tools", "cloud_render");
			string canvasEntry = Path.Combine(canvasDir, "node_modules", "@napi-rs", "canvas", "index.js");

			var info = new CloudRenderRuntimeInfo
			{
				NodeExe = nodeExe,
				RenderScript = renderScript,
				KernelUpdaterScript = updaterScript,
				KernelDir = kernelDir,
				CanvasDir = canvasDir
			};

			if (!File.Exists(nodeExe))
			{
				info.IsReady = false;
				info.MissingHint = "缺少 Node.js 下载辅助组件，请在底部【组件 / 模型】中安装「Node.js 下载辅助组件」。";
				return info;
			}
			if (!File.Exists(renderScript) || !Directory.Exists(kernelDir))
			{
				info.IsReady = false;
				info.MissingHint = "缺少内置云端渲染脚本目录 ScriptBatch/cloud_render，请重新解压完整便携包。";
				return info;
			}
			if (!File.Exists(canvasEntry))
			{
				info.IsReady = false;
				info.MissingHint = "缺少「云端字幕渲染引擎 (@napi-rs/canvas)」，请在底部【组件 / 模型】中一键安装。";
				return info;
			}

			info.IsReady = true;
			info.MissingHint = "已就绪";
			return info;
		}

		private static readonly string OfficialCloudHost = new Uri(BaseUrl).Host;

		private static HttpClient CreateHttpClient(string proxyUrl, int timeoutSec = 30)
		{
			var handler = new HttpClientHandler
			{
				AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
				AllowAutoRedirect = false
			};
			if (!string.IsNullOrWhiteSpace(proxyUrl))
			{
				try
				{
					handler.Proxy = new WebProxy(proxyUrl.Trim());
					handler.UseProxy = true;
				}
				catch { }
			}
			var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(10, timeoutSec)) };
			http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentValue);
			return http;
		}

		private static bool IsSafeCloudUrl(string url)
		{
			if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri))
				return false;
			if (uri.Scheme != Uri.UriSchemeHttps) return false;
			string host = (uri.Host ?? string.Empty).TrimEnd('.').ToLowerInvariant();
			if (string.IsNullOrEmpty(host) || IPAddress.TryParse(host, out _)) return false;
			return string.Equals(host, OfficialCloudHost, StringComparison.OrdinalIgnoreCase)
				|| host.EndsWith(".r2.dev", StringComparison.OrdinalIgnoreCase)
				|| host.EndsWith(".cloudflarestorage.com", StringComparison.OrdinalIgnoreCase)
				|| host == "fonts.gstatic.com"
				|| host == "fonts.googleapis.com";
		}

		private static async Task<HttpResponseMessage> GetSafeCloudResponseAsync(
			HttpClient http,
			string url,
			HttpCompletionOption completion,
			CancellationToken ct)
		{
			string current = url;
			for (int hop = 0; hop <= 5; hop++)
			{
				if (!IsSafeCloudUrl(current))
					throw new InvalidOperationException("安全拦截：拒绝访问非官方云端资源域名。");
				var resp = await http.GetAsync(current, completion, ct).ConfigureAwait(false);
				int code = (int)resp.StatusCode;
				if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
				{
					Uri loc = resp.Headers.Location;
					resp.Dispose();
					if (loc == null || hop == 5)
						throw new InvalidOperationException("云端资源重定向异常。");
					Uri next = loc.IsAbsoluteUri ? loc : new Uri(new Uri(current), loc);
					current = next.AbsoluteUri;
					continue;
				}
				return resp;
			}
			throw new InvalidOperationException("云端资源请求重定向过多。");
		}

		public static async Task<(List<CloudStyleItem> Items, int Total)> SearchItemsAsync(
			string category,
			string query,
			string sort,
			int offset,
			int limit,
			string proxyUrl,
			CancellationToken ct)
		{
			var qParts = new List<string>
			{
				$"limit={Math.Max(1, Math.Min(60, limit))}",
				$"offset={Math.Max(0, offset)}"
			};
			if (!string.IsNullOrWhiteSpace(category) && category != "all")
				qParts.Add("category=" + Uri.EscapeDataString(category));
			if (!string.IsNullOrWhiteSpace(query))
				qParts.Add("q=" + Uri.EscapeDataString(query.Trim()));
			if (!string.IsNullOrWhiteSpace(sort))
				qParts.Add("sort=" + Uri.EscapeDataString(sort));

			string url = $"{BaseUrl}/api/v1/items?{string.Join("&", qParts)}";
			using var http = CreateHttpClient(proxyUrl, 25);
			using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
			string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
			if (!resp.IsSuccessStatusCode)
				throw new InvalidOperationException($"拉取云端样式列表失败 ({(int)resp.StatusCode})。");

			var root = Json.DeserializeObject(body) as Dictionary<string, object>;
			var items = new List<CloudStyleItem>();
			int total = GetInt(root, "total", 0);

			if (root != null && root.TryGetValue("items", out object arrObj) && arrObj is object[] arr)
			{
				foreach (var entry in arr)
				{
					if (entry is Dictionary<string, object> dict)
					{
						items.Add(ParseItem(dict, null));
					}
				}
			}
			return (items, total);
		}

		public static async Task<(CloudStyleItem Item, string CachedJsonPath)> FetchItemDetailAsync(
			string rawCode,
			string proxyUrl,
			CancellationToken ct,
			double? scale = null,
			int? dy = null)
		{
			string code = CloudStyleConfig.NormalizeCode(rawCode);
			if (string.IsNullOrEmpty(code))
				throw new ArgumentException("请输入有效的云端样式编号（如 S-930 / O-001 / C-D4Q9 / E-128）。");

			var qParts = new List<string> { "preview=1" };
			if (scale.HasValue && Math.Abs(scale.Value - 1.0) > 0.005)
				qParts.Add("scale=" + scale.Value.ToString("0.##", CultureInfo.InvariantCulture));
			if (dy.HasValue && dy.Value != 0)
				qParts.Add("dy=" + dy.Value.ToString(CultureInfo.InvariantCulture));
			qParts.Add("_t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

			string url = $"{BaseUrl}/api/v1/items/{Uri.EscapeDataString(code)}?{string.Join("&", qParts)}";
			Directory.CreateDirectory(ItemsCacheDir);
			string safeKey = Regex.Replace($"{code}_{scale?.ToString("0.##", CultureInfo.InvariantCulture) ?? "1"}_{dy ?? 0}", @"[^A-Za-z0-9_.-]", "_");
			string cachePath = Path.Combine(ItemsCacheDir, safeKey + ".json");

			string body;
			try
			{
				using var http = CreateHttpClient(proxyUrl, 25);
				using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
				body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
				if (!resp.IsSuccessStatusCode)
				{
					throw new InvalidOperationException($"云端样式编号 [{code}] 查询失败 ({(int)resp.StatusCode})，请确认编号是否正确。");
				}
				File.WriteAllText(cachePath, body, new UTF8Encoding(false));
			}
			catch when (File.Exists(cachePath) && new FileInfo(cachePath).Length > 20)
			{
				// 离线/网络抖动时回退本地缓存
				body = File.ReadAllText(cachePath, Encoding.UTF8);
			}

			var root = Json.DeserializeObject(body) as Dictionary<string, object>;
			if (root == null || (root.TryGetValue("ok", out object okObj) && okObj is bool okBool && !okBool))
			{
				throw new InvalidOperationException($"未找到云端样式 [{code}]，请检查编号拼写。");
			}
			var itemDict = (root.TryGetValue("item", out object itemObj) ? itemObj as Dictionary<string, object> : null) ?? root;
			var item = ParseItem(itemDict, body);
			item.RemoteEngineVersion = GetString(root, "engine_version");
			item.RemoteEngineSeq = GetInt(root, "engine_seq", 0);
			return (item, cachePath);
		}

		public static async Task<string> EnsureElementWebmAsync(CloudStyleItem item, string proxyUrl, CancellationToken ct)
		{
			if (item == null || !IsSafeCloudUrl(item.WebmAlphaUrl))
				throw new InvalidOperationException($"特效 [{item?.Id}] 缺少有效的 HTTPS 透明视频素材地址。");

			Directory.CreateDirectory(ElementsCacheDir);
			string safeId = Regex.Replace(string.IsNullOrWhiteSpace(item.BaseId) ? item.Id : item.BaseId, @"[^A-Za-z0-9_-]", string.Empty);
			if (string.IsNullOrEmpty(safeId)) safeId = "element";
			string localPath = Path.Combine(ElementsCacheDir, safeId + ".webm");
			if (File.Exists(localPath) && new FileInfo(localPath).Length > 1024)
			{
				return localPath;
			}

			string partPath = localPath + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part";
			try
			{
				using var http = CreateHttpClient(proxyUrl, 120);
				using var resp = await GetSafeCloudResponseAsync(http, item.WebmAlphaUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				resp.EnsureSuccessStatusCode();
				using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
				using (var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
				{
					await src.CopyToAsync(dst, 65536, ct).ConfigureAwait(false);
				}
				if (File.Exists(localPath)) { try { File.Delete(localPath); } catch { } }
				File.Move(partPath, localPath);
				return localPath;
			}
			finally
			{
				try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
			}
		}

		public static string BuildPreviewCacheKey(CloudStyleConfig cfg)
		{
			if (cfg == null || !cfg.HasAnyCloudEffect) return string.Empty;
			int kseq = GetLocalKernelEngineSeq();
			return $"{kseq}|{cfg.UseCloudSubtitle}|{cfg.SubtitleCode}|{cfg.SubtitleScale:0.##}|{cfg.SubtitleDyPercent}|{cfg.ParticleCode}|{cfg.BorderCode}|{cfg.ElementCode}";
		}

		public static void InvalidatePreviewCache()
		{
			lock (PreviewCacheLock)
			{
				_lastPreviewKey = string.Empty;
				_lastPreviewPayload = null;
			}
		}

		/// <summary>
		/// 将用户当前拖拽/滑块调节的实时 FX 坐标、缩放、透明度合并进缓存好的预览载荷（零闪烁、不重载视频）
		/// </summary>
		public static Dictionary<string, object> AttachLiveFxConfig(Dictionary<string, object> cachedPayload, CloudStyleConfig cfg)
		{
			if (cachedPayload == null) return null;
			var copy = new Dictionary<string, object>(cachedPayload);
			if (cfg == null) return copy;

			if (copy.TryGetValue("fx", out object fxObj) && fxObj is List<Dictionary<string, object>> origList)
			{
				var updated = new List<Dictionary<string, object>>(origList.Count);
				foreach (var fx in origList)
				{
					var itemCopy = new Dictionary<string, object>(fx);
					string slot = itemCopy.TryGetValue("slot", out object so) ? (so?.ToString() ?? string.Empty) : string.Empty;
					if (string.Equals(slot, "particle", StringComparison.OrdinalIgnoreCase))
					{
						itemCopy["xPercent"] = cfg.ParticleXPercent;
						itemCopy["yPercent"] = cfg.ParticleYPercent;
						itemCopy["scalePct"] = Math.Max(40, Math.Min(140, cfg.ParticleScalePercent <= 0 ? 100 : cfg.ParticleScalePercent));
						itemCopy["opacityPct"] = Math.Max(10, Math.Min(100, cfg.ParticleOpacityPercent <= 0 ? 100 : cfg.ParticleOpacityPercent));
					}
					else if (string.Equals(slot, "border", StringComparison.OrdinalIgnoreCase))
					{
						itemCopy["scalePct"] = Math.Max(75, Math.Min(120, cfg.BorderScalePercent <= 0 ? 100 : cfg.BorderScalePercent));
						itemCopy["opacityPct"] = Math.Max(10, Math.Min(100, cfg.BorderOpacityPercent <= 0 ? 100 : cfg.BorderOpacityPercent));
					}
					else if (string.Equals(slot, "element", StringComparison.OrdinalIgnoreCase))
					{
						itemCopy["pos"] = cfg.ElementPosition;
						itemCopy["xPercent"] = cfg.ElementXPercent;
						itemCopy["yPercent"] = cfg.ElementYPercent;
						itemCopy["scalePct"] = Math.Max(10, Math.Min(100, cfg.ElementScalePercent <= 0 ? 30 : cfg.ElementScalePercent));
						itemCopy["opacityPct"] = Math.Max(10, Math.Min(100, cfg.ElementOpacityPercent <= 0 ? 100 : cfg.ElementOpacityPercent));
					}
					updated.Add(itemCopy);
				}
				copy["fx"] = updated;
			}
			return copy;
		}

		public static bool TryGetCachedPreviewPayload(CloudStyleConfig cfg, out Dictionary<string, object> payload)
		{
			payload = null;
			if (cfg == null || !cfg.HasAnyCloudEffect) return true;
			string key = BuildPreviewCacheKey(cfg);
			lock (PreviewCacheLock)
			{
				if (_lastPreviewPayload != null && string.Equals(_lastPreviewKey, key, StringComparison.Ordinal))
				{
					payload = _lastPreviewPayload;
					return true;
				}
			}
			return false;
		}

		public static async Task<Dictionary<string, object>> PreparePreviewPayloadAsync(
			CloudStyleConfig cfg,
			string proxyUrl,
			CancellationToken ct)
		{
			if (cfg == null || !cfg.HasAnyCloudEffect)
			{
				lock (PreviewCacheLock) { _lastPreviewKey = string.Empty; _lastPreviewPayload = null; }
				return null;
			}

			string key = BuildPreviewCacheKey(cfg);
			var fonts = new List<Dictionary<string, object>>();
			var fxList = new List<Dictionary<string, object>>();
			Dictionary<string, object> itemDict = null;

			if (cfg.HasCloudSubtitle)
			{
				var (item, _) = await FetchItemDetailAsync(cfg.SubtitleCode, proxyUrl, ct, cfg.SubtitleScale, cfg.SubtitleDyPercent).ConfigureAwait(false);
				if (!string.IsNullOrWhiteSpace(item.RawApiJson))
				{
					var root = Json.DeserializeObject(item.RawApiJson) as Dictionary<string, object>;
					itemDict = (root != null && root.TryGetValue("item", out object io) ? io as Dictionary<string, object> : null) ?? root;
				}

				if (itemDict != null && itemDict.TryGetValue("assets", out object ao) && ao is Dictionary<string, object> assets)
				{
					Directory.CreateDirectory(FontsCacheDir);
					var fontEntries = new List<Dictionary<string, object>>();
					if (assets.TryGetValue("required_fonts", out object rfo) && rfo is object[] rfArr)
					{
						foreach (var entry in rfArr)
						{
							if (entry is Dictionary<string, object> fd) fontEntries.Add(fd);
						}
					}
					if (assets.TryGetValue("emoji_fallback_font", out object efo) && efo is Dictionary<string, object> emojiFd)
					{
						fontEntries.Add(emojiFd);
					}

					foreach (var fd in fontEntries)
					{
						string fam = GetString(fd, "family");
						string url = GetString(fd, "url");
						string file = GetString(fd, "file");
						if (!IsSafeCloudUrl(url)) continue;
						if (string.IsNullOrWhiteSpace(file))
						{
							try { file = Path.GetFileName(new Uri(url).AbsolutePath); } catch { file = "font.ttf"; }
						}
						string safeFile = Regex.Replace(Path.GetFileName(file), @"[^A-Za-z0-9_.\-]", "_");
						if (string.IsNullOrWhiteSpace(safeFile)) continue;
						string localTtf = Path.Combine(FontsCacheDir, safeFile);
						if (!File.Exists(localTtf) || new FileInfo(localTtf).Length < 256)
						{
							string part = localTtf + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part";
							try
							{
								using var http = CreateHttpClient(proxyUrl, 45);
								using var fresp = await GetSafeCloudResponseAsync(http, url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
								fresp.EnsureSuccessStatusCode();
								byte[] bytes = await fresp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
								File.WriteAllBytes(part, bytes);
								if (File.Exists(localTtf)) { try { File.Delete(localTtf); } catch { } }
								File.Move(part, localTtf);
							}
							catch
							{
								try { if (File.Exists(part)) File.Delete(part); } catch { }
							}
						}
						if (File.Exists(localTtf) && !string.IsNullOrWhiteSpace(fam))
						{
							string fontLocalUrl = "https://app-cloud-cache.local/fonts/" + Uri.EscapeDataString(safeFile);
							fonts.Add(new Dictionary<string, object>
							{
								["family"] = fam,
								["url"] = fontLocalUrl
							});
							// advent-1 引擎默认引用 "BeVietnamPro-Bold" 家族名，补注册别名确保首帧命中
							if (string.Equals(safeFile, "BeVietnamPro-Bold.ttf", StringComparison.OrdinalIgnoreCase) &&
								!string.Equals(fam, "BeVietnamPro-Bold", StringComparison.OrdinalIgnoreCase))
							{
								fonts.Add(new Dictionary<string, object>
								{
									["family"] = "BeVietnamPro-Bold",
									["url"] = fontLocalUrl
								});
							}
						}
					}
				}

				if (item.IsAdventCanvas)
				{
					await EnsureAdventMediaCachedAsync(item, proxyUrl, ct).ConfigureAwait(false);
				}
			}

			if (cfg.HasAnyCloudFx)
			{
				var overlays = await CloudStyleRenderEngine.PrepareCloudFxOverlaysAsync(cfg, proxyUrl, null, ct).ConfigureAwait(false);
				foreach (var ov in overlays)
				{
					if (string.IsNullOrWhiteSpace(ov.FilePath) || !File.Exists(ov.FilePath)) continue;
					string fileName = Path.GetFileName(ov.FilePath);
					fxList.Add(new Dictionary<string, object>
					{
						["slot"] = ov.Slot,
						["code"] = ov.Code,
						["url"] = "https://app-cloud-cache.local/elements/" + Uri.EscapeDataString(fileName),
						["mode"] = ov.Mode,
						["pos"] = ov.Position,
						["xPercent"] = ov.XPercent,
						["yPercent"] = ov.YPercent,
						["scalePct"] = ov.ScalePercent,
						["opacityPct"] = ov.OpacityPercent
					});
				}
			}

			var activeKernel = GetActiveKernelState();
			var result = new Dictionary<string, object>
			{
				["key"] = key,
				["enabled"] = cfg.HasCloudSubtitle,
				["code"] = cfg.SubtitleCode ?? string.Empty,
				["scale"] = cfg.SubtitleScale,
				["dy"] = cfg.SubtitleDyPercent,
				["kernelSeq"] = activeKernel.EngineSeq,
				["kernelVersion"] = activeKernel.EngineVersion ?? string.Empty,
				["item"] = itemDict,
				["fonts"] = fonts,
				["fx"] = fxList,
				["adventCacheBase"] = "https://app-cloud-cache.local/advent-1/",
				["fontsCacheBase"] = "https://app-cloud-cache.local/fonts/"
			};

			lock (PreviewCacheLock)
			{
				_lastPreviewKey = key;
				_lastPreviewPayload = result;
			}
			return result;
		}

		public static int GetLocalKernelEngineSeq()
		{
			return GetActiveKernelState().EngineSeq;
		}

		public static async Task<CloudKernelRemoteInfo> CheckLatestKernelAsync(string proxyUrl, CancellationToken ct)
		{
			string url = $"{BaseUrl}/api/v1/engine/latest?_t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
			using var http = CreateHttpClient(proxyUrl, 15);
			using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
			string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
			if (!resp.IsSuccessStatusCode)
				throw new InvalidOperationException($"检查云端内核版本失败 ({(int)resp.StatusCode})。");

			var root = Json.DeserializeObject(body) as Dictionary<string, object>;
			if (root == null || !GetBool(root, "ok", true))
				throw new InvalidOperationException("云端内核版本清单响应无效。");

			string rawBundleUrl = GetString(root, "bundle_url");
			if (string.IsNullOrWhiteSpace(rawBundleUrl))
			{
				string bp = GetString(root, "bundle_path");
				rawBundleUrl = string.IsNullOrWhiteSpace(bp) ? $"{BaseUrl}/releases/kernel-bundle.json" : $"{BaseUrl}/{bp.TrimStart('/')}";
			}

			return new CloudKernelRemoteInfo
			{
				EngineVersion = GetString(root, "engine_version"),
				EngineSeq = GetInt(root, "engine_seq", 0),
				BundleUrl = rawBundleUrl,
				Sha256 = GetString(root, "sha256"),
				Ed25519Sig = GetString(root, "ed25519_sig"),
				RawManifestJson = body
			};
		}

		/// <summary>
		/// 下载云端官方内核包，交由本地 Node.js 执行 Ed25519 验签 + SHA-256 校验 + 防回滚 + VM 自检后原子切换生效。
		/// </summary>
		public static async Task<(bool Updated, CloudKernelState ActiveState, string Message)> UpdateKernelWithVerificationAsync(
			string proxyUrl,
			Action<string> statusCallback,
			CancellationToken ct,
			bool allowSameSeq = false)
		{
			var rt = ResolveRuntimePaths();
			if (!File.Exists(rt.NodeExe))
				throw new InvalidOperationException("缺少 Node.js 组件，请先在底部【组件 / 模型】中安装「Node.js 下载辅助组件」。");
			if (!File.Exists(rt.KernelUpdaterScript))
				throw new InvalidOperationException("缺少内核验签脚本 ScriptBatch/cloud_render/cloud_kernel_update.mjs。");

			var curState = GetActiveKernelState();
			statusCallback?.Invoke("🔍 正在检查云端官方最新渲染内核清单...");
			var remote = await CheckLatestKernelAsync(proxyUrl, ct).ConfigureAwait(false);
			if (remote.EngineSeq <= 0 || string.IsNullOrWhiteSpace(remote.EngineVersion))
				throw new InvalidOperationException("云端未返回有效的内核版本信息。");

			if (!allowSameSeq && remote.EngineSeq <= curState.EngineSeq)
			{
				return (false, curState, $"当前内核 v{curState.EngineVersion} 已是最新版，无需更新。");
			}

			// 严格限制仅从官方 HTTPS 同源域名下载内核包
			if (!Uri.TryCreate(remote.BundleUrl, UriKind.Absolute, out Uri bundleUri) ||
				bundleUri.Scheme != Uri.UriSchemeHttps ||
				!string.Equals(bundleUri.Host, new Uri(BaseUrl).Host, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("安全拦截：内核包地址不在官方 HTTPS 域名白名单内。");
			}

			string stagingDir = Path.Combine(KernelsCacheDir, "_staging");
			Directory.CreateDirectory(stagingDir);
			string stamp = Guid.NewGuid().ToString("N").Substring(0, 8);
			string manifestPath = Path.Combine(stagingDir, $"manifest_{stamp}.json");
			string bundlePath = Path.Combine(stagingDir, $"bundle_{stamp}.json");

			try
			{
				File.WriteAllText(manifestPath, remote.RawManifestJson, new UTF8Encoding(false));
				statusCallback?.Invoke($"⬇️ 正在下载云端内核包 v{remote.EngineVersion}...");
				using (var http = CreateHttpClient(proxyUrl, 60))
				using (var resp = await GetSafeCloudResponseAsync(http, remote.BundleUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
				{
					resp.EnsureSuccessStatusCode();
					using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
					using (var dst = new FileStream(bundlePath, FileMode.Create, FileAccess.Write, FileShare.None))
					{
						await src.CopyToAsync(dst, 65536, ct).ConfigureAwait(false);
					}
				}

				statusCallback?.Invoke($"🔐 正在执行 Ed25519 官方验签、SHA-256 校验与沙箱自检...");
				var psi = new System.Diagnostics.ProcessStartInfo
				{
					FileName = rt.NodeExe,
					Arguments = $"{ScriptBatch.ScriptBatchComposer.QuoteArg(rt.KernelUpdaterScript)} --manifest-json {ScriptBatch.ScriptBatchComposer.QuoteArg(manifestPath)} --bundle-json {ScriptBatch.ScriptBatchComposer.QuoteArg(bundlePath)} --cache-dir {ScriptBatch.ScriptBatchComposer.QuoteArg(CacheRootDir)} --current-seq {curState.EngineSeq}" + (allowSameSeq ? " --allow-same-seq" : ""),
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					StandardOutputEncoding = Encoding.UTF8,
					StandardErrorEncoding = Encoding.UTF8
				};

				string stdout;
				string stderr;
				int exitCode;
				using (var proc = System.Diagnostics.Process.Start(psi))
				{
					if (proc == null) throw new InvalidOperationException("无法启动 Node.js 内核验签进程。");
					var outTask = proc.StandardOutput.ReadToEndAsync();
					var errTask = proc.StandardError.ReadToEndAsync();
					await Task.Run(() => proc.WaitForExit(30000), ct).ConfigureAwait(false);
					if (!proc.HasExited)
					{
						try { proc.Kill(); } catch { }
						throw new TimeoutException("内核验签与自检超时（>30秒）。");
					}
					stdout = await outTask.ConfigureAwait(false);
					stderr = await errTask.ConfigureAwait(false);
					exitCode = proc.ExitCode;
				}

				if (exitCode != 0)
				{
					string errMsg = ExtractUpdaterError(stderr, stdout);
					throw new InvalidOperationException(errMsg);
				}

				InvalidatePreviewCache();
				var newState = GetActiveKernelState();
				RaiseKernelChanged();
				return (true, newState, $"✅ 已通过 Ed25519 官方验签与自检，渲染内核已热更新至 v{newState.EngineVersion}！");
			}
			finally
			{
				try { if (File.Exists(manifestPath)) File.Delete(manifestPath); } catch { }
				try { if (File.Exists(bundlePath)) File.Delete(bundlePath); } catch { }
			}
		}

		/// <summary>
		/// 一键回退到软件随包自带的稳定版渲染内核（零风险秒切）。
		/// </summary>
		public static CloudKernelState RollbackToBundledKernel()
		{
			try
			{
				if (File.Exists(ActiveKernelManifestPath))
					File.Delete(ActiveKernelManifestPath);
			}
			catch { }
			InvalidatePreviewCache();
			var state = GetActiveKernelState();
			RaiseKernelChanged();
			return state;
		}

		private static string ExtractUpdaterError(string stderr, string stdout)
		{
			foreach (string raw in new[] { stderr, stdout })
			{
				if (string.IsNullOrWhiteSpace(raw)) continue;
				string trimmed = raw.Trim();
				try
				{
					var d = Json.DeserializeObject(trimmed) as Dictionary<string, object>;
					string e = GetString(d, "error");
					if (!string.IsNullOrWhiteSpace(e)) return e;
				}
				catch { }
			}
			string fallback = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout?.Trim();
			return string.IsNullOrWhiteSpace(fallback) ? "内核更新验签失败。" : fallback;
		}

		private static async Task EnsureAdventMediaCachedAsync(CloudStyleItem item, string proxyUrl, CancellationToken ct)
		{
			if (item == null) return;
			string subEng = (item.StyleSubEngine ?? string.Empty).Trim();
			string sel = (item.StyleSelection ?? string.Empty).Trim().ToUpperInvariant();
			if (string.IsNullOrEmpty(sel)) return;

			// v7.0.2+ noel-type / noel-family (DN*/RN*) 为纯矢量 Canvas 渲染，无需下载 Advent 精灵图，仅依赖 required_fonts
			if (string.Equals(subEng, "noel-type", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(subEng, "noel-family", StringComparison.OrdinalIgnoreCase) ||
				sel.StartsWith("DN", StringComparison.Ordinal) ||
				sel.StartsWith("RN", StringComparison.Ordinal))
			{
				return;
			}

			var relFiles = new List<string>();
			char key = sel[0];
			if (key == 'B')
			{
				for (int i = 0; i < 120; i++)
					relFiles.Add($"b/{i:D3}.webp");
			}
			else if (key == 'C')
			{
				relFiles.Add("mary-blessing.png");
				relFiles.Add("mary-prayer.png");
				// v7.0.2 字幕组合 C01~C10 引入多字体混排，预缓存到本地字体目录避免 WebView2 跨域受限
				await EnsureComboFontsCachedAsync(proxyUrl, ct).ConfigureAwait(false);
			}
			else
			{
				relFiles.Add("noel.png");
				relFiles.Add("holy.png");
				relFiles.Add("crest.png");
			}

			Directory.CreateDirectory(AdventCacheDir);
			using var sem = new SemaphoreSlim(10);
			using var http = CreateHttpClient(proxyUrl, 45);
			var tasks = new List<Task>();
			foreach (string rel in relFiles)
			{
				string cleanRel = rel.Replace('\\', '/').TrimStart('/');
				string localPath = Path.GetFullPath(Path.Combine(AdventCacheDir, cleanRel.Replace('/', Path.DirectorySeparatorChar)));
				if (!localPath.StartsWith(Path.GetFullPath(AdventCacheDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
					continue;
				if (File.Exists(localPath) && new FileInfo(localPath).Length > 64)
					continue;

				tasks.Add(Task.Run(async () =>
				{
					await sem.WaitAsync(ct).ConfigureAwait(false);
					string part = localPath + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part";
					try
					{
						Directory.CreateDirectory(Path.GetDirectoryName(localPath));
						string url = $"{BaseUrl}/advent/{Uri.EscapeUriString(cleanRel)}";
						byte[] data = await http.GetByteArrayAsync(url).ConfigureAwait(false);
						if (data != null && data.Length > 32)
						{
							File.WriteAllBytes(part, data);
							if (File.Exists(localPath)) { try { File.Delete(localPath); } catch { } }
							File.Move(part, localPath);
						}
					}
					catch
					{
						try { if (File.Exists(part)) File.Delete(part); } catch { }
					}
					finally
					{
						sem.Release();
					}
				}, ct));
			}
			if (tasks.Count > 0)
			{
				await Task.WhenAll(tasks).ConfigureAwait(false);
			}
		}

		private static async Task EnsureComboFontsCachedAsync(string proxyUrl, CancellationToken ct)
		{
			string[] comboFonts =
			{
				"DancingScript-VariableFont_wght.ttf",
				"Lora-Bold.ttf",
				"Montserrat-Bold.ttf",
				"Anton-Regular.ttf",
				"Lobster-Regular.ttf"
			};
			Directory.CreateDirectory(FontsCacheDir);
			using var http = CreateHttpClient(proxyUrl, 30);
			foreach (string fname in comboFonts)
			{
				string localTtf = Path.Combine(FontsCacheDir, fname);
				if (File.Exists(localTtf) && new FileInfo(localTtf).Length > 256) continue;
				string part = localTtf + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part";
				try
				{
					byte[] bytes = await http.GetByteArrayAsync($"{BaseUrl}/r2/fonts/{Uri.EscapeDataString(fname)}").ConfigureAwait(false);
					if (bytes != null && bytes.Length > 256)
					{
						File.WriteAllBytes(part, bytes);
						if (File.Exists(localTtf)) { try { File.Delete(localTtf); } catch { } }
						File.Move(part, localTtf);
					}
				}
				catch
				{
					try { if (File.Exists(part)) File.Delete(part); } catch { }
				}
			}
		}

		private static CloudStyleItem ParseItem(Dictionary<string, object> d, string rawJson)
		{
			var item = new CloudStyleItem
			{
				Id = GetString(d, "id"),
				BaseId = GetString(d, "base_id"),
				Title = GetString(d, "title"),
				Category = GetString(d, "category"),
				Kind = GetString(d, "kind"),
				RenderMode = GetString(d, "render_mode"),
				UsageMode = GetString(d, "usage_mode"),
				FontFamily = GetString(d, "font_family"),
				DownloadsTotal = GetInt(d, "downloads_total", 0),
				FfmpegOverlayFilter = GetString(d, "ffmpeg_overlay_filter"),
				RawApiJson = rawJson ?? string.Empty
			};
			if (string.IsNullOrWhiteSpace(item.BaseId)) item.BaseId = item.Id;
			if (string.IsNullOrWhiteSpace(item.Title)) item.Title = GetString(d, "name");

			if (d != null && d.TryGetValue("assets", out object assetsObj) && assetsObj is Dictionary<string, object> assets)
			{
				item.WebmAlphaUrl = GetString(assets, "webm_alpha_url");
				item.PosterUrl = GetString(assets, "poster_url");
			}
			if (d != null && d.TryGetValue("style", out object styleObj) && styleObj is Dictionary<string, object> style)
			{
				item.StyleEngine = GetString(style, "engine");
				item.StyleSubEngine = GetString(style, "sub_engine");
				item.StyleSelection = GetString(style, "selection");
			}
			return item;
		}

		private static string GetString(Dictionary<string, object> d, string key)
		{
			if (d != null && d.TryGetValue(key, out object v) && v != null) return v.ToString();
			return string.Empty;
		}

		private static int GetInt(Dictionary<string, object> d, string key, int fallback)
		{
			if (d != null && d.TryGetValue(key, out object v) && v != null && int.TryParse(v.ToString(), out int n)) return n;
			return fallback;
		}

		private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
		{
			if (d != null && d.TryGetValue(key, out object v) && v != null &&
				double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
				return n;
			return fallback;
		}

		private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
		{
			if (d != null && d.TryGetValue(key, out object v) && v != null)
			{
				if (v is bool b) return b;
				if (bool.TryParse(v.ToString(), out bool parsed)) return parsed;
				if (v.ToString() == "1") return true;
				if (v.ToString() == "0") return false;
			}
			return fallback;
		}

		/// <summary>
		/// 选中云端字幕样式时，提取它的原始字体/字号/颜色/描边/位置并同步到本软件参数，
		/// 既保证初始画面 100% 忠实还原原版特效，又让后续任意微调精确生效。
		/// </summary>
		public static void ApplyCloudItemBaselineToSettings(CloudStyleItem item, ScriptBatch.ScriptBatchSettings settings)
		{
			if (item == null || settings == null) return;
			var cfg = settings.CloudStyle ?? (settings.CloudStyle = new CloudStyleConfig());

			string font = item.FontFamily ?? string.Empty;
			int fontSize = 86;
			bool bold = true;
			bool italic = false;
			string textColor = "#FFFFFF";
			string strokeColor = "#000000";
			float strokeWidth = 4f;
			string highColor = "#FFFF00";
			string boxColor = "#D60000";
			int boxOpacity = 90;
			int posYPercent = 75;
			int offsetX = 0;

			try
			{
				if (!string.IsNullOrWhiteSpace(item.RawApiJson))
				{
					var root = Json.DeserializeObject(item.RawApiJson) as Dictionary<string, object>;
					var itemDict = (root != null && root.TryGetValue("item", out object io) ? io as Dictionary<string, object> : null) ?? root;
					var style = itemDict != null && itemDict.TryGetValue("style", out object so) ? so as Dictionary<string, object> : null;
					var raw = style != null && style.TryGetValue("raw_style_params", out object rpo) ? rpo as Dictionary<string, object> : null;
					var typo = style != null && style.TryGetValue("typography", out object tpo) ? tpo as Dictionary<string, object> : null;

					if (raw != null)
					{
						string rf = GetString(raw, "font_family");
						if (!string.IsNullOrWhiteSpace(rf)) font = rf;
						else if (typo != null && !string.IsNullOrWhiteSpace(GetString(typo, "font_family"))) font = GetString(typo, "font_family");

						double fs = GetDouble(raw, "fontsize", GetDouble(typo, "fontsize_1080p", 86));
						fontSize = Math.Max(24, Math.Min(160, (int)Math.Round(fs)));
						bold = GetBool(raw, "bold", GetInt(raw, "font_weight", 700) >= 600);
						italic = GetBool(raw, "italic", false);

						string tc = GetString(raw, "color_text");
						if (!string.IsNullOrWhiteSpace(tc)) textColor = NormalizeHexOrKeep(tc, textColor);

						bool useStroke = GetBool(raw, "use_stroke", GetBool(raw, "stroke", true));
						string sc = GetString(raw, "color_outline");
						if (string.IsNullOrWhiteSpace(sc)) sc = GetString(raw, "stroke_color");
						if (!string.IsNullOrWhiteSpace(sc)) strokeColor = NormalizeHexOrKeep(sc, strokeColor);
						double sw = GetDouble(raw, "border_width", GetDouble(raw, "stroke_width", useStroke ? 4 : 0));
						strokeWidth = useStroke ? (float)Math.Max(0, Math.Min(40, sw)) : 0f;

						string hc = GetString(raw, "color_high");
						if (!string.IsNullOrWhiteSpace(hc)) highColor = NormalizeHexOrKeep(hc, highColor);

						string bc = GetString(raw, "color_high_bg");
						if (string.IsNullOrWhiteSpace(bc)) bc = GetString(raw, "color_bg");
						if (!string.IsNullOrWhiteSpace(bc)) boxColor = NormalizeHexOrKeep(bc, boxColor);
						double bo = GetDouble(raw, "opacity_bg", 220);
						boxOpacity = bo > 1.0 ? (int)Math.Max(10, Math.Min(100, Math.Round(bo / 2.55))) : (int)Math.Max(10, Math.Min(100, Math.Round(bo * 100)));

						double py = GetDouble(raw, "pos_y", 0.75);
						if (py > 1.5) py = py / 1920.0;
						posYPercent = Math.Max(15, Math.Min(88, (int)Math.Round(py * 100.0)));
					}
					else if (style != null && string.Equals(GetString(style, "engine"), "advent-1", StringComparison.OrdinalIgnoreCase))
					{
						if (typo != null && !string.IsNullOrWhiteSpace(GetString(typo, "font_family")))
							font = GetString(typo, "font_family");
						if (string.IsNullOrWhiteSpace(font)) font = "Be Vietnam Pro";
						double fs = GetDouble(typo, "fontsize_1080p", 84);
						fontSize = Math.Max(24, Math.Min(160, (int)Math.Round(fs)));
						bold = GetBool(typo, "bold", true);
						italic = GetBool(typo, "italic", false);

						var colors = style.TryGetValue("colors", out object co) ? co as Dictionary<string, object> : null;
						textColor = NormalizeHexOrKeep(GetString(colors, "text"), "#FFFFFF");
						highColor = NormalizeHexOrKeep(GetString(colors, "highlight"), "#FFFF00");
						strokeColor = NormalizeHexOrKeep(GetString(colors, "outline"), "#000000");
						strokeWidth = (float)Math.Max(0, Math.Min(40, GetDouble(colors, "outline_width_px", 4)));
						boxColor = NormalizeHexOrKeep(GetString(colors, "box_bg"), "#181818");
						double bo = GetDouble(colors, "box_opacity_0_255", 217);
						boxOpacity = bo > 1.0 ? (int)Math.Max(10, Math.Min(100, Math.Round(bo / 2.55))) : (int)Math.Max(10, Math.Min(100, Math.Round(bo * 100)));

						var layout = style.TryGetValue("layout", out object lyo) ? lyo as Dictionary<string, object> : null;
						double py = GetDouble(layout, "pos_y_norm", 0.533);
						posYPercent = Math.Max(15, Math.Min(88, (int)Math.Round(py * 100.0)));
					}
					else if (style != null && style.TryGetValue("layers", out object lo) && lo is object[] layers)
					{
						foreach (var lObj in layers)
						{
							if (!(lObj is Dictionary<string, object> lay)) continue;
							if (GetBool(lay, "fixed_text", false)) continue;
							string lf = GetString(lay, "font_family");
							if (!string.IsNullOrWhiteSpace(lf)) font = lf;
							fontSize = Math.Max(24, Math.Min(160, (int)Math.Round(GetDouble(lay, "fontsize", 64))));
							string lc = GetString(lay, "color");
							if (!string.IsNullOrWhiteSpace(lc)) textColor = NormalizeHexOrKeep(lc, textColor);
							bool ls = GetBool(lay, "use_stroke", true);
							string lsc = GetString(lay, "stroke_color");
							if (!string.IsNullOrWhiteSpace(lsc)) strokeColor = NormalizeHexOrKeep(lsc, strokeColor);
							strokeWidth = ls ? (float)Math.Max(0, Math.Min(40, GetDouble(lay, "stroke_width", 4))) : 0f;
							double ly = GetDouble(lay, "y", 960);
							double lh = GetDouble(lay, "h", 400);
							double centerY = ly > 1.5 ? (ly + lh * 0.5) / 1920.0 : ly;
							posYPercent = Math.Max(15, Math.Min(88, (int)Math.Round(centerY * 100.0)));
							break;
						}
					}
				}
			}
			catch { }

			cfg.HasBaseline = true;
			cfg.BaseFontFamily = font;
			cfg.BaseFontSize = fontSize;
			cfg.BaseBold = bold;
			cfg.BaseItalic = italic;
			cfg.BaseTextColorHex = textColor;
			cfg.BaseStrokeColorHex = strokeColor;
			cfg.BaseStrokeWidth = strokeWidth;
			cfg.BaseHighlightTextColorHex = highColor;
			cfg.BaseHighlightBoxColorHex = boxColor;
			cfg.BaseHighlightBoxOpacity = boxOpacity;
			cfg.BaseVerticalPercent = posYPercent;
			cfg.BaseOffsetX = offsetX;

			// 同步写入软件当前控件参数，方便用户直观微调
			if (!string.IsNullOrWhiteSpace(font)) settings.SubtitleFontFamily = font;
			settings.SubtitleFontSize = fontSize;
			settings.SubtitleBold = bold;
			settings.SubtitleItalic = italic;
			settings.SubtitleColorHex = textColor;
			settings.SubtitleStrokeColorHex = strokeColor;
			settings.SubtitleStrokeWidth = strokeWidth;
			settings.SubtitleHighlightTextColorHex = highColor;
			settings.SubtitleHighlightBoxColorHex = boxColor;
			settings.SubtitleHighlightBoxOpacity = boxOpacity;
			settings.SubtitleVerticalPercent = posYPercent;
			settings.SubtitleOffsetX = offsetX;
		}

		/// <summary>
		/// 计算用户在软件中对云端字幕做的二次调节差量（供 60FPS 实时预览与最终 Skia 渲染共用）
		/// </summary>
		public static Dictionary<string, object> BuildUserOverridesDict(ScriptBatch.ScriptBatchSettings settings)
		{
			var ov = new Dictionary<string, object>();
			if (settings == null || settings.CloudStyle == null || !settings.CloudStyle.HasCloudSubtitle)
				return ov;

			var cfg = settings.CloudStyle;
			if (cfg.HasBaseline)
			{
				if (!string.IsNullOrWhiteSpace(settings.SubtitleFontFamily) &&
					!string.Equals(settings.SubtitleFontFamily.Trim(), cfg.BaseFontFamily.Trim(), StringComparison.OrdinalIgnoreCase))
				{
					ov["fontFamily"] = settings.SubtitleFontFamily.Trim();
				}
				if (settings.SubtitleFontSize != cfg.BaseFontSize)
				{
					ov["fontSize"] = settings.SubtitleFontSize;
					ov["fontSizeRatio"] = Math.Round(settings.SubtitleFontSize / (double)Math.Max(16, cfg.BaseFontSize), 3);
				}
				if (settings.SubtitleBold != cfg.BaseBold)
					ov["bold"] = settings.SubtitleBold;
				if (settings.SubtitleItalic != cfg.BaseItalic)
					ov["italic"] = settings.SubtitleItalic;

				string curTextHex = ScriptBatch.ScriptBatchSettings.NormalizeToHtmlHex(settings.SubtitleColorHex, System.Drawing.Color.White);
				if (!string.Equals(curTextHex, cfg.BaseTextColorHex, StringComparison.OrdinalIgnoreCase))
					ov["textColor"] = curTextHex;

				if (settings.SubtitleTextOpacity < 100)
					ov["textOpacity"] = Math.Max(10, Math.Min(100, settings.SubtitleTextOpacity));

				string curStrokeHex = ScriptBatch.ScriptBatchSettings.NormalizeToHtmlHex(settings.SubtitleStrokeColorHex, System.Drawing.Color.Black);
				if (!string.Equals(curStrokeHex, cfg.BaseStrokeColorHex, StringComparison.OrdinalIgnoreCase))
					ov["strokeColor"] = curStrokeHex;

				if (Math.Abs(settings.SubtitleStrokeWidth - cfg.BaseStrokeWidth) > 0.15f)
					ov["strokeWidth"] = Math.Round(settings.SubtitleStrokeWidth, 1);

				string curHighHex = ScriptBatch.ScriptBatchSettings.NormalizeToHtmlHex(settings.SubtitleHighlightTextColorHex, System.Drawing.Color.Yellow);
				if (!string.Equals(curHighHex, cfg.BaseHighlightTextColorHex, StringComparison.OrdinalIgnoreCase))
					ov["highlightTextColor"] = curHighHex;

				string curBoxHex = ScriptBatch.ScriptBatchSettings.NormalizeToHtmlHex(settings.SubtitleHighlightBoxColorHex, System.Drawing.Color.Red);
				if (!string.Equals(curBoxHex, cfg.BaseHighlightBoxColorHex, StringComparison.OrdinalIgnoreCase))
					ov["highlightBoxColor"] = curBoxHex;

				if (settings.SubtitleHighlightBoxOpacity != cfg.BaseHighlightBoxOpacity)
					ov["highlightBoxOpacity"] = Math.Max(10, Math.Min(100, settings.SubtitleHighlightBoxOpacity));

				if (settings.SubtitleVerticalPercent != cfg.BaseVerticalPercent)
				{
					ov["posYPercent"] = Math.Max(12, Math.Min(90, settings.SubtitleVerticalPercent));
					ov["basePosYPercent"] = cfg.BaseVerticalPercent;
				}
				if (settings.SubtitleOffsetX != cfg.BaseOffsetX)
				{
					ov["offsetX"] = Math.Max(-450, Math.Min(450, settings.SubtitleOffsetX));
				}
			}
			else
			{
				// 兼容旧配置（无基准值时至少保证位置拖拽与字号缩放立即生效）
				ov["posYPercent"] = Math.Max(12, Math.Min(90, settings.SubtitleVerticalPercent));
				ov["basePosYPercent"] = 75;
				if (settings.SubtitleOffsetX != 0)
					ov["offsetX"] = Math.Max(-450, Math.Min(450, settings.SubtitleOffsetX));
			}

			if (settings.SubtitleUppercase)
				ov["uppercase"] = true;

			// 默认关闭云端字幕自带的全局暗化黑蒙版，保护源视频原始亮度
			ov["disableGlobalMask"] = !cfg.EnableGlobalMask;

			return ov;
		}

		private static string NormalizeHexOrKeep(string raw, string fallback)
		{
			if (string.IsNullOrWhiteSpace(raw)) return fallback;
			string s = raw.Trim();
			if (s.StartsWith("#") && (s.Length == 7 || s.Length == 9))
				return s.Length == 7 ? s.ToUpperInvariant() : ("#" + s.Substring(1, 6)).ToUpperInvariant();
			return ScriptBatch.ScriptBatchSettings.NormalizeToHtmlHex(s, ScriptBatch.ScriptBatchSettings.ParseToColor(fallback, System.Drawing.Color.White));
		}
	}
}
