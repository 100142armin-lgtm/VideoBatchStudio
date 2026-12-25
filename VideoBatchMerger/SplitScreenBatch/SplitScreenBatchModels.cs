using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace VideoBatchMerger.SplitScreenBatch
{
	public sealed class SplitScreenBatchLayoutSpec
	{
		public string Id { get; set; } = string.Empty;
		public string DisplayName { get; set; } = string.Empty;
		public bool IsPip { get; set; }
		public RectangleF[] Regions { get; set; } = Array.Empty<RectangleF>();
		public int RegionCount => Regions?.Length ?? 0;

		public override string ToString() => $"{RegionCount}格 · {DisplayName}";
	}

	public static class SplitScreenBatchLayoutCatalog
	{
		public static readonly List<SplitScreenBatchLayoutSpec> Layouts = new List<SplitScreenBatchLayoutSpec>
		{
			// 2 格模板
			new SplitScreenBatchLayoutSpec
			{
				Id = "top_half", DisplayName = "上 1 / 下 1 (等分)",
				Regions = new[] { new RectangleF(0f, 0f, 1f, 0.5f), new RectangleF(0f, 0.5f, 1f, 0.5f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "top_third", DisplayName = "上 1/3 / 下 2/3",
				Regions = new[] { new RectangleF(0f, 0f, 1f, 1f / 3f), new RectangleF(0f, 1f / 3f, 1f, 2f / 3f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "bottom_third", DisplayName = "上 2/3 / 下 1/3",
				Regions = new[] { new RectangleF(0f, 0f, 1f, 2f / 3f), new RectangleF(0f, 2f / 3f, 1f, 1f / 3f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "left_right", DisplayName = "左右二分",
				Regions = new[] { new RectangleF(0f, 0f, 0.5f, 1f), new RectangleF(0.5f, 0f, 0.5f, 1f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "pip", DisplayName = "画中画 (全屏主 + 右下小窗)", IsPip = true,
				Regions = new[] { new RectangleF(0f, 0f, 1f, 1f), new RectangleF(0.64f, 0.64f, 0.32f, 0.30f) }
			},
			// 3 格模板
			new SplitScreenBatchLayoutSpec
			{
				Id = "top1_bottom2", DisplayName = "上 1 / 下 2",
				Regions = new[] { new RectangleF(0f, 0f, 1f, 0.5f), new RectangleF(0f, 0.5f, 0.5f, 0.5f), new RectangleF(0.5f, 0.5f, 0.5f, 0.5f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "three_rows", DisplayName = "纵向三等分",
				Regions = new[] { new RectangleF(0f, 0f, 1f, 1f / 3f), new RectangleF(0f, 1f / 3f, 1f, 1f / 3f), new RectangleF(0f, 2f / 3f, 1f, 1f / 3f) }
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "pip_double", DisplayName = "画中画 (全屏主 + 双小窗)", IsPip = true,
				Regions = new[] { new RectangleF(0f, 0f, 1f, 1f), new RectangleF(0.05f, 0.66f, 0.28f, 0.26f), new RectangleF(0.67f, 0.66f, 0.28f, 0.26f) }
			},
			// 4 格模板
			new SplitScreenBatchLayoutSpec
			{
				Id = "grid4", DisplayName = "四宫格 (2×2)",
				Regions = new[]
				{
					new RectangleF(0f, 0f, 0.5f, 0.5f), new RectangleF(0.5f, 0f, 0.5f, 0.5f),
					new RectangleF(0f, 0.5f, 0.5f, 0.5f), new RectangleF(0.5f, 0.5f, 0.5f, 0.5f)
				}
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "top1_bottom3", DisplayName = "上 1 / 下 3",
				Regions = new[]
				{
					new RectangleF(0f, 0f, 1f, 0.5f),
					new RectangleF(0f, 0.5f, 1f / 3f, 0.5f), new RectangleF(1f / 3f, 0.5f, 1f / 3f, 0.5f), new RectangleF(2f / 3f, 0.5f, 1f / 3f, 0.5f)
				}
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "left3_right1", DisplayName = "左 3 / 右 1 (左三右主)",
				Regions = new[]
				{
					new RectangleF(0.38f, 0f, 0.62f, 1f),
					new RectangleF(0f, 0f, 0.38f, 1f / 3f), new RectangleF(0f, 1f / 3f, 0.38f, 1f / 3f), new RectangleF(0f, 2f / 3f, 0.38f, 1f / 3f)
				}
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "left2_right2_asym", DisplayName = "左 2 / 右 2 (左窄右宽)",
				Regions = new[]
				{
					new RectangleF(0f, 0f, 0.38f, 0.5f), new RectangleF(0f, 0.5f, 0.38f, 0.5f),
					new RectangleF(0.38f, 0f, 0.62f, 0.5f), new RectangleF(0.38f, 0.5f, 0.62f, 0.5f)
				}
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "pip_triple", DisplayName = "画中画 (全屏主 + 三小窗)", IsPip = true,
				Regions = new[]
				{
					new RectangleF(0f, 0f, 1f, 1f),
					new RectangleF(0.04f, 0.70f, 0.27f, 0.25f), new RectangleF(0.365f, 0.70f, 0.27f, 0.25f), new RectangleF(0.69f, 0.70f, 0.27f, 0.25f)
				}
			},
			// 5 格模板
			new SplitScreenBatchLayoutSpec
			{
				Id = "top1_bottom4", DisplayName = "上 1 / 下 4 (主屏 + 四宫)",
				Regions = new[]
				{
					new RectangleF(0f, 0f, 1f, 0.5f),
					new RectangleF(0f, 0.5f, 0.5f, 0.25f), new RectangleF(0.5f, 0.5f, 0.5f, 0.25f),
					new RectangleF(0f, 0.75f, 0.5f, 0.25f), new RectangleF(0.5f, 0.75f, 0.5f, 0.25f)
				}
			},
			new SplitScreenBatchLayoutSpec
			{
				Id = "left3_right2", DisplayName = "左 3 / 右 2 (左窄右宽)",
				Regions = new[]
				{
					new RectangleF(0.38f, 0f, 0.62f, 0.5f),
					new RectangleF(0.38f, 0.5f, 0.62f, 0.5f),
					new RectangleF(0f, 0f, 0.38f, 1f / 3f),
					new RectangleF(0f, 1f / 3f, 0.38f, 1f / 3f),
					new RectangleF(0f, 2f / 3f, 0.38f, 1f / 3f)
				}
			}
		};

		public static SplitScreenBatchLayoutSpec GetById(string id)
		{
			if (string.IsNullOrWhiteSpace(id)) return Layouts[0];
			var exact = Layouts.FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
			return exact ?? Layouts[0];
		}

		/// <summary>
		/// 获取指定区域的实际归一化矩形（支持画中画小窗自由移动/缩放/改比例，预览与 FFmpeg 渲染共用同一套坐标）
		/// </summary>
		public static RectangleF GetEffectiveRegionRect(SplitScreenBatchLayoutSpec layout, SplitScreenRegionViewState reg, int regionIndex)
		{
			if (layout == null || layout.Regions == null || regionIndex < 0 || regionIndex >= layout.Regions.Length)
				return new RectangleF(0f, 0f, 1f, 1f);

			if (layout.IsPip && regionIndex > 0 && reg != null && reg.HasCustomWindow && reg.WindowW >= 0.10 && reg.WindowH >= 0.06)
			{
				double w = Math.Max(0.12, Math.Min(0.96, reg.WindowW));
				double h = Math.Max(0.08, Math.Min(0.96, reg.WindowH));
				double x = Math.Max(0.0, Math.Min(1.0 - w, reg.WindowX));
				double y = Math.Max(0.0, Math.Min(1.0 - h, reg.WindowY));
				return new RectangleF((float)x, (float)y, (float)w, (float)h);
			}

			return layout.Regions[regionIndex];
		}

		public static SplitScreenBatchLayoutSpec ResolveLayout(string rawSpec, int activeVideoCount, SplitScreenBatchSettings settings = null)
		{
			if (!string.IsNullOrWhiteSpace(rawSpec))
			{
				string s = rawSpec.Trim();
				var byId = Layouts.FirstOrDefault(x => string.Equals(x.Id, s, StringComparison.OrdinalIgnoreCase));
				if (byId != null) return byId;
				var byName = Layouts.FirstOrDefault(x => x.DisplayName.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
				if (byName != null) return byName;

				// 中文常用简写智能识别
				if (s.Contains("左右")) return GetById("left_right");
				if (s.Contains("三小窗")) return GetById("pip_triple");
				if (s.Contains("双小窗")) return GetById("pip_double");
				if (s.Contains("画中画") || s.IndexOf("pip", StringComparison.OrdinalIgnoreCase) >= 0) return GetById("pip");
				if (s.Contains("上1下4") || s.Contains("上 1 / 下 4")) return GetById("top1_bottom4");
				if (s.Contains("左3右2") || s.Contains("左 3 / 右 2")) return GetById("left3_right2");
				if (s.Contains("上1下3") || s.Contains("上 1 / 下 3")) return GetById("top1_bottom3");
				if (s.Contains("四宫") || s.Contains("4宫") || s.Contains("2x2") || s.Contains("2×2")) return GetById("grid4");
				if (s.Contains("上1下2") || s.Contains("上 1 / 下 2")) return GetById("top1_bottom2");
				if (s.Contains("三等分") || s.Contains("纵向三")) return GetById("three_rows");
				if (s.Contains("1/3") && s.StartsWith("上")) return GetById("top_third");
				if (s.Contains("2/3") && s.StartsWith("上")) return GetById("bottom_third");
				if (s.Contains("上下")) return GetById("top_half");
			}

			int n = Math.Max(2, Math.Min(5, activeVideoCount));
			string defId = n switch
			{
				2 => settings?.DefaultLayout2 ?? "top_half",
				3 => settings?.DefaultLayout3 ?? "top1_bottom2",
				4 => settings?.DefaultLayout4 ?? "grid4",
				_ => settings?.DefaultLayout5 ?? "top1_bottom4"
			};
			return GetById(defId);
		}
	}

	public sealed class SplitScreenRegionViewState
	{
		// 0 = 铺满裁切 (Cover, 自由拖拽平移与缩放)
		// 1 = 完整显示 + 高斯模糊背景 (BlurPad, 绝不裁切人物身体)
		// 2 = 完整显示 + 纯黑底 (Contain)
		public int FitMode { get; set; } = 0;
		public double ScaleRatio { get; set; } = 1.0; // 0.50 ~ 3.00
		public int CropXPercent { get; set; } = 0;    // -100 ~ +100
		public int CropYPercent { get; set; } = 0;    // -100 ~ +100
		public int RotationDegrees { get; set; } = 0; // 0 / 90 / 180 / 270 (顺时针)
		public bool FlipHorizontal { get; set; } = false;
		public int VolumePercent { get; set; } = 0;   // 区域1默认100，其余默认0

		// 画中画 (PiP) 自由浮窗几何与视觉样式（仅对 PiP 模板浮窗区域 regionIndex > 0 生效）
		public bool HasCustomWindow { get; set; } = false;
		public double WindowX { get; set; } = -1.0;        // 归一化左上角 X (0.0 ~ 0.88)
		public double WindowY { get; set; } = -1.0;        // 归一化左上角 Y (0.0 ~ 0.92)
		public double WindowW { get; set; } = -1.0;        // 归一化宽 (0.12 ~ 0.96)
		public double WindowH { get; set; } = -1.0;        // 归一化高 (0.08 ~ 0.96)
		public bool PipLockAspect { get; set; } = false;   // 缩放时锁定当前宽高比
		public int PipCornerRadius { get; set; } = 16;     // 0 ~ 64 px（以 1080 宽为基准）
		public int PipBorderWidth { get; set; } = 3;       // 0 ~ 16 px（独立小窗描边）
		public string PipBorderColorHex { get; set; } = "#FFFFFF";

		// 素材元数据（运行时填充）
		public string SourceUrl { get; set; } = string.Empty;
		public string LocalVideoPath { get; set; } = string.Empty;
		public string ThumbnailPath { get; set; } = string.Empty;
		public int SourceWidth { get; set; }
		public int SourceHeight { get; set; }
		public double SourceDuration { get; set; }

		public bool HasSource => !string.IsNullOrWhiteSpace(SourceUrl) || !string.IsNullOrWhiteSpace(LocalVideoPath);
		public bool IsDownloaded => !string.IsNullOrWhiteSpace(LocalVideoPath) && File.Exists(LocalVideoPath);

		public SplitScreenRegionViewState Clone()
		{
			return new SplitScreenRegionViewState
			{
				FitMode = FitMode,
				ScaleRatio = ScaleRatio,
				CropXPercent = CropXPercent,
				CropYPercent = CropYPercent,
				RotationDegrees = RotationDegrees,
				FlipHorizontal = FlipHorizontal,
				VolumePercent = VolumePercent,
				HasCustomWindow = HasCustomWindow,
				WindowX = WindowX,
				WindowY = WindowY,
				WindowW = WindowW,
				WindowH = WindowH,
				PipLockAspect = PipLockAspect,
				PipCornerRadius = PipCornerRadius,
				PipBorderWidth = PipBorderWidth,
				PipBorderColorHex = string.IsNullOrWhiteSpace(PipBorderColorHex) ? "#FFFFFF" : PipBorderColorHex,
				SourceUrl = SourceUrl ?? string.Empty,
				LocalVideoPath = LocalVideoPath ?? string.Empty,
				ThumbnailPath = ThumbnailPath ?? string.Empty,
				SourceWidth = SourceWidth,
				SourceHeight = SourceHeight,
				SourceDuration = SourceDuration
			};
		}
	}

	public sealed class SplitScreenTaskSavedOverride
	{
		public string SourceFingerprint { get; set; } = string.Empty;
		public string LayoutId { get; set; } = string.Empty;
		public int MainRegionIndex { get; set; } = 0;
		public bool MixAllAudio { get; set; } = false;
		public bool FramingConfirmed { get; set; } = false;
		public List<SplitScreenRegionViewState> Regions { get; set; } = new List<SplitScreenRegionViewState>();
	}

	public sealed class SplitScreenQcResult
	{
		public bool Passed { get; set; }
		public string ShortBadge { get; set; } = string.Empty;
		public string DetailSummary { get; set; } = string.Empty;
		public int ActualWidth { get; set; }
		public int ActualHeight { get; set; }
		public double VideoDuration { get; set; }
		public bool HasAudio { get; set; }
		public double MeanVolumeDb { get; set; } = -91.0;
		public double MaxVolumeDb { get; set; } = -91.0;
		public double MaxBlackSegmentSec { get; set; }
	}

	public sealed class SplitScreenBatchTaskItem
	{
		public bool Selected { get; set; } = true;
		public int Index { get; set; }
		public int SheetRowNumber { get; set; } // 1-based Google Sheet row
		public string TaskSeq { get; set; } = string.Empty;
		public string TaskName { get; set; } = string.Empty;
		public string RawLayoutSpec { get; set; } = string.Empty;
		public string LayoutId { get; set; } = "top_half";
		public int MainRegionIndex { get; set; } = 0; // 默认区域 1 主视频（控制成片时长和主声音）
		public bool MixAllAudio { get; set; } = false;

		public SplitScreenRegionViewState[] Regions { get; set; } = CreateDefaultRegions();

		public bool FramingConfirmed { get; set; } = false;
		public bool HasCropRisk { get; set; } = false;
		public string CropRiskHint { get; set; } = string.Empty;
		public string Status { get; set; } = "待下载";
		public int ProgressPercent { get; set; }
		public int UploadProgressPercent { get; set; }
		public double UploadSpeedMbps { get; set; }
		public bool? QcPassed { get; set; }
		public string QcSummary { get; set; } = string.Empty;
		public string QcDetail { get; set; } = string.Empty;
		public string OutputLocalPath { get; set; } = string.Empty;
		public string OutputDriveUrl { get; set; } = string.Empty;
		public string ErrorMessage { get; set; } = string.Empty;

		public static SplitScreenRegionViewState[] CreateDefaultRegions()
		{
			var arr = new SplitScreenRegionViewState[5];
			for (int i = 0; i < 5; i++)
			{
				arr[i] = new SplitScreenRegionViewState { VolumePercent = i == 0 ? 100 : 0 };
			}
			return arr;
		}

		public int ActiveSourceCount
		{
			get
			{
				if (Regions == null) return 0;
				int c = 0;
				for (int i = 0; i < Regions.Length; i++)
				{
					if (Regions[i] != null && Regions[i].HasSource) c++;
				}
				return c;
			}
		}

		public bool AllActiveDownloaded
		{
			get
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(LayoutId);
				int need = Math.Min(layout.RegionCount, Regions?.Length ?? 0);
				if (need <= 0) return false;
				for (int i = 0; i < need; i++)
				{
					if (Regions[i] == null || !Regions[i].IsDownloaded) return false;
				}
				return true;
			}
		}

		public string ComputeSourceFingerprint()
		{
			if (Regions == null || Regions.Length == 0) return string.Empty;
			var parts = new string[Math.Min(5, Regions.Length)];
			for (int i = 0; i < parts.Length; i++)
			{
				var r = Regions[i];
				string s = r != null ? (string.IsNullOrWhiteSpace(r.SourceUrl) ? r.LocalVideoPath : r.SourceUrl) : string.Empty;
				parts[i] = (s ?? string.Empty).Trim().ToLowerInvariant();
			}
			return string.Join("|", parts);
		}

		public SplitScreenBatchTaskItem CloneForRender()
		{
			var copy = new SplitScreenBatchTaskItem
			{
				Selected = Selected,
				Index = Index,
				SheetRowNumber = SheetRowNumber,
				TaskSeq = TaskSeq,
				TaskName = TaskName,
				RawLayoutSpec = RawLayoutSpec,
				LayoutId = LayoutId,
				MainRegionIndex = MainRegionIndex,
				MixAllAudio = MixAllAudio,
				FramingConfirmed = FramingConfirmed,
				HasCropRisk = HasCropRisk,
				CropRiskHint = CropRiskHint,
				Status = Status,
				Regions = new SplitScreenRegionViewState[5]
			};
			for (int i = 0; i < 5; i++)
			{
				copy.Regions[i] = (Regions != null && i < Regions.Length && Regions[i] != null)
					? Regions[i].Clone()
					: new SplitScreenRegionViewState { VolumePercent = i == 0 ? 100 : 0 };
			}
			return copy;
		}
	}

	public sealed class SplitScreenBatchSettings
	{
		private static readonly string AppDataPath = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"VideoBatchStudio",
			"split_screen_batch_settings.json"
		);

		public static string CacheRootDir => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"VideoBatchStudio",
			"SplitScreenBatchCache"
		);

		// 默认打开云端批量模式（0=云端表格批量，1=本机手动）
		public int ActiveMode { get; set; } = 0;

		// 谷歌表格与动态列映射（支持 2~5 格）
		public string SheetUrl { get; set; } = string.Empty;
		public string SheetTabName { get; set; } = string.Empty;
		public string ColTaskSeq { get; set; } = string.Empty;
		public string ColTaskName { get; set; } = string.Empty;
		public string ColRegion1 { get; set; } = string.Empty;
		public string ColRegion2 { get; set; } = string.Empty;
		public string ColRegion3 { get; set; } = string.Empty;
		public string ColRegion4 { get; set; } = string.Empty;
		public string ColRegion5 { get; set; } = string.Empty;
		public string ColLayout { get; set; } = string.Empty;
		public string ColOutputLink { get; set; } = string.Empty;
		public string ColStatus { get; set; } = string.Empty;
		public List<string> CachedSheetTabs { get; set; } = new List<string>();
		public List<string> CachedSheetHeaders { get; set; } = new List<string>();

		// 云端上传与回填（用户确认的默认项）
		public string TargetDriveFolderUrl { get; set; } = string.Empty;
		public bool AutoUploadToDrive { get; set; } = true;
		public bool AutoWriteBackSheet { get; set; } = true;
		public bool KeepLocalCopy { get; set; } = false;
		public string LocalOutputDir { get; set; } = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
			"视频拼屏批量成品"
		);

		// 默认输出画面与默认 2/3/4/5 格模板
		public int TargetWidth { get; set; } = 1080;
		public int TargetHeight { get; set; } = 1920;
		public string DefaultLayout2 { get; set; } = "top_half";
		public string DefaultLayout3 { get; set; } = "top1_bottom2";
		public string DefaultLayout4 { get; set; } = "grid4";
		public string DefaultLayout5 { get; set; } = "top1_bottom4";
		public int BorderWidth { get; set; } = 0;
		public string BorderColorHex { get; set; } = "#FFFFFF";
		public int SeamFeatherPx { get; set; } = 0; // 0 ~ 80 px 内部接缝羽化融合宽度
		public bool ShowSafeZoneGuide { get; set; } = false; // 预览画布 Reels/TikTok 安全区参考线（不烧入成片）
		public int UploadConcurrency { get; set; } = 4; // 1 ~ 8 路并发上传云盘
		public int LeftPanelWidth { get; set; } = 472;
		public int RightPanelWidth { get; set; } = 326;
		public int LogPanelHeight { get; set; } = 56;
		public int ExportBitratePreset { get; set; } = 1; // 0: 极速 3.2M, 1: 均衡 4.8M, 2: 臻彩 6.5M
		public bool OnlyRenderConfirmed { get; set; } = false;

		// 缓存自动清理、定时自动巡检与成片质检门禁
		public bool AutoCleanupSourceAfterSuccess { get; set; } = true;
		public bool AutoWatchEnabled { get; set; } = false;
		public int AutoWatchIntervalMinutes { get; set; } = 10;
		public bool QcEnabled { get; set; } = true;
		public bool QcBlockUploadOnFail { get; set; } = true;

		// 本板块独立视频水印设置（支持文字水印 / 图片水印，与其它板块完全解耦）
		public bool WatermarkEnabled { get; set; } = false;
		public int WatermarkType { get; set; } = 0; // 0: 文字水印, 1: 图片水印
		public string WatermarkText { get; set; } = string.Empty;
		public int WatermarkFontSize { get; set; } = 36; // 16 ~ 120
		public string WatermarkTextColorHex { get; set; } = "#FFFFFF";
		public int WatermarkTextOpacity { get; set; } = 80; // 10 ~ 100 %
		public bool WatermarkStrokeEnabled { get; set; } = true;
		public string WatermarkImagePath { get; set; } = string.Empty;
		public int WatermarkImageScalePercent { get; set; } = 20; // 5 ~ 60 % of canvas width
		public int WatermarkImageOpacity { get; set; } = 85; // 10 ~ 100 %
		public int WatermarkPosition { get; set; } = 0; // 0右下, 1右上, 2左下, 3左上, 4底中, 5顶中, 6正中, 7自由坐标
		public int WatermarkOffsetX { get; set; } = 36;
		public int WatermarkOffsetY { get; set; } = 44;

		// 逐行调参持久化（关软件重开不丢构图微调）
		public Dictionary<string, SplitScreenTaskSavedOverride> SavedTaskOverrides { get; set; } =
			new Dictionary<string, SplitScreenTaskSavedOverride>(StringComparer.OrdinalIgnoreCase);

		public static SplitScreenBatchSettings Load()
		{
			try
			{
				if (File.Exists(AppDataPath))
				{
					string json = File.ReadAllText(AppDataPath, Encoding.UTF8);
					var js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
					var loaded = js.Deserialize<SplitScreenBatchSettings>(json);
					if (loaded != null)
					{
						if (loaded.TargetWidth <= 0) loaded.TargetWidth = 1080;
						if (loaded.TargetHeight <= 0) loaded.TargetHeight = 1920;
						if (loaded.SeamFeatherPx < 0 || loaded.SeamFeatherPx > 80) loaded.SeamFeatherPx = 0;
						if (loaded.UploadConcurrency < 1 || loaded.UploadConcurrency > 8) loaded.UploadConcurrency = 4;
						if (loaded.LeftPanelWidth < 340 || loaded.LeftPanelWidth > 760) loaded.LeftPanelWidth = 472;
						if (loaded.RightPanelWidth < 268 || loaded.RightPanelWidth > 520) loaded.RightPanelWidth = 326;
						if (loaded.LogPanelHeight < 36 || loaded.LogPanelHeight > 240) loaded.LogPanelHeight = 56;
						if (loaded.AutoWatchIntervalMinutes < 1 || loaded.AutoWatchIntervalMinutes > 120) loaded.AutoWatchIntervalMinutes = 10;
						if (loaded.WatermarkType < 0 || loaded.WatermarkType > 1) loaded.WatermarkType = 0;
						if (loaded.WatermarkFontSize < 16 || loaded.WatermarkFontSize > 120) loaded.WatermarkFontSize = 36;
						if (loaded.WatermarkTextOpacity < 10 || loaded.WatermarkTextOpacity > 100) loaded.WatermarkTextOpacity = 80;
						if (loaded.WatermarkImageScalePercent < 5 || loaded.WatermarkImageScalePercent > 60) loaded.WatermarkImageScalePercent = 20;
						if (loaded.WatermarkImageOpacity < 10 || loaded.WatermarkImageOpacity > 100) loaded.WatermarkImageOpacity = 85;
						if (loaded.WatermarkPosition < 0 || loaded.WatermarkPosition > 7) loaded.WatermarkPosition = 0;
						if (string.IsNullOrWhiteSpace(loaded.WatermarkTextColorHex)) loaded.WatermarkTextColorHex = "#FFFFFF";
						if (string.IsNullOrWhiteSpace(loaded.LocalOutputDir))
							loaded.LocalOutputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "视频拼屏批量成品");
						if (loaded.CachedSheetTabs == null) loaded.CachedSheetTabs = new List<string>();
						if (loaded.CachedSheetHeaders == null) loaded.CachedSheetHeaders = new List<string>();
						if (loaded.SavedTaskOverrides == null)
							loaded.SavedTaskOverrides = new Dictionary<string, SplitScreenTaskSavedOverride>(StringComparer.OrdinalIgnoreCase);
						return loaded;
					}
				}
			}
			catch { }
			return new SplitScreenBatchSettings();
		}

		public void Save()
		{
			try
			{
				string dir = Path.GetDirectoryName(AppDataPath);
				if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
					Directory.CreateDirectory(dir);
				var js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
				File.WriteAllText(AppDataPath, js.Serialize(this), new UTF8Encoding(false));
			}
			catch { }
		}

		public string BuildTaskOverrideKey(int sheetRowNumber)
		{
			string sid = SmartCompose.GoogleWorkspaceClient.ExtractSpreadsheetId(SheetUrl);
			string tab = string.IsNullOrWhiteSpace(SheetTabName) ? "Sheet1" : SheetTabName.Trim();
			return $"{sid}|{tab}|R{sheetRowNumber}";
		}
	}
}
