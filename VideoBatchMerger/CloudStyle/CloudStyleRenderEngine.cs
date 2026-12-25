using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using VideoBatchMerger.ScriptBatch;

namespace VideoBatchMerger.CloudStyle
{
	public static class CloudStyleRenderEngine
	{
		private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

		/// <summary>
		/// 拉取并缓存所选的粒子特效 / 动态边框 / 动画元素 (.webm 透明素材)
		/// </summary>
		public static async Task<List<CloudStyleElementOverlay>> PrepareCloudFxOverlaysAsync(
			CloudStyleConfig cfg,
			string proxyUrl,
			Action<string> log,
			CancellationToken ct)
		{
			var list = new List<CloudStyleElementOverlay>();
			if (cfg == null || !cfg.HasAnyCloudFx) return list;

			var slots = new List<(string Slot, string Code, string Label, string Mode, int Pos, float XPct, float YPct, int ScalePct, int OpacityPct)>
			{
				("particle", cfg.ParticleCode, "粒子特效", "fullscreen", 4,
					cfg.ParticleXPercent, cfg.ParticleYPercent,
					Math.Max(40, Math.Min(140, cfg.ParticleScalePercent <= 0 ? 100 : cfg.ParticleScalePercent)),
					Math.Max(10, Math.Min(100, cfg.ParticleOpacityPercent <= 0 ? 100 : cfg.ParticleOpacityPercent))),
				("border", cfg.BorderCode, "动态边框", "fullscreen", 4,
					50f, 50f,
					Math.Max(75, Math.Min(120, cfg.BorderScalePercent <= 0 ? 100 : cfg.BorderScalePercent)),
					Math.Max(10, Math.Min(100, cfg.BorderOpacityPercent <= 0 ? 100 : cfg.BorderOpacityPercent))),
				("element", cfg.ElementCode, "动画元素", "positioned", cfg.ElementPosition,
					cfg.ElementXPercent, cfg.ElementYPercent,
					Math.Max(10, Math.Min(100, cfg.ElementScalePercent <= 0 ? 30 : cfg.ElementScalePercent)),
					Math.Max(10, Math.Min(100, cfg.ElementOpacityPercent <= 0 ? 100 : cfg.ElementOpacityPercent)))
			};

			foreach (var slot in slots)
			{
				string code = CloudStyleConfig.NormalizeCode(slot.Code);
				if (string.IsNullOrEmpty(code)) continue;
				ct.ThrowIfCancellationRequested();

				log?.Invoke($"[云端特效] 正在准备{slot.Label} [{code}]...");
				var (item, _) = await CloudStyleClient.FetchItemDetailAsync(code, proxyUrl, ct).ConfigureAwait(false);
				if (string.IsNullOrWhiteSpace(item.WebmAlphaUrl))
				{
					log?.Invoke($"[云端特效] 编号 [{code}] 不是透明视频特效，已跳过。");
					continue;
				}
				string localWebm = await CloudStyleClient.EnsureElementWebmAsync(item, proxyUrl, ct).ConfigureAwait(false);
				list.Add(new CloudStyleElementOverlay
				{
					Slot = slot.Slot,
					Code = code,
					FilePath = localWebm,
					Mode = slot.Mode,
					Position = slot.Pos,
					XPercent = slot.XPct,
					YPercent = slot.YPct,
					ScalePercent = slot.ScalePct,
					OpacityPercent = slot.OpacityPct
				});
			}

			return list;
		}

		/// <summary>
		/// 将透明 VP9 .webm 云端特效直接注入已有 FFmpeg 滤镜链（内置字幕 + 云端粒子/边框/元素 单遍零损耗合成）
		/// </summary>
		public static void AppendCloudFxToFilterGraph(
			List<CloudStyleElementOverlay> overlays,
			int width,
			int height,
			ref int nextInputIdx,
			StringBuilder inputArgs,
			StringBuilder filterComplex,
			ref string currentV)
		{
			if (overlays == null || overlays.Count == 0) return;

			for (int i = 0; i < overlays.Count; i++)
			{
				var ov = overlays[i];
				if (ov == null || string.IsNullOrWhiteSpace(ov.FilePath) || !File.Exists(ov.FilePath))
					continue;

				int inIdx = nextInputIdx++;
				// 必须在 -i 之前声明 -c:v libvpx-vp9 以完整保留 VP9 Alpha 透明通道
				inputArgs.Append($"-c:v libvpx-vp9 -stream_loop -1 -i {ScriptBatchComposer.QuoteArg(ov.FilePath)} ");

				string curTag = currentV == "0:v" ? "[0:v]" : $"[{currentV}]";
				string scaledTag = $"cfx_s_{i}";
				string outTag = $"cfx_o_{i}";
				double opacity = Math.Max(0.10, Math.Min(1.0, (ov.OpacityPercent <= 0 ? 100 : ov.OpacityPercent) / 100.0));
				string alphaFx = opacity < 0.995
					? $",colorchannelmixer=aa={opacity.ToString("0.###", CultureInfo.InvariantCulture)}"
					: string.Empty;

				if (string.Equals(ov.Mode, "fullscreen", StringComparison.OrdinalIgnoreCase))
				{
					int scalePct = Math.Max(40, Math.Min(140, ov.ScalePercent <= 0 ? 100 : ov.ScalePercent));
					int targetW = Math.Max(32, ((int)Math.Round(width * scalePct / 100.0) / 2) * 2);
					int targetH = Math.Max(32, ((int)Math.Round(height * scalePct / 100.0) / 2) * 2);
					string xy = "(W-w)/2:(H-h)/2";
					if (string.Equals(ov.Slot, "particle", StringComparison.OrdinalIgnoreCase) && ov.XPercent >= 0 && ov.YPercent >= 0)
					{
						double xn = Math.Max(0.0, Math.Min(1.0, ov.XPercent / 100.0));
						double yn = Math.Max(0.0, Math.Min(1.0, ov.YPercent / 100.0));
						xy = $"W*{xn.ToString("0.####", CultureInfo.InvariantCulture)}-w/2:H*{yn.ToString("0.####", CultureInfo.InvariantCulture)}-h/2";
					}
					filterComplex.Append($"[{inIdx}:v]scale={targetW}:{targetH}:flags=lanczos,format=rgba{alphaFx}[{scaledTag}];");
					filterComplex.Append($"{curTag}[{scaledTag}]overlay={xy}:format=auto:shortest=1[{outTag}];");
				}
				else
				{
					int pct = Math.Max(10, Math.Min(100, ov.ScalePercent > 0 ? ov.ScalePercent : 30));
					int targetW = Math.Max(32, ((int)Math.Round(width * pct / 100.0) / 2) * 2);
					string xy;
					if (ov.XPercent >= 0 && ov.YPercent >= 0)
					{
						double xn = Math.Max(0.0, Math.Min(1.0, ov.XPercent / 100.0));
						double yn = Math.Max(0.0, Math.Min(1.0, ov.YPercent / 100.0));
						xy = $"W*{xn.ToString("0.####", CultureInfo.InvariantCulture)}-w/2:H*{yn.ToString("0.####", CultureInfo.InvariantCulture)}-h/2";
					}
					else
					{
						xy = ov.Position switch
						{
							0 => "40:60",
							1 => "W-w-40:60",
							2 => "40:H-h-180",
							3 => "W-w-40:H-h-180",
							_ => "(W-w)/2:(H-h)/2"
						};
					}
					filterComplex.Append($"[{inIdx}:v]scale={targetW}:-1:flags=lanczos,format=rgba{alphaFx}[{scaledTag}];");
					filterComplex.Append($"{curTag}[{scaledTag}]overlay={xy}:format=auto:shortest=1[{outTag}];");
				}

				currentV = outTag;
			}
		}

		/// <summary>
		/// 使用本地锁定版 Node.js + @napi-rs/canvas + vk-kernel 无损渲染云端字幕 (S-*/O-*/C-*)
		/// 并在单次 FFmpeg 编码中同步叠加云端特效 (粒子/边框/元素) 与可选水印
		/// </summary>
		public static async Task RenderCloudSubtitleAndFxAsync(
			CloudStyleConfig cfg,
			string inputVideoPath,
			string srtPath,
			string wordsJsonPath,
			string outputVideoPath,
			string ffmpegPath,
			string watermarkPngPath,
			int bitratePreset,
			string hwEncoder,
			string proxyUrl,
			string workDir,
			Action<int> progressCallback,
			Action<string> logCallback,
			CancellationToken ct,
			Dictionary<string, object> userOverrides = null)
		{
			if (cfg == null || !cfg.HasAnyCloudEffect)
				throw new InvalidOperationException("未启用任何云端字幕或云端特效。");

			var runtime = CloudStyleClient.ResolveRuntimePaths();
			if (!runtime.IsReady)
				throw new InvalidOperationException(runtime.MissingHint);

			string ffprobePath = Path.Combine(Path.GetDirectoryName(ffmpegPath) ?? string.Empty, "ffprobe.exe");
			if (!File.Exists(ffprobePath)) ffprobePath = "ffprobe";

			string itemJsonPath = null;
			if (cfg.HasCloudSubtitle)
			{
				logCallback?.Invoke($"[云端字幕] 正在拉取样式 [{cfg.SubtitleCode}] 参数与字体清单...");
				var (item, cachedPath) = await CloudStyleClient.FetchItemDetailAsync(
					cfg.SubtitleCode, proxyUrl, ct, cfg.SubtitleScale, cfg.SubtitleDyPercent).ConfigureAwait(false);
				if (!item.IsSubtitleOrOverlay)
				{
					throw new InvalidOperationException($"云端编号 [{cfg.SubtitleCode}] 属于「{item.DisplayCategory}」，请填到对应的特效槽位，不要填在字幕编号框中。");
				}
				int localSeq = CloudStyleClient.GetLocalKernelEngineSeq();
				if (item.RemoteEngineSeq > 0 && item.RemoteEngineSeq > localSeq && File.Exists(runtime.KernelUpdaterScript))
				{
					try
					{
						logCallback?.Invoke($"[云端字幕] 检测到样式 [{cfg.SubtitleCode}] 需要新版内核 v{item.RemoteEngineVersion}，正在自动验签热更新...");
						var (updated, _, msg) = await CloudStyleClient.UpdateKernelWithVerificationAsync(proxyUrl, logCallback, ct).ConfigureAwait(false);
						if (updated)
						{
							logCallback?.Invoke(msg);
							runtime = CloudStyleClient.ResolveRuntimePaths();
						}
					}
					catch (Exception kex)
					{
						logCallback?.Invoke($"[云端字幕] 自动同步内核未完成（将尝试用当前内核渲染）：{kex.Message}");
					}
				}
				itemJsonPath = cachedPath;
			}

			var fxOverlays = await PrepareCloudFxOverlaysAsync(cfg, proxyUrl, logCallback, ct).ConfigureAwait(false);
			string elementsJsonPath = null;
			string overridesJsonPath = null;
			if (fxOverlays.Count > 0)
			{
				Directory.CreateDirectory(workDir);
				elementsJsonPath = Path.Combine(workDir, "cloud_elements_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
				var payload = fxOverlays.Select(o => new Dictionary<string, object>
				{
					["slot"] = o.Slot,
					["path"] = o.FilePath,
					["mode"] = o.Mode,
					["pos"] = o.Position,
					["xPercent"] = o.XPercent,
					["yPercent"] = o.YPercent,
					["scalePct"] = o.ScalePercent,
					["opacityPct"] = o.OpacityPercent
				}).ToList();
				File.WriteAllText(elementsJsonPath, Json.Serialize(payload), new UTF8Encoding(false));
			}
			if (userOverrides != null && userOverrides.Count > 0)
			{
				Directory.CreateDirectory(workDir);
				overridesJsonPath = Path.Combine(workDir, "cloud_overrides_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
				File.WriteAllText(overridesJsonPath, Json.Serialize(userOverrides), new UTF8Encoding(false));
			}

			var args = new StringBuilder();
			args.Append(ScriptBatchComposer.QuoteArg(runtime.RenderScript)).Append(' ');
			args.Append("--base-url ").Append(ScriptBatchComposer.QuoteArg(CloudStyleClient.BaseUrl)).Append(' ');
			if (cfg.HasCloudSubtitle)
				args.Append("--code ").Append(ScriptBatchComposer.QuoteArg(CloudStyleConfig.NormalizeCode(cfg.SubtitleCode))).Append(' ');
			if (!string.IsNullOrEmpty(itemJsonPath))
				args.Append("--item-json ").Append(ScriptBatchComposer.QuoteArg(itemJsonPath)).Append(' ');
			args.Append("--video ").Append(ScriptBatchComposer.QuoteArg(inputVideoPath)).Append(' ');
			args.Append("--out ").Append(ScriptBatchComposer.QuoteArg(outputVideoPath)).Append(' ');
			if (!string.IsNullOrWhiteSpace(srtPath) && File.Exists(srtPath))
				args.Append("--srt ").Append(ScriptBatchComposer.QuoteArg(srtPath)).Append(' ');
			if (!string.IsNullOrWhiteSpace(wordsJsonPath) && File.Exists(wordsJsonPath))
				args.Append("--words-json ").Append(ScriptBatchComposer.QuoteArg(wordsJsonPath)).Append(' ');
			args.Append("--ffmpeg ").Append(ScriptBatchComposer.QuoteArg(ffmpegPath)).Append(' ');
			args.Append("--ffprobe ").Append(ScriptBatchComposer.QuoteArg(ffprobePath)).Append(' ');
			args.Append("--canvas-dir ").Append(ScriptBatchComposer.QuoteArg(runtime.CanvasDir)).Append(' ');
			args.Append("--kernel-dir ").Append(ScriptBatchComposer.QuoteArg(runtime.KernelDir)).Append(' ');
			args.Append("--cache-dir ").Append(ScriptBatchComposer.QuoteArg(CloudStyleClient.CacheRootDir)).Append(' ');
			if (!string.IsNullOrEmpty(elementsJsonPath))
				args.Append("--elements-json ").Append(ScriptBatchComposer.QuoteArg(elementsJsonPath)).Append(' ');
			if (!string.IsNullOrEmpty(overridesJsonPath))
				args.Append("--overrides-json ").Append(ScriptBatchComposer.QuoteArg(overridesJsonPath)).Append(' ');
			if (!string.IsNullOrWhiteSpace(watermarkPngPath) && File.Exists(watermarkPngPath))
				args.Append("--watermark-png ").Append(ScriptBatchComposer.QuoteArg(watermarkPngPath)).Append(' ');
			if (Math.Abs(cfg.SubtitleScale - 1.0) > 0.005)
				args.Append("--scale ").Append(cfg.SubtitleScale.ToString("0.##", CultureInfo.InvariantCulture)).Append(' ');
			if (cfg.SubtitleDyPercent != 0)
				args.Append("--dy ").Append(cfg.SubtitleDyPercent.ToString(CultureInfo.InvariantCulture)).Append(' ');
			args.Append("--bitrate-preset ").Append(bitratePreset.ToString(CultureInfo.InvariantCulture)).Append(' ');
			args.Append("--hw-encoder ").Append(ScriptBatchComposer.QuoteArg(string.IsNullOrWhiteSpace(hwEncoder) ? "auto" : hwEncoder));

			var psi = new ProcessStartInfo
			{
				FileName = runtime.NodeExe,
				Arguments = args.ToString(),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				StandardOutputEncoding = Encoding.UTF8,
				StandardErrorEncoding = Encoding.UTF8,
				WorkingDirectory = Path.GetDirectoryName(runtime.RenderScript) ?? AppDomain.CurrentDomain.BaseDirectory
			};
			if (!string.IsNullOrWhiteSpace(proxyUrl))
			{
				psi.EnvironmentVariables["HTTPS_PROXY"] = proxyUrl.Trim();
				psi.EnvironmentVariables["HTTP_PROXY"] = proxyUrl.Trim();
			}

			var stderrBuf = new StringBuilder();
			var stdoutBuf = new StringBuilder();

			try
			{
				using var proc = new Process { StartInfo = psi };
				proc.OutputDataReceived += (_, e) =>
				{
					if (string.IsNullOrWhiteSpace(e.Data)) return;
					string line = e.Data.Trim();
					if (line.StartsWith("PROGRESS:", StringComparison.Ordinal))
					{
						if (int.TryParse(line.Substring(9), out int pct))
						{
							progressCallback?.Invoke(Math.Max(0, Math.Min(100, pct)));
						}
					}
					else
					{
						stdoutBuf.AppendLine(line);
					}
				};
				proc.ErrorDataReceived += (_, e) =>
				{
					if (!string.IsNullOrWhiteSpace(e.Data))
					{
						stderrBuf.AppendLine(e.Data);
					}
				};

				proc.Start();
				proc.BeginOutputReadLine();
				proc.BeginErrorReadLine();

				using (ct.Register(() =>
				{
					try
					{
						if (!proc.HasExited)
						{
							using var killer = Process.Start(new ProcessStartInfo(
								Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskkill.exe"),
								$"/PID {proc.Id} /T /F")
							{ UseShellExecute = false, CreateNoWindow = true });
							killer?.WaitForExit(3000);
						}
					}
					catch { }
				}))
				{
					await Task.Run(() => proc.WaitForExit(), ct).ConfigureAwait(false);
				}

				if (proc.ExitCode != 0 || !File.Exists(outputVideoPath) || new FileInfo(outputVideoPath).Length < 2048)
				{
					string detail = stderrBuf.Length > 0 ? stderrBuf.ToString().Trim() : stdoutBuf.ToString().Trim();
					if (detail.Length > 600) detail = detail.Substring(0, 600);
					throw new InvalidOperationException($"云端无损字幕/特效渲染失败: {detail}");
				}
				progressCallback?.Invoke(100);
			}
			finally
			{
				try { if (!string.IsNullOrEmpty(elementsJsonPath) && File.Exists(elementsJsonPath)) File.Delete(elementsJsonPath); } catch { }
				try { if (!string.IsNullOrEmpty(overridesJsonPath) && File.Exists(overridesJsonPath)) File.Delete(overridesJsonPath); } catch { }
			}
		}
	}
}
