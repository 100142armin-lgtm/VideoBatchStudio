using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace VideoBatchMerger.CloudStyle
{
	public sealed class CloudStyleConfig
	{
		// 云端字幕（动态字幕 S-* / 滚动字幕 O-* / 微调短码 C-*）
		// 默认关闭：不启用时 100% 沿用现有内置字幕库
		public bool UseCloudSubtitle { get; set; } = false;
		public string SubtitleCode { get; set; } = string.Empty;
		public string SubtitleTitle { get; set; } = string.Empty;
		public double SubtitleScale { get; set; } = 1.0; // 0.6 ~ 1.6
		public int SubtitleDyPercent { get; set; } = 0;  // -35 ~ +35
		public bool EnableGlobalMask { get; set; } = false; // 默认关闭云端样式自带的全局暗化蒙版，避免压暗源视频
		public bool AllowMultiCloudFx { get; set; } = false; // 默认单选替换模式：换选新特效自动清除旧特效；勾选后允许三层叠加

		// 云端视觉特效层（均支持在“内置字幕”或“云端字幕”模式下独立叠加）
		public string ParticleCode { get; set; } = string.Empty; // 粒子特效 (E-*)
		public string ParticleTitle { get; set; } = string.Empty;
		public float ParticleXPercent { get; set; } = 50f;       // 0 ~ 100 中心 X%（支持预览自由拖拽）
		public float ParticleYPercent { get; set; } = 50f;       // 0 ~ 100 中心 Y%
		public int ParticleScalePercent { get; set; } = 100;     // 40 ~ 140
		public int ParticleOpacityPercent { get; set; } = 100;   // 10 ~ 100

		public string BorderCode { get; set; } = string.Empty;   // 动态边框 (E-*)
		public string BorderTitle { get; set; } = string.Empty;
		public int BorderScalePercent { get; set; } = 100;       // 75 ~ 120
		public int BorderOpacityPercent { get; set; } = 100;     // 10 ~ 100

		public string ElementCode { get; set; } = string.Empty;  // 动画小元素 (E-*)
		public string ElementTitle { get; set; } = string.Empty;
		public int ElementPosition { get; set; } = 1;            // 0:左上 1:右上 2:左下 3:右下 4:居中
		public float ElementXPercent { get; set; } = -1f;        // <0 使用预设角标，0~100 使用预览拖拽自由坐标
		public float ElementYPercent { get; set; } = -1f;        // <0 使用预设角标，0~100 使用预览拖拽自由坐标
		public int ElementScalePercent { get; set; } = 30;       // 10 ~ 100
		public int ElementOpacityPercent { get; set; } = 100;    // 10 ~ 100

		// 云端字幕原始基准值（绑定样式时自动提取，用于精准计算用户在软件里改了哪些项）
		public bool HasBaseline { get; set; } = false;
		public string BaseFontFamily { get; set; } = string.Empty;
		public int BaseFontSize { get; set; } = 86;
		public bool BaseBold { get; set; } = true;
		public bool BaseItalic { get; set; } = false;
		public string BaseTextColorHex { get; set; } = "#FFFFFF";
		public string BaseStrokeColorHex { get; set; } = "#000000";
		public float BaseStrokeWidth { get; set; } = 4f;
		public string BaseHighlightTextColorHex { get; set; } = "#FFFF00";
		public string BaseHighlightBoxColorHex { get; set; } = "#D60000";
		public int BaseHighlightBoxOpacity { get; set; } = 90;
		public int BaseVerticalPercent { get; set; } = 75;
		public int BaseOffsetX { get; set; } = 0;

		public bool HasCloudSubtitle => UseCloudSubtitle && !string.IsNullOrWhiteSpace(SubtitleCode);

		public bool HasAnyCloudFx =>
			!string.IsNullOrWhiteSpace(ParticleCode) ||
			!string.IsNullOrWhiteSpace(BorderCode) ||
			!string.IsNullOrWhiteSpace(ElementCode);

		public bool HasAnyCloudEffect => HasCloudSubtitle || HasAnyCloudFx;

		public static string NormalizeCode(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
			string s = raw.Trim().ToUpperInvariant();
			var m = Regex.Match(s, @"\b((?:KS|KO|KE|S|O|C|E|K)-[A-Z0-9]{2,12}|D-[FP]\d{3}|E247-\d[A-Z]|(?:DN|RN|BN|EN)\d{2}-\d|[HX]\d{3})\b");
			if (m.Success) return m.Groups[1].Value;
			s = Regex.Replace(s, @"[^A-Z0-9_-]", string.Empty);
			return s.Length > 24 ? s.Substring(0, 24) : s;
		}

		public CloudStyleConfig Clone()
		{
			return new CloudStyleConfig
			{
				UseCloudSubtitle = UseCloudSubtitle,
				SubtitleCode = SubtitleCode ?? string.Empty,
				SubtitleTitle = SubtitleTitle ?? string.Empty,
				SubtitleScale = SubtitleScale,
				SubtitleDyPercent = SubtitleDyPercent,
				EnableGlobalMask = EnableGlobalMask,
				AllowMultiCloudFx = AllowMultiCloudFx,
				ParticleCode = ParticleCode ?? string.Empty,
				ParticleTitle = ParticleTitle ?? string.Empty,
				ParticleXPercent = ParticleXPercent,
				ParticleYPercent = ParticleYPercent,
				ParticleScalePercent = ParticleScalePercent,
				ParticleOpacityPercent = ParticleOpacityPercent,
				BorderCode = BorderCode ?? string.Empty,
				BorderTitle = BorderTitle ?? string.Empty,
				BorderScalePercent = BorderScalePercent,
				BorderOpacityPercent = BorderOpacityPercent,
				ElementCode = ElementCode ?? string.Empty,
				ElementTitle = ElementTitle ?? string.Empty,
				ElementPosition = ElementPosition,
				ElementXPercent = ElementXPercent,
				ElementYPercent = ElementYPercent,
				ElementScalePercent = ElementScalePercent,
				ElementOpacityPercent = ElementOpacityPercent,
				HasBaseline = HasBaseline,
				BaseFontFamily = BaseFontFamily ?? string.Empty,
				BaseFontSize = BaseFontSize,
				BaseBold = BaseBold,
				BaseItalic = BaseItalic,
				BaseTextColorHex = BaseTextColorHex ?? "#FFFFFF",
				BaseStrokeColorHex = BaseStrokeColorHex ?? "#000000",
				BaseStrokeWidth = BaseStrokeWidth,
				BaseHighlightTextColorHex = BaseHighlightTextColorHex ?? "#FFFF00",
				BaseHighlightBoxColorHex = BaseHighlightBoxColorHex ?? "#D60000",
				BaseHighlightBoxOpacity = BaseHighlightBoxOpacity,
				BaseVerticalPercent = BaseVerticalPercent,
				BaseOffsetX = BaseOffsetX
			};
		}

		public string BuildSummaryText()
		{
			var parts = new List<string>();
			if (HasCloudSubtitle)
			{
				string titlePart = string.IsNullOrWhiteSpace(SubtitleTitle) ? string.Empty : $" {Truncate(SubtitleTitle, 12)}";
				parts.Add($"字幕:{SubtitleCode}{titlePart}");
			}
			else
			{
				parts.Add("字幕:内置库");
			}
			if (!string.IsNullOrWhiteSpace(ParticleCode)) parts.Add($"粒子:{ParticleCode}");
			if (!string.IsNullOrWhiteSpace(BorderCode)) parts.Add($"边框:{BorderCode}");
			if (!string.IsNullOrWhiteSpace(ElementCode)) parts.Add($"元素:{ElementCode}");
			return string.Join(" | ", parts);
		}

		private static string Truncate(string s, int max)
		{
			if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? string.Empty;
			return s.Substring(0, max) + "…";
		}
	}

	public sealed class CloudStyleItem
	{
		public string Id { get; set; } = string.Empty;
		public string BaseId { get; set; } = string.Empty;
		public string Title { get; set; } = string.Empty;
		public string Category { get; set; } = string.Empty;   // 字幕 / 覆层 / 字幕组合 / 粒子特效 / 动态边框 / 动画小元素
		public string Kind { get; set; } = string.Empty;       // subtitle / overlay / element
		public string RenderMode { get; set; } = string.Empty; // canvas / video
		public string UsageMode { get; set; } = string.Empty;  // lossless_kernel_render / advent_canvas / direct_alpha_asset
		public string StyleEngine { get; set; } = string.Empty; // advent-1 / ""
		public string StyleSubEngine { get; set; } = string.Empty; // noel-type / ""
		public string StyleSelection { get; set; } = string.Empty; // D01 / R01 / B01 / C03 / DN29-1 / RN01-2 ...
		public string RemoteEngineVersion { get; set; } = string.Empty;
		public int RemoteEngineSeq { get; set; } = 0;
		public string FontFamily { get; set; } = string.Empty;
		public int DownloadsTotal { get; set; }
		public string WebmAlphaUrl { get; set; } = string.Empty;
		public string PosterUrl { get; set; } = string.Empty;
		public string FfmpegOverlayFilter { get; set; } = string.Empty;
		public string RawApiJson { get; set; } = string.Empty;

		public bool IsAdventCanvas =>
			string.Equals(StyleEngine, "advent-1", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(UsageMode, "advent_canvas", StringComparison.OrdinalIgnoreCase);

		public bool IsSubtitleOrOverlay =>
			!string.Equals(Kind, "element", StringComparison.OrdinalIgnoreCase) &&
			(string.Equals(Kind, "subtitle", StringComparison.OrdinalIgnoreCase) ||
			 string.Equals(Kind, "overlay", StringComparison.OrdinalIgnoreCase) ||
			 string.Equals(RenderMode, "canvas", StringComparison.OrdinalIgnoreCase) ||
			 IsAdventCanvas);

		public bool IsParticle => string.Equals(Category, "粒子特效", StringComparison.OrdinalIgnoreCase);
		public bool IsBorder => string.Equals(Category, "动态边框", StringComparison.OrdinalIgnoreCase);
		public bool IsAnimatedElement =>
			!IsSubtitleOrOverlay && !IsParticle && !IsBorder;

		public string DisplayCategory => Category switch
		{
			"字幕" => "动态字幕",
			"覆层" => "滚动字幕",
			"字幕组合" => "字幕组合",
			_ => string.IsNullOrWhiteSpace(Category) ? Kind : Category
		};
	}

	public sealed class CloudStyleElementOverlay
	{
		public string Slot { get; set; } = "element"; // "particle" | "border" | "element"
		public string Code { get; set; } = string.Empty;
		public string FilePath { get; set; } = string.Empty;
		public string Mode { get; set; } = "fullscreen"; // "fullscreen" or "positioned"
		public int Position { get; set; } = 1;
		public float XPercent { get; set; } = -1f;
		public float YPercent { get; set; } = -1f;
		public int ScalePercent { get; set; } = 30;
		public int OpacityPercent { get; set; } = 100;
	}

	public sealed class CloudRenderRuntimeInfo
	{
		public string NodeExe { get; set; } = string.Empty;
		public string RenderScript { get; set; } = string.Empty;
		public string KernelUpdaterScript { get; set; } = string.Empty;
		public string KernelDir { get; set; } = string.Empty;
		public string CanvasDir { get; set; } = string.Empty;
		public bool IsReady { get; set; }
		public string MissingHint { get; set; } = string.Empty;
	}

	public sealed class CloudKernelState
	{
		public string KernelDir { get; set; } = string.Empty;
		public string EngineVersion { get; set; } = string.Empty;
		public int EngineSeq { get; set; }
		public bool IsHotUpdated { get; set; }
		public string BundledVersion { get; set; } = string.Empty;
		public int BundledSeq { get; set; }
	}

	public sealed class CloudKernelRemoteInfo
	{
		public string EngineVersion { get; set; } = string.Empty;
		public int EngineSeq { get; set; }
		public string BundleUrl { get; set; } = string.Empty;
		public string Sha256 { get; set; } = string.Empty;
		public string Ed25519Sig { get; set; } = string.Empty;
		public string RawManifestJson { get; set; } = string.Empty;
	}
}
