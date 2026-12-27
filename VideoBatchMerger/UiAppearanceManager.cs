using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace VideoBatchMerger
{
	public enum UiThemeMode
	{
		DarkHd = 0,
		LightClean = 1,
		EyeCareGreen = 2
	}

	public enum UiFontScaleLevel
	{
		Standard = 0,
		Comfort = 1,
		Senior = 2
	}

	public sealed class UiThemePalette
	{
		public UiThemeMode Mode { get; set; }
		public bool IsDark => Mode == UiThemeMode.DarkHd;
		public string ButtonLabel { get; set; }
		public string DisplayName { get; set; }

		// 核心层级背景
		public Color CanvasBg { get; set; }
		public Color HeaderBg { get; set; }
		public Color PanelBg { get; set; }
		public Color CardBg { get; set; }
		public Color CardAltBg { get; set; }
		public Color InputBg { get; set; }
		public Color InputFocusBg { get; set; }
		public Color SplitterBg { get; set; }
		public Color LogBg { get; set; }

		// 边框与分割线
		public Color Border { get; set; }
		public Color BorderStrong { get; set; }
		public Color BorderFocus { get; set; }

		// 高对比文字
		public Color TextPrimary { get; set; }
		public Color TextSecondary { get; set; }
		public Color TextMuted { get; set; }

		// 列表/表格选中与斑马纹
		public Color RowEvenBg { get; set; }
		public Color RowOddBg { get; set; }
		public Color RowSelectedBg { get; set; }
		public Color TableHeaderBg { get; set; }
		public Color TableHeaderFg { get; set; }

		// 语义强调色（根据明暗底色自动保持 WCAG AA/AAA 清晰度）
		public Color AccentPrimary { get; set; }
		public Color AccentHover { get; set; }
		public Color SemanticInfo { get; set; }
		public Color SemanticSuccess { get; set; }
		public Color SemanticWarning { get; set; }
		public Color SemanticDanger { get; set; }
		public Color SemanticPurple { get; set; }
		public Color LogText { get; set; }

		// 次级按钮底色与文字
		public Color BtnNeutralTop { get; set; }
		public Color BtnNeutralBot { get; set; }
		public Color BtnNeutralBorder { get; set; }
		public Color BtnNeutralText { get; set; }
		public Color BtnNavTop { get; set; }
		public Color BtnNavBot { get; set; }
		public Color BtnNavBorder { get; set; }
		public Color BtnNavText { get; set; }

		// 进度条填充底色
		public Color ProgressUploadFill { get; set; }
		public Color ProgressRenderFill { get; set; }
	}

	/// <summary>
	/// 全软件统一视觉清晰度、主题皮肤与多档字号管理器：
	/// - 默认「深色高清 + 标准字号」，彻底提亮原本暗淡的灰字并消除 7~8pt 极小字；
	/// - 支持「🌙 深色高清 / ☀️ 清爽浅白 / 🌿 护眼豆沙绿」三套高对比主题与「标准 / 舒适大字 +15% / 超大关怀 +30%」三档字号；
	/// - 自动持久化保存到 %LocalAppData%\VideoBatchStudio\ui_appearance.json，重启即恢复用户上次选择；
	/// - 通过 ConditionalWeakTable 记录每个控件的原始视觉基线，反复切换主题/字号 100% 无损不漂移。
	/// </summary>
	public static class UiAppearanceManager
	{
		private sealed class PersistedAppearance
		{
			public int ThemeMode { get; set; } = (int)UiThemeMode.DarkHd;
			public int FontScaleLevel { get; set; } = (int)UiFontScaleLevel.Standard;
		}

		private sealed class ControlBaseline
		{
			public Font BaseFont;
			public Color BaseBackColor;
			public Color BaseForeColor;
			public Color BaseFlatBorderColor;
			public bool HasFlatBorderColor;
			public int BaseWidth;
			public int BaseHeight;
			public int BaseComboItemHeight;
			public int BaseDgvRowHeight;
			public int BaseDgvHeaderHeight;
			public Size BaseTabItemSize;
			public int BaseListViewRowHeight;
			public bool BaseFontCaptured;
		}

		private static readonly ConditionalWeakTable<Control, ControlBaseline> Baselines = new ConditionalWeakTable<Control, ControlBaseline>();
		private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
		private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>(StringComparer.Ordinal);
		private static readonly object FontCacheLock = new object();

		private static bool _loaded;
		private static UiThemeMode _themeMode = UiThemeMode.DarkHd;
		private static UiFontScaleLevel _fontScaleLevel = UiFontScaleLevel.Standard;

		public static event Action AppearanceChanged;

		public static string SettingsFilePath => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"VideoBatchStudio",
			"ui_appearance.json");

		public static UiThemeMode ThemeMode
		{
			get { EnsureLoaded(); return _themeMode; }
		}

		public static UiFontScaleLevel FontScaleLevel
		{
			get { EnsureLoaded(); return _fontScaleLevel; }
		}

		public static bool IsDarkMode => ThemeMode == UiThemeMode.DarkHd;

		public static float FontScaleFactor => FontScaleLevel switch
		{
			UiFontScaleLevel.Comfort => 1.15f,
			UiFontScaleLevel.Senior => 1.30f,
			_ => 1.0f
		};

		public static float MinReadableFontSize => FontScaleLevel switch
		{
			UiFontScaleLevel.Comfort => 9.8f,
			UiFontScaleLevel.Senior => 11.0f,
			_ => 8.6f
		};

		public static string FontScaleButtonLabel => FontScaleLevel switch
		{
			UiFontScaleLevel.Comfort => "Aa 大字",
			UiFontScaleLevel.Senior => "Aa 超大",
			_ => "Aa 标准"
		};

		public static string FontScaleDisplayName => FontScaleLevel switch
		{
			UiFontScaleLevel.Comfort => "舒适大字 (+15%)",
			UiFontScaleLevel.Senior => "超大关怀 (+30%)",
			_ => "标准清晰"
		};

		public static UiThemePalette Palette => GetPalette(ThemeMode);

		private static readonly UiThemePalette DarkHdPalette = new UiThemePalette
		{
			Mode = UiThemeMode.DarkHd,
			ButtonLabel = "🌙 深色",
			DisplayName = "深色高清",
			CanvasBg = Color.FromArgb(10, 16, 28),
			HeaderBg = Color.FromArgb(14, 23, 40),
			PanelBg = Color.FromArgb(14, 22, 38),
			CardBg = Color.FromArgb(20, 31, 52),
			CardAltBg = Color.FromArgb(28, 43, 70),
			InputBg = Color.FromArgb(11, 19, 34),
			InputFocusBg = Color.FromArgb(24, 42, 72),
			SplitterBg = Color.FromArgb(16, 26, 44),
			LogBg = Color.FromArgb(8, 13, 24),
			Border = Color.FromArgb(48, 70, 106),
			BorderStrong = Color.FromArgb(68, 96, 140),
			BorderFocus = Color.FromArgb(56, 189, 248),
			TextPrimary = Color.FromArgb(248, 250, 252),
			TextSecondary = Color.FromArgb(226, 232, 240),
			TextMuted = Color.FromArgb(196, 210, 228),
			RowEvenBg = Color.FromArgb(20, 31, 52),
			RowOddBg = Color.FromArgb(15, 24, 41),
			RowSelectedBg = Color.FromArgb(30, 64, 118),
			TableHeaderBg = Color.FromArgb(17, 28, 48),
			TableHeaderFg = Color.FromArgb(226, 236, 250),
			AccentPrimary = Color.FromArgb(37, 99, 235),
			AccentHover = Color.FromArgb(59, 130, 246),
			SemanticInfo = Color.FromArgb(103, 212, 252),
			SemanticSuccess = Color.FromArgb(110, 231, 183),
			SemanticWarning = Color.FromArgb(253, 210, 86),
			SemanticDanger = Color.FromArgb(254, 178, 178),
			SemanticPurple = Color.FromArgb(196, 181, 253),
			LogText = Color.FromArgb(186, 226, 255),
			BtnNeutralTop = Color.FromArgb(30, 48, 78),
			BtnNeutralBot = Color.FromArgb(21, 35, 60),
			BtnNeutralBorder = Color.FromArgb(62, 92, 138),
			BtnNeutralText = Color.FromArgb(248, 250, 252),
			BtnNavTop = Color.FromArgb(23, 37, 62),
			BtnNavBot = Color.FromArgb(16, 27, 47),
			BtnNavBorder = Color.FromArgb(50, 74, 112),
			BtnNavText = Color.FromArgb(226, 236, 250),
			ProgressUploadFill = Color.FromArgb(24, 72, 108),
			ProgressRenderFill = Color.FromArgb(22, 78, 66)
		};

		private static readonly UiThemePalette LightCleanPalette = new UiThemePalette
		{
			Mode = UiThemeMode.LightClean,
			ButtonLabel = "☀️ 浅白",
			DisplayName = "清爽浅白",
			CanvasBg = Color.FromArgb(236, 241, 246),
			HeaderBg = Color.FromArgb(248, 250, 252),
			PanelBg = Color.FromArgb(242, 246, 250),
			CardBg = Color.FromArgb(251, 252, 254),
			CardAltBg = Color.FromArgb(232, 239, 247),
			InputBg = Color.FromArgb(255, 255, 255),
			InputFocusBg = Color.FromArgb(240, 247, 255),
			SplitterBg = Color.FromArgb(216, 224, 234),
			LogBg = Color.FromArgb(248, 250, 253),
			Border = Color.FromArgb(196, 208, 222),
			BorderStrong = Color.FromArgb(148, 163, 184),
			BorderFocus = Color.FromArgb(37, 99, 235),
			TextPrimary = Color.FromArgb(15, 23, 42),
			TextSecondary = Color.FromArgb(30, 41, 59),
			TextMuted = Color.FromArgb(55, 69, 88),
			RowEvenBg = Color.FromArgb(255, 255, 255),
			RowOddBg = Color.FromArgb(244, 247, 251),
			RowSelectedBg = Color.FromArgb(214, 233, 254),
			TableHeaderBg = Color.FromArgb(229, 236, 245),
			TableHeaderFg = Color.FromArgb(15, 23, 42),
			AccentPrimary = Color.FromArgb(37, 99, 235),
			AccentHover = Color.FromArgb(29, 78, 216),
			SemanticInfo = Color.FromArgb(3, 105, 161),
			SemanticSuccess = Color.FromArgb(4, 120, 87),
			SemanticWarning = Color.FromArgb(180, 83, 9),
			SemanticDanger = Color.FromArgb(185, 28, 28),
			SemanticPurple = Color.FromArgb(109, 40, 217),
			LogText = Color.FromArgb(20, 44, 78),
			BtnNeutralTop = Color.FromArgb(255, 255, 255),
			BtnNeutralBot = Color.FromArgb(241, 245, 249),
			BtnNeutralBorder = Color.FromArgb(176, 190, 208),
			BtnNeutralText = Color.FromArgb(15, 23, 42),
			BtnNavTop = Color.FromArgb(252, 253, 255),
			BtnNavBot = Color.FromArgb(236, 241, 247),
			BtnNavBorder = Color.FromArgb(186, 198, 214),
			BtnNavText = Color.FromArgb(20, 32, 52),
			ProgressUploadFill = Color.FromArgb(191, 224, 252),
			ProgressRenderFill = Color.FromArgb(187, 247, 208)
		};

		private static readonly UiThemePalette EyeCareGreenPalette = new UiThemePalette
		{
			Mode = UiThemeMode.EyeCareGreen,
			ButtonLabel = "🌿 豆沙绿",
			DisplayName = "护眼豆沙绿",
			CanvasBg = Color.FromArgb(224, 238, 227),
			HeaderBg = Color.FromArgb(237, 246, 239),
			PanelBg = Color.FromArgb(231, 243, 234),
			CardBg = Color.FromArgb(242, 249, 243),
			CardAltBg = Color.FromArgb(215, 234, 220),
			InputBg = Color.FromArgb(249, 253, 250),
			InputFocusBg = Color.FromArgb(234, 248, 238),
			SplitterBg = Color.FromArgb(196, 219, 202),
			LogBg = Color.FromArgb(242, 249, 244),
			Border = Color.FromArgb(172, 202, 180),
			BorderStrong = Color.FromArgb(128, 166, 138),
			BorderFocus = Color.FromArgb(21, 128, 61),
			TextPrimary = Color.FromArgb(15, 31, 22),
			TextSecondary = Color.FromArgb(28, 50, 38),
			TextMuted = Color.FromArgb(46, 74, 58),
			RowEvenBg = Color.FromArgb(248, 252, 249),
			RowOddBg = Color.FromArgb(236, 246, 239),
			RowSelectedBg = Color.FromArgb(198, 230, 208),
			TableHeaderBg = Color.FromArgb(214, 233, 219),
			TableHeaderFg = Color.FromArgb(15, 31, 22),
			AccentPrimary = Color.FromArgb(22, 119, 76),
			AccentHover = Color.FromArgb(18, 98, 62),
			SemanticInfo = Color.FromArgb(7, 89, 133),
			SemanticSuccess = Color.FromArgb(17, 102, 62),
			SemanticWarning = Color.FromArgb(161, 74, 8),
			SemanticDanger = Color.FromArgb(185, 28, 28),
			SemanticPurple = Color.FromArgb(98, 42, 186),
			LogText = Color.FromArgb(18, 48, 34),
			BtnNeutralTop = Color.FromArgb(249, 253, 250),
			BtnNeutralBot = Color.FromArgb(231, 243, 234),
			BtnNeutralBorder = Color.FromArgb(150, 184, 160),
			BtnNeutralText = Color.FromArgb(15, 31, 22),
			BtnNavTop = Color.FromArgb(245, 251, 246),
			BtnNavBot = Color.FromArgb(224, 239, 228),
			BtnNavBorder = Color.FromArgb(160, 192, 169),
			BtnNavText = Color.FromArgb(18, 38, 27),
			ProgressUploadFill = Color.FromArgb(186, 225, 242),
			ProgressRenderFill = Color.FromArgb(176, 232, 196)
		};

		public static UiThemePalette GetPalette(UiThemeMode mode) => mode switch
		{
			UiThemeMode.LightClean => LightCleanPalette,
			UiThemeMode.EyeCareGreen => EyeCareGreenPalette,
			_ => DarkHdPalette
		};

		public static void EnsureLoaded()
		{
			if (_loaded) return;
			_loaded = true;
			try
			{
				if (File.Exists(SettingsFilePath))
				{
					string raw = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
					var data = Json.Deserialize<PersistedAppearance>(raw);
					if (data != null)
					{
						if (Enum.IsDefined(typeof(UiThemeMode), data.ThemeMode))
							_themeMode = (UiThemeMode)data.ThemeMode;
						if (Enum.IsDefined(typeof(UiFontScaleLevel), data.FontScaleLevel))
							_fontScaleLevel = (UiFontScaleLevel)data.FontScaleLevel;
					}
				}
			}
			catch
			{
				_themeMode = UiThemeMode.DarkHd;
				_fontScaleLevel = UiFontScaleLevel.Standard;
			}
		}

		public static void Save()
		{
			try
			{
				string dir = Path.GetDirectoryName(SettingsFilePath);
				if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
				string json = Json.Serialize(new PersistedAppearance
				{
					ThemeMode = (int)_themeMode,
					FontScaleLevel = (int)_fontScaleLevel
				});
				File.WriteAllText(SettingsFilePath, json, new UTF8Encoding(false));
			}
			catch { }
		}

		public static void SetThemeMode(UiThemeMode mode, bool persist = true)
		{
			EnsureLoaded();
			_themeMode = mode;
			if (persist) Save();
			AppearanceChanged?.Invoke();
		}

		public static UiThemeMode CycleThemeMode()
		{
			EnsureLoaded();
			UiThemeMode next = _themeMode switch
			{
				UiThemeMode.DarkHd => UiThemeMode.LightClean,
				UiThemeMode.LightClean => UiThemeMode.EyeCareGreen,
				_ => UiThemeMode.DarkHd
			};
			SetThemeMode(next, persist: true);
			return next;
		}

		public static void SetFontScaleLevel(UiFontScaleLevel level, bool persist = true)
		{
			EnsureLoaded();
			_fontScaleLevel = level;
			if (persist) Save();
			AppearanceChanged?.Invoke();
		}

		public static UiFontScaleLevel CycleFontScaleLevel()
		{
			EnsureLoaded();
			UiFontScaleLevel next = _fontScaleLevel switch
			{
				UiFontScaleLevel.Standard => UiFontScaleLevel.Comfort,
				UiFontScaleLevel.Comfort => UiFontScaleLevel.Senior,
				_ => UiFontScaleLevel.Standard
			};
			SetFontScaleLevel(next, persist: true);
			return next;
		}

		public static float ScaleFontSize(float baseSize, float? minOverride = null)
		{
			// 对原本已较大的标题字(>=12pt)采用温和增长系数，防止固定高度顶栏在超大模式下挤压副标题
			float factor = baseSize >= 12f
				? 1.0f + (FontScaleFactor - 1.0f) * 0.35f
				: FontScaleFactor;
			float scaled = baseSize * factor;
			float minAllowed = minOverride ?? MinReadableFontSize;
			if (scaled < minAllowed) scaled = minAllowed;
			return Math.Min(20f, (float)Math.Round(scaled, 1));
		}

		public static Font GetCachedFont(string familyName, float size, FontStyle style = FontStyle.Regular)
		{
			string fam = string.IsNullOrWhiteSpace(familyName) ? "Microsoft YaHei UI" : familyName;
			float rounded = (float)Math.Round(Math.Max(7.5f, Math.Min(24f, size)), 1);
			string key = $"{fam}|{rounded:0.0}|{(int)style}";
			lock (FontCacheLock)
			{
				if (FontCache.TryGetValue(key, out Font cached)) return cached;
				Font created;
				try { created = new Font(fam, rounded, style); }
				catch { created = new Font("Microsoft YaHei UI", rounded, style); }
				FontCache[key] = created;
				return created;
			}
		}

		public static bool IsCinemaPreviewControl(Control c)
		{
			if (c == null) return false;
			if (c is PictureBox || c is System.Windows.Forms.Integration.ElementHost) return true;
			string typeName = c.GetType().Name;
			if (typeName.IndexOf("WebView", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    typeName.IndexOf("PreviewBox", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    typeName.IndexOf("MiniSubtitleBox", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    typeName.IndexOf("CanvasControl", StringComparison.OrdinalIgnoreCase) >= 0)
				return true;
			if (c.Tag is string tag && tag.IndexOf("keep-dark", StringComparison.OrdinalIgnoreCase) >= 0)
				return true;
			string name = c.Name ?? string.Empty;
			if (name.IndexOf("PreviewHost", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    name.IndexOf("VideoHost", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    name.IndexOf("StageCanvas", StringComparison.OrdinalIgnoreCase) >= 0)
				return true;
			return false;
		}

		private static ControlBaseline CaptureBaseline(Control c)
		{
			if (Baselines.TryGetValue(c, out ControlBaseline existing))
				return existing;

			var b = new ControlBaseline
			{
				BaseFont = c.Font,
				BaseFontCaptured = c.Font != null,
				BaseBackColor = c.BackColor,
				BaseForeColor = c.ForeColor,
				BaseWidth = c.Width,
				BaseHeight = c.Height
			};

			if (c is Button btn)
			{
				try
				{
					b.BaseFlatBorderColor = btn.FlatAppearance.BorderColor;
					b.HasFlatBorderColor = !b.BaseFlatBorderColor.IsEmpty;
				}
				catch { }
			}
			else if (c is ComboBox cb)
			{
				b.BaseComboItemHeight = cb.ItemHeight > 0 ? cb.ItemHeight : 18;
			}
			else if (c is DataGridView dgv)
			{
				b.BaseDgvRowHeight = dgv.RowTemplate.Height > 0 ? dgv.RowTemplate.Height : 28;
				b.BaseDgvHeaderHeight = dgv.ColumnHeadersHeight > 0 ? dgv.ColumnHeadersHeight : 30;
			}
			else if (c is TabControl tc)
			{
				b.BaseTabItemSize = tc.ItemSize;
			}
			else if (c is ListView lv && lv.SmallImageList != null)
			{
				b.BaseListViewRowHeight = lv.SmallImageList.ImageSize.Height;
			}

			Baselines.Add(c, b);
			return b;
		}

		private static double PerceivedLuminance(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

		private static int ColorSaturation(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

		private static bool IsDarkNeutralBackground(Color c)
		{
			if (c.A < 200) return false;
			double lum = PerceivedLuminance(c);
			int sat = ColorSaturation(c);
			// 深蓝黑/暗藏青/深灰等背景色（如 #080C15 ~ #263858）
			return lum < 78 && sat < 72;
		}

		private static bool IsStrongAccentBackground(Color c)
		{
			if (c.A < 200) return false;
			int sat = ColorSaturation(c);
			double lum = PerceivedLuminance(c);
			return sat >= 60 && lum >= 58;
		}

		private static Color RemapDarkSurfaceToLight(Color baseBg, UiThemePalette pal)
		{
			double lum = PerceivedLuminance(baseBg);
			if (lum <= 14) return pal.CanvasBg;
			if (lum <= 22) return pal.PanelBg;
			if (lum <= 34) return pal.CardBg;
			return pal.CardAltBg;
		}

		/// <summary>
		/// 将深色主题下常用的「暗色带色调按钮/胶囊」（如暗青 #0E344A、暗红 #2E1822、暗绿 #103E34）
		/// 智能映射为浅色/豆沙绿主题下的柔和清透色调 + 高对比深字，保留语义区分度。
		/// </summary>
		private static bool TryMapTintedDarkControl(Color baseBg, UiThemePalette pal, out Color mappedBg, out Color mappedFg, out Color mappedBorder)
		{
			mappedBg = Color.Empty;
			mappedFg = Color.Empty;
			mappedBorder = Color.Empty;
			if (baseBg.A < 200) return false;
			double lum = PerceivedLuminance(baseBg);
			int sat = ColorSaturation(baseBg);
			if (lum >= 88 || sat < 18) return false;

			// 暗红/暗玫红（如清理缓存/删除警示）
			if (baseBg.R > baseBg.G + 14 && baseBg.R > baseBg.B + 8)
			{
				mappedBg = Color.FromArgb(254, 226, 226);
				mappedFg = Color.FromArgb(153, 27, 27);
				mappedBorder = Color.FromArgb(248, 113, 113);
				return true;
			}
			// 暗琥珀/暗棕（警告/提醒）
			if (baseBg.R > baseBg.B + 25 && baseBg.G > baseBg.B + 15)
			{
				mappedBg = Color.FromArgb(254, 243, 199);
				mappedFg = Color.FromArgb(146, 64, 14);
				mappedBorder = Color.FromArgb(245, 158, 11);
				return true;
			}
			// 暗绿/暗青绿（如播放成品/成功）
			if (baseBg.G > baseBg.R + 14 && baseBg.G >= baseBg.B - 6)
			{
				mappedBg = pal.Mode == UiThemeMode.EyeCareGreen
					? Color.FromArgb(204, 237, 214)
					: Color.FromArgb(220, 252, 231);
				mappedFg = Color.FromArgb(17, 94, 58);
				mappedBorder = Color.FromArgb(52, 180, 120);
				return true;
			}
			// 暗紫（如批量同步/特殊操作）
			if (baseBg.R > baseBg.G + 8 && baseBg.B > baseBg.G + 16)
			{
				mappedBg = Color.FromArgb(237, 233, 254);
				mappedFg = Color.FromArgb(91, 33, 182);
				mappedBorder = Color.FromArgb(167, 139, 250);
				return true;
			}
			// 暗青/暗蓝（如重传失败/次要强调）
			if (baseBg.B > baseBg.R + 22 && sat >= 32)
			{
				mappedBg = Color.FromArgb(224, 242, 254);
				mappedFg = Color.FromArgb(7, 89, 133);
				mappedBorder = Color.FromArgb(56, 165, 226);
				return true;
			}
			return false;
		}

		/// <summary>
		/// 将暗底高饱和荧光文字（浅青/浅绿/浅黄/浅粉/浅灰）映射为当前主题下高对比度清晰文字色
		/// </summary>
		public static Color RemapTextColor(Color baseFg, UiThemePalette pal)
		{
			if (baseFg.IsEmpty) return pal.TextPrimary;
			double lum = PerceivedLuminance(baseFg);
			int sat = ColorSaturation(baseFg);

			if (pal.IsDark)
			{
				// 深色高清模式：提亮原本发暗的灰蓝文字（如 #475569 / #64748B / #94A3B8）
				if (sat < 55)
				{
					if (lum >= 210) return pal.TextPrimary;
					if (lum >= 120) return pal.TextMuted;
					if (lum >= 55) return pal.TextMuted;
					return baseFg;
				}
				// 深色下已有高饱和度语义色，稍微提亮偏暗的文字
				if (lum < 130)
				{
					int r = Math.Min(255, baseFg.R + 48);
					int g = Math.Min(255, baseFg.G + 48);
					int b = Math.Min(255, baseFg.B + 48);
					return Color.FromArgb(r, g, b);
				}
				return baseFg;
			}

			// 浅白 / 护眼豆沙绿模式：把所有浅色、荧光色、灰白色文字映射为高对比深色
			if (sat < 48)
			{
				if (lum >= 195) return pal.TextPrimary;
				if (lum >= 95) return pal.TextMuted;
				return pal.TextPrimary;
			}

			// 荧光青 / 浅蓝
			if (baseFg.B >= baseFg.R + 30 && baseFg.G >= baseFg.R + 15)
				return pal.SemanticInfo;
			// 纯蓝
			if (baseFg.B > baseFg.R + 35 && baseFg.B > baseFg.G)
				return pal.AccentPrimary;
			// 荧光绿 / 翠绿
			if (baseFg.G > baseFg.R + 20 && baseFg.G >= baseFg.B - 10)
				return pal.SemanticSuccess;
			// 琥珀黄 / 橙黄
			if (baseFg.R > baseFg.B + 45 && baseFg.G > baseFg.B + 25)
				return pal.SemanticWarning;
			// 粉红 / 浅红
			if (baseFg.R > baseFg.G + 25 && baseFg.R > baseFg.B + 15)
				return pal.SemanticDanger;
			// 浅紫
			if (baseFg.R > baseFg.G + 10 && baseFg.B > baseFg.G + 20)
				return pal.SemanticPurple;

			return pal.TextPrimary;
		}

		/// <summary>
		/// 对整棵独立面板子树（视频拼屏、智能合成、文案成片、视频下载、语音转字、文字转音等）应用主题与字号缩放
		/// </summary>
		public static void ApplyToCustomSubtree(Control root)
		{
			if (root == null || root.IsDisposed) return;
			EnsureLoaded();
			var pal = Palette;
			root.SuspendLayout();
			try
			{
				ApplyNode(root, pal, isCustomPanel: true);
			}
			finally
			{
				root.ResumeLayout(true);
				root.Invalidate(true);
			}
		}

		/// <summary>
		/// 仅对任意控件子树应用字号与行高缩放（供 MainForm 原生板块在自带换肤之后叠加字号档位）
		/// </summary>
		public static void ApplyFontScalingOnly(Control root, Func<Control, bool> skipPredicate = null)
		{
			if (root == null || root.IsDisposed) return;
			EnsureLoaded();
			ApplyFontScalingRecursive(root, skipPredicate);
		}

		/// <summary>
		/// 供弹窗（Dialog）打开前一键套用当前主题与字号
		/// </summary>
		public static void ApplyToForm(Form form, bool applyFontScaling = true)
		{
			if (form == null || form.IsDisposed) return;
			EnsureLoaded();
			var pal = Palette;
			form.SuspendLayout();
			try
			{
				var b = CaptureBaseline(form);
				if (IsDarkNeutralBackground(b.BaseBackColor) || !pal.IsDark)
					form.BackColor = pal.CanvasBg;
				form.ForeColor = pal.TextPrimary;
				ApplyNode(form, pal, isCustomPanel: true, applyFontScaling: applyFontScaling);
			}
			finally
			{
				form.ResumeLayout(true);
				form.Invalidate(true);
			}
		}

		private static void ApplyFontScalingRecursive(Control c, Func<Control, bool> skipPredicate)
		{
			if (c == null || c.IsDisposed) return;
			if (skipPredicate != null && skipPredicate(c)) return;

			var b = CaptureBaseline(c);
			ApplyFontAndRowMetrics(c, b);

			foreach (Control child in c.Controls)
			{
				ApplyFontScalingRecursive(child, skipPredicate);
			}
		}

		private static void ApplyFontAndRowMetrics(Control c, ControlBaseline b)
		{
			if (c == null || b == null) return;
			if (IsCinemaPreviewControl(c)) return;

			if (b.BaseFontCaptured && b.BaseFont != null)
			{
				float targetSize = ScaleFontSize(b.BaseFont.Size);
				string fam = b.BaseFont.FontFamily?.Name ?? "Microsoft YaHei UI";
				if (fam.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase) || fam.Equals("Microsoft Sans Serif", StringComparison.OrdinalIgnoreCase))
					fam = "Microsoft YaHei UI";
				var newFont = GetCachedFont(fam, targetSize, b.BaseFont.Style);
				if (c.Font == null || Math.Abs(c.Font.Size - newFont.Size) > 0.05f || c.Font.Style != newFont.Style || c.Font.FontFamily.Name != newFont.FontFamily.Name)
				{
					try { c.Font = newFont; } catch { }
				}
			}

			if (c is Button btn && btn.Dock == DockStyle.None && btn.Parent is FlowLayoutPanel && !string.IsNullOrEmpty(btn.Text) && b.BaseWidth > 30)
			{
				if (FontScaleFactor > 1.01f)
				{
					int neededW = TextRenderer.MeasureText(btn.Text, btn.Font).Width + 16;
					int targetW = Math.Max(b.BaseWidth, Math.Min(b.BaseWidth + 64, neededW));
					if (btn.Width != targetW) btn.Width = targetW;
				}
				else if (btn.Width != b.BaseWidth)
				{
					btn.Width = b.BaseWidth;
				}
			}
			else if (c is ComboBox cb && b.BaseComboItemHeight > 0)
			{
				int targetIh = Math.Max(b.BaseComboItemHeight, (int)Math.Round(b.BaseComboItemHeight * FontScaleFactor));
				if (cb.DrawMode != DrawMode.Normal && cb.ItemHeight != targetIh)
				{
					try { cb.ItemHeight = targetIh; } catch { }
				}
			}
			else if (c is DataGridView dgv)
			{
				int targetRowH = Math.Max(b.BaseDgvRowHeight, (int)Math.Round(b.BaseDgvRowHeight * FontScaleFactor));
				int targetHdrH = Math.Max(b.BaseDgvHeaderHeight, (int)Math.Round(b.BaseDgvHeaderHeight * FontScaleFactor));
				if (dgv.RowTemplate.Height != targetRowH) dgv.RowTemplate.Height = targetRowH;
				if (dgv.ColumnHeadersHeight != targetHdrH) dgv.ColumnHeadersHeight = targetHdrH;
				foreach (DataGridViewRow row in dgv.Rows)
				{
					if (row.Height != targetRowH) row.Height = targetRowH;
				}
				if (dgv.ColumnHeadersDefaultCellStyle.Font != null)
				{
					dgv.ColumnHeadersDefaultCellStyle.Font = GetCachedFont("Microsoft YaHei UI", ScaleFontSize(9.0f), FontStyle.Bold);
				}
				if (dgv.DefaultCellStyle.Font != null)
				{
					dgv.DefaultCellStyle.Font = GetCachedFont("Microsoft YaHei UI", ScaleFontSize(8.8f), FontStyle.Regular);
				}
			}
			else if (c is ListView lv && lv.SmallImageList != null && b.BaseListViewRowHeight > 0)
			{
				int targetRowH = Math.Max(b.BaseListViewRowHeight, (int)Math.Round(b.BaseListViewRowHeight * FontScaleFactor));
				if (lv.SmallImageList.ImageSize.Height != targetRowH)
				{
					try { lv.SmallImageList.ImageSize = new Size(Math.Max(1, lv.SmallImageList.ImageSize.Width), targetRowH); } catch { }
				}
			}
			else if (c is TabControl tc && b.BaseTabItemSize.Height > 10)
			{
				int targetH = Math.Max(b.BaseTabItemSize.Height, (int)Math.Round(b.BaseTabItemSize.Height * FontScaleFactor));
				int targetW = b.BaseTabItemSize.Width > 0
					? Math.Max(b.BaseTabItemSize.Width, (int)Math.Round(b.BaseTabItemSize.Width * (1.0f + (FontScaleFactor - 1.0f) * 0.55f)))
					: b.BaseTabItemSize.Width;
				if (tc.ItemSize.Height != targetH || tc.ItemSize.Width != targetW)
				{
					try { tc.ItemSize = new Size(targetW, targetH); } catch { }
				}
			}
		}

		private static void ApplyNode(Control c, UiThemePalette pal, bool isCustomPanel, bool applyFontScaling = true)
		{
			if (c == null || c.IsDisposed) return;

			if (IsCinemaPreviewControl(c))
			{
				// 视频预览画布/播放器容器永远保留深黑影院底，避免浅色主题干扰画面观感
				c.Invalidate();
				return;
			}

			var b = CaptureBaseline(c);
			if (applyFontScaling) ApplyFontAndRowMetrics(c, b);

			if (c is DataGridView dgv)
			{
				dgv.BackgroundColor = pal.CardBg;
				dgv.GridColor = pal.Border;
				dgv.DefaultCellStyle.BackColor = pal.RowEvenBg;
				dgv.DefaultCellStyle.ForeColor = pal.TextPrimary;
				dgv.DefaultCellStyle.SelectionBackColor = pal.RowSelectedBg;
				dgv.DefaultCellStyle.SelectionForeColor = pal.TextPrimary;
				dgv.AlternatingRowsDefaultCellStyle.BackColor = pal.RowOddBg;
				dgv.AlternatingRowsDefaultCellStyle.ForeColor = pal.TextPrimary;
				dgv.AlternatingRowsDefaultCellStyle.SelectionBackColor = pal.RowSelectedBg;
				dgv.AlternatingRowsDefaultCellStyle.SelectionForeColor = pal.TextPrimary;
				dgv.ColumnHeadersDefaultCellStyle.BackColor = pal.TableHeaderBg;
				dgv.ColumnHeadersDefaultCellStyle.ForeColor = pal.TableHeaderFg;
				dgv.ColumnHeadersDefaultCellStyle.SelectionBackColor = pal.TableHeaderBg;
				dgv.ColumnHeadersDefaultCellStyle.SelectionForeColor = pal.TableHeaderFg;
				dgv.EnableHeadersVisualStyles = false;
				dgv.Invalidate();
			}
			else if (c is ListView lv)
			{
				lv.BackColor = pal.CardBg;
				lv.ForeColor = pal.TextPrimary;
				lv.Invalidate();
			}
			else if (c is RichTextBox rtb)
			{
				rtb.BackColor = pal.LogBg;
				rtb.ForeColor = pal.LogText;
			}
			else if (c is TextBox tb)
			{
				tb.BackColor = pal.InputBg;
				tb.ForeColor = tb.ReadOnly && b.BaseForeColor.B > b.BaseForeColor.R + 20 ? pal.LogText : pal.TextPrimary;
			}
			else if (c is NumericUpDown nud)
			{
				nud.BackColor = pal.InputBg;
				nud.ForeColor = pal.TextPrimary;
			}
			else if (c is ComboBox cb)
			{
				cb.BackColor = pal.InputBg;
				cb.ForeColor = pal.TextPrimary;
				cb.Invalidate();
			}
			else if (c is CheckedListBox || c is ListBox)
			{
				c.BackColor = pal.InputBg;
				c.ForeColor = pal.TextPrimary;
			}
			else if (c is Button btn)
			{
				ApplyCustomButtonPalette(btn, b, pal);
			}
			else if (c is CheckBox || c is RadioButton)
			{
				c.ForeColor = RemapTextColor(b.BaseForeColor, pal);
				if (b.BaseBackColor != Color.Transparent && IsDarkNeutralBackground(b.BaseBackColor))
					c.BackColor = pal.IsDark ? b.BaseBackColor : RemapDarkSurfaceToLight(b.BaseBackColor, pal);
			}
			else if (c is Label lbl)
			{
				bool hasStrongBadgeBg = IsStrongAccentBackground(b.BaseBackColor);
				if (hasStrongBadgeBg)
				{
					lbl.BackColor = b.BaseBackColor;
					lbl.ForeColor = Color.White;
				}
				else if (!pal.IsDark && TryMapTintedDarkControl(b.BaseBackColor, pal, out Color tBg, out Color tFg, out _))
				{
					lbl.BackColor = tBg;
					lbl.ForeColor = tFg;
				}
				else
				{
					if (b.BaseBackColor != Color.Transparent && b.BaseBackColor != Color.Empty)
					{
						if (IsDarkNeutralBackground(b.BaseBackColor))
							lbl.BackColor = pal.IsDark ? b.BaseBackColor : RemapDarkSurfaceToLight(b.BaseBackColor, pal);
					}
					lbl.ForeColor = RemapTextColor(b.BaseForeColor, pal);
				}
			}
			else if (c is GroupBox gb)
			{
				gb.BackColor = pal.CardBg;
				gb.ForeColor = pal.TextPrimary;
			}
			else if (c is SplitContainer sc)
			{
				sc.BackColor = pal.SplitterBg;
			}
			else if (c is TrackBar trk)
			{
				if (IsDarkNeutralBackground(b.BaseBackColor))
					trk.BackColor = pal.IsDark ? b.BaseBackColor : RemapDarkSurfaceToLight(b.BaseBackColor, pal);
			}
			else if (c is Panel || c is UserControl || c is TableLayoutPanel || c is FlowLayoutPanel)
			{
				if (b.BaseBackColor != Color.Transparent && b.BaseBackColor != Color.Empty)
				{
					// 保留 1~4px 亮彩色语义细条（如卡片左侧竖条/顶部强调线）；深色暗蓝分割条/边框线则跟随主题边框色
					bool isThinAccentStrip = (c.Width <= 6 || c.Height <= 4)
						&& ColorSaturation(b.BaseBackColor) >= 75
						&& PerceivedLuminance(b.BaseBackColor) >= 80;
					bool isThinDividerOrSplitter = (c.Width <= 8 || c.Height <= 4) && !isThinAccentStrip;
					if (isThinAccentStrip)
					{
						c.BackColor = b.BaseBackColor;
					}
					else if (isThinDividerOrSplitter && (IsDarkNeutralBackground(b.BaseBackColor) || (!pal.IsDark && PerceivedLuminance(b.BaseBackColor) < 110)))
					{
						c.BackColor = c.Width <= 8 && c.Height > 40 ? pal.SplitterBg : pal.Border;
					}
					else if (!pal.IsDark && TryMapTintedDarkControl(b.BaseBackColor, pal, out Color tBg, out Color tFg, out _))
					{
						c.BackColor = tBg;
						c.ForeColor = tFg;
					}
					else if (IsDarkNeutralBackground(b.BaseBackColor))
					{
						c.BackColor = pal.IsDark ? b.BaseBackColor : RemapDarkSurfaceToLight(b.BaseBackColor, pal);
						c.ForeColor = pal.TextPrimary;
					}
					else if (!pal.IsDark && ColorSaturation(b.BaseBackColor) < 30 && PerceivedLuminance(b.BaseBackColor) < 90)
					{
						c.BackColor = pal.CardBg;
						c.ForeColor = pal.TextPrimary;
					}
					else if (pal.IsDark)
					{
						c.BackColor = b.BaseBackColor;
						c.ForeColor = RemapTextColor(b.BaseForeColor, pal);
					}
				}
			}

			foreach (Control child in c.Controls)
			{
				ApplyNode(child, pal, isCustomPanel, applyFontScaling);
			}
		}

		private static void ApplyCustomButtonPalette(Button btn, ControlBaseline b, UiThemePalette pal)
		{
			// 如果是强强调实色按钮（科技蓝、翠绿、警戒红、橙、紫），在所有主题下都保持醒目实色 + 纯白字
			if (IsStrongAccentBackground(b.BaseBackColor))
			{
				Color accentBg = b.BaseBackColor;
				// 避免浅荧光绿/浅天蓝底色配纯白字发虚，自动压深至高对比实色
				if (PerceivedLuminance(accentBg) > 132)
				{
					accentBg = Color.FromArgb(
						(int)(accentBg.R * 0.62),
						(int)(accentBg.G * 0.62),
						(int)(accentBg.B * 0.62));
				}
				btn.BackColor = accentBg;
				btn.ForeColor = Color.White;
				if (b.HasFlatBorderColor)
				{
					try { btn.FlatAppearance.BorderColor = b.BaseFlatBorderColor; } catch { }
				}
				btn.Invalidate();
				return;
			}

			if (pal.IsDark)
			{
				btn.BackColor = b.BaseBackColor;
				btn.ForeColor = RemapTextColor(b.BaseForeColor, pal);
				if (b.HasFlatBorderColor)
				{
					try
					{
						// 稍微提亮过暗的边框，让深色模式下的按钮边界更清楚
						Color bc = b.BaseFlatBorderColor;
						if (PerceivedLuminance(bc) < 58 && ColorSaturation(bc) < 50)
							bc = pal.Border;
						btn.FlatAppearance.BorderColor = bc;
					}
					catch { }
				}
				btn.Invalidate();
				return;
			}

			// 浅白 / 豆沙绿模式
			if (TryMapTintedDarkControl(b.BaseBackColor, pal, out Color tBg, out Color tFg, out Color tBorder))
			{
				btn.BackColor = tBg;
				btn.ForeColor = tFg;
				try { btn.FlatAppearance.BorderColor = tBorder; } catch { }
			}
			else if (IsDarkNeutralBackground(b.BaseBackColor) || ColorSaturation(b.BaseBackColor) < 40)
			{
				btn.BackColor = pal.BtnNeutralTop;
				btn.ForeColor = pal.BtnNeutralText;
				try { btn.FlatAppearance.BorderColor = pal.BtnNeutralBorder; } catch { }
			}
			else
			{
				btn.BackColor = pal.CardAltBg;
				btn.ForeColor = pal.TextPrimary;
				try { btn.FlatAppearance.BorderColor = pal.BorderStrong; } catch { }
			}
			btn.Invalidate();
		}
	}
}
