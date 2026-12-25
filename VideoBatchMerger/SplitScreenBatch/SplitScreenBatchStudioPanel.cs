using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using VideoBatchMerger.ScriptBatch;
using VideoBatchMerger.SmartCompose;

namespace VideoBatchMerger.SplitScreenBatch
{
	/// <summary>
	/// 视频拼屏 · 谷歌表格批量工作台：
	/// 表格拉任务 -> 云盘预下载 -> 逐条可视化构图微调 -> 单遍 GPU 批量合成 -> 自动上传云盘并回填表格
	/// </summary>
	internal sealed class SplitScreenBatchStudioPanel : UserControl
	{
		private static Color DarkBg => UiAppearanceManager.Palette.CanvasBg;
		private static Color PanelBg => UiAppearanceManager.Palette.PanelBg;
		private static Color CardBg => UiAppearanceManager.Palette.CardBg;
		private static Color CardAlt => UiAppearanceManager.Palette.CardAltBg;
		private static Color InputBg => UiAppearanceManager.Palette.InputBg;
		private static Color Border => UiAppearanceManager.Palette.Border;
		private static Color BorderFocus => UiAppearanceManager.Palette.BorderFocus;
		private static Color TextWhite => UiAppearanceManager.Palette.TextPrimary;
		private static Color TextMuted => UiAppearanceManager.Palette.TextMuted;
		private static Color TextDim => UiAppearanceManager.Palette.TextMuted;
		private static Color Cyan => UiAppearanceManager.Palette.SemanticInfo;
		private static readonly Color Blue = Color.FromArgb(37, 99, 235);
		private static readonly Color Teal = Color.FromArgb(13, 148, 136);
		private static readonly Color Violet = Color.FromArgb(124, 58, 237);
		private static readonly Color Green = Color.FromArgb(16, 185, 129);
		private static readonly Color Amber = Color.FromArgb(217, 119, 6);
		private static readonly Color Red = Color.FromArgb(220, 60, 70);

		private static readonly string[] ColumnRoleLabels =
		{
			"（跳过）",
			"区域 1 素材 (主)",
			"区域 2 素材",
			"区域 3 素材",
			"区域 4 素材",
			"区域 5 素材",
			"拼屏模板",
			"成品名称",
			"任务序号",
			"成品链接回填",
			"制作状态回填"
		};

		private sealed class ColMapRow
		{
			public int Index;
			public string Letter;
			public string HeaderText;
			public Panel RowPanel;
			public Label Badge;
			public Label HeaderLabel;
			public DarkComboBox RoleCombo;
		}

		private readonly SplitScreenBatchSettings _settings;
		private readonly SmartComposeSettings _auth;
		private readonly List<SplitScreenBatchTaskItem> _tasks = new List<SplitScreenBatchTaskItem>();
		private SplitScreenBatchTaskItem _current;
		private bool _loadingUi;
		private bool _isBusy;
		private bool _isRendering;
		private CancellationTokenSource _cts;
		private readonly System.Windows.Forms.Timer _saveTimer = new System.Windows.Forms.Timer { Interval = 700 };
		private readonly System.Windows.Forms.Timer _watchTimer = new System.Windows.Forms.Timer { Interval = 10000 };
		private DateTime _nextAutoWatchAt = DateTime.MaxValue;
		private bool _isAutoWatchChecking;

		// 左侧
		private readonly ToolTip _tip = new ToolTip { InitialDelay = 220, ReshowDelay = 100, AutoPopDelay = 18000, ShowAlways = true };
		private Label _lblAuth;
		private Button _btnAuth;
		private TextBox _txtSheetUrl;
		private DarkComboBox _cboTab;
		private readonly ColMapRow[] _azRows = new ColMapRow[26];
		private FlowLayoutPanel _azFlow;
		private SmoothScrollPanel _azScroll;
		private Button _btnShowAllCols;
		private Button _btnAutoMapCols;
		private bool _showAllAZCols;
		private Panel _configPanel;
		private Button _btnToggleConfig;
		private CheckBox _chkAutoWatch;
		private NumericUpDown _numWatchMinutes;
		private Label _lblWatchState;
		private DarkListView _list;
		private int _lastHoverListIdx = -1;
		private Panel _leftPanel;
		private Panel _centerPanel;
		private FlowLayoutPanel _inspectorStack;
		private readonly List<FlowLayoutPanel> _equalButtonRows = new List<FlowLayoutPanel>();

		// 中间
		private SplitScreenBatchCanvasControl _canvas;
		private Label _lblTaskBadge;
		private Label _lblTaskTitle;
		private DarkComboBox _cboLayout;
		private CheckBox _chkSafeZone;
		private Button _btnStagePlayPreview;
		private DarkComboBox _cboPreviewSec;
		private Button _btnStagePlayRegion;
		private Button _btnStagePlayOutput;
		private Label _lblHint;

		// 右侧检查器
		private Panel _inspector;
		private Label _lblRegionTitle;
		private DarkComboBox _cboFit;
		private TrackBar _trkScale, _trkX, _trkY, _trkFeather;
		private Label _lblScale, _lblX, _lblY, _lblRotateState, _lblFeather;
		private Button _btnRotLeft, _btnRotRight, _btnFlipH;
		private NumericUpDown _numVolume;
		private DarkComboBox _cboMainRegion;
		private CheckBox _chkMixAudio;
		private Label _lblRisk;
		private DarkComboBox _cboCanvasSize;
		private NumericUpDown _numBorder;

		// 右侧检查器 · 画中画浮窗布局与样式
		private Control _cardPip;
		private Button _btnSelectPipQuick;
		private Button _btnPipModeWin, _btnPipModeMedia;
		private NumericUpDown _numPipW, _numPipH, _numPipX, _numPipY, _numPipRadius, _numPipBorder;
		private CheckBox _chkPipLockAr;
		private Button _btnPipBorderColor, _btnPipApplyAll, _btnPipReset;

		// 右侧检查器 · 本板块独立视频水印
		private CheckBox _chkWmEnabled, _chkWmStroke;
		private FlowLayoutPanel _pnlWmBody, _pnlWmText, _pnlWmImage;
		private DarkComboBox _cboWmType, _cboWmPos;
		private TextBox _txtWmText, _txtWmImgPath;
		private NumericUpDown _numWmFontSize, _numWmTextOpacity, _numWmImgScale, _numWmImgOpacity, _numWmOffX, _numWmOffY;
		private Button _btnWmColor, _btnWmPickImg;

		// 底部
		private CheckBox _chkUpload, _chkKeepLocal, _chkOnlyConfirmed, _chkQcEnabled, _chkAutoCleanup;
		private TextBox _txtDriveFolder, _txtLocalDir;
		private DarkComboBox _cboBitrate;
		private NumericUpDown _numUploadConcurrency;
		private ProgressBar _progress;
		private Label _lblStatus;
		private Button _btnStart, _btnStop, _btnRetryUpload, _btnDownload, _btnFetch, _btnPreview, _btnConfirm, _btnApplyAll, _btnResetRegion, _btnOpenCache, _btnClearCache;
		private TextBox _txtLog;

		static SplitScreenBatchStudioPanel()
		{
			// .NET Framework 默认同域名并发连接上限为 2，提升至 32 确保 4~8 路谷歌云盘真并发上传
			try
			{
				if (System.Net.ServicePointManager.DefaultConnectionLimit < 32)
					System.Net.ServicePointManager.DefaultConnectionLimit = 32;
			}
			catch { }
		}

		public SplitScreenBatchStudioPanel()
		{
			_settings = SplitScreenBatchSettings.Load();
			_auth = SmartComposeSettings.Load();
			Dock = DockStyle.Fill;
			BackColor = DarkBg;
			ForeColor = TextWhite;
			Font = new Font("Microsoft YaHei UI", 9f);

			BuildUi();
			LoadSettingsToUi();
			UpdateAuthLabel();
			RefreshCacheStatsLabel();
			SyncAutoWatchSchedule(resetNow: true);

			_saveTimer.Tick += (_, _) => { _saveTimer.Stop(); PersistCurrentTaskOverride(true); };
			_watchTimer.Tick += async (_, _) => await OnAutoWatchTickAsync();
			_watchTimer.Start();
			Disposed += (_, _) => { _saveTimer.Dispose(); _watchTimer.Dispose(); _tip.Dispose(); _cts?.Cancel(); };
		}

		// ===================================================================
		// UI 构建
		// ===================================================================
		private static Button MakeBtn(string text, Color bg, Color fg, int w, int h, Color? borderColor = null)
		{
			var b = new Button
			{
				Text = text,
				Width = w,
				Height = h,
				FlatStyle = FlatStyle.Flat,
				BackColor = bg,
				ForeColor = fg,
				Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				UseMnemonic = false,
				Margin = new Padding(0, 0, 6, 0)
			};
			b.FlatAppearance.BorderSize = borderColor.HasValue ? 1 : 0;
			if (borderColor.HasValue) b.FlatAppearance.BorderColor = borderColor.Value;
			b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg, 0.14f);
			b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(bg, 0.08f);
			return b;
		}

		private static Label MakeLabel(string text, bool muted = true, float size = 8.4f, bool bold = false)
		{
			return new Label
			{
				Text = text,
				AutoSize = true,
				UseMnemonic = false,
				ForeColor = muted ? TextMuted : TextWhite,
				Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
				Margin = new Padding(0, 5, 6, 2)
			};
		}

		private static DarkComboBox MakeCombo(int w)
		{
			return new DarkComboBox
			{
				Width = w,
				Margin = new Padding(0, 2, 6, 2)
			};
		}

		private static TextBox MakeText(int w)
		{
			return new TextBox
			{
				Width = w,
				BackColor = InputBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.FixedSingle,
				Margin = new Padding(0, 2, 6, 2)
			};
		}

		private static NumericUpDown MakeNum(decimal min, decimal max, decimal val, int w)
		{
			return new NumericUpDown
			{
				Minimum = min,
				Maximum = max,
				Value = val,
				Width = w,
				BackColor = InputBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.FixedSingle,
				Margin = new Padding(0, 2, 6, 0)
			};
		}

		private static Panel MakeCard(string title, Color accent, Control body, int width = 290)
		{
			var card = new StudioCard
			{
				Width = width,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = accent,
				Padding = new Padding(10, 8, 10, 10),
				Margin = new Padding(0, 0, 0, 8)
			};

			var inner = new FlowLayoutPanel
			{
				AutoSize = true,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Width = width - 22,
				Margin = Padding.Empty,
				Padding = Padding.Empty
			};

			if (!string.IsNullOrEmpty(title))
			{
				var hdr = new Label
				{
					Text = title,
					AutoSize = false,
					Width = width - 24,
					Height = 20,
					ForeColor = accent,
					Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold),
					Margin = new Padding(0, 0, 0, 4),
					UseMnemonic = false
				};
				inner.Controls.Add(hdr);
				inner.Controls.Add(new Panel { Width = width - 24, Height = 1, BackColor = Border, Margin = new Padding(0, 0, 0, 6) });
			}

			inner.Controls.Add(body);
			card.Controls.Add(inner);
			return card;
		}

		private void BuildUi()
		{
			SuspendLayout();

			// ---------- 底部指挥台 ----------
			var bottom = new Panel { Dock = DockStyle.Bottom, Height = 128, BackColor = PanelBg, Padding = new Padding(12, 6, 12, 8) };
			var bottomLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Border };

			var opts = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, WrapContents = false, AutoScroll = false, Padding = new Padding(0, 4, 0, 0) };
			_chkUpload = new CheckBox { Text = "☁ 自动上传云盘并回填", AutoSize = true, Checked = true, ForeColor = Cyan, Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold), Margin = new Padding(0, 4, 12, 0) };
			_chkKeepLocal = new CheckBox { Text = "本地留一份", AutoSize = true, ForeColor = TextWhite, Margin = new Padding(0, 4, 12, 0) };
			_chkOnlyConfirmed = new CheckBox { Text = "✓ 仅合成已确认", AutoSize = true, ForeColor = TextWhite, Margin = new Padding(0, 4, 12, 0) };
			_chkQcEnabled = new CheckBox { Text = "✓ 成片质检(坏片拦截)", AutoSize = true, Checked = true, ForeColor = Color.FromArgb(110, 231, 183), Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold), Margin = new Padding(0, 4, 12, 0) };
			_chkAutoCleanup = new CheckBox { Text = "合成后清理源素材", AutoSize = true, Checked = true, ForeColor = TextWhite, Margin = new Padding(0, 4, 14, 0) };
			opts.Controls.Add(_chkUpload);
			opts.Controls.Add(_chkKeepLocal);
			opts.Controls.Add(_chkOnlyConfirmed);
			opts.Controls.Add(_chkQcEnabled);
			opts.Controls.Add(_chkAutoCleanup);
			opts.Controls.Add(MakeLabel("导出画质"));
			_cboBitrate = MakeCombo(100);
			_cboBitrate.Items.AddRange(new object[] { "极速 3.2M", "均衡 4.8M", "臻彩 6.5M" });
			opts.Controls.Add(_cboBitrate);
			opts.Controls.Add(MakeLabel("并发上传"));
			_numUploadConcurrency = MakeNum(1, 8, 4, 44);
			_numUploadConcurrency.Margin = new Padding(0, 1, 2, 0);
			_tip.SetToolTip(_numUploadConcurrency, "同时上传到谷歌云盘的最大并发通道数（建议 4~6 路，带宽充足可开到 8 路）");
			_numUploadConcurrency.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.UploadConcurrency = (int)_numUploadConcurrency.Value;
				_settings.Save();
			};
			opts.Controls.Add(_numUploadConcurrency);
			opts.Controls.Add(MakeLabel("路", size: 8.1f));

			var paths = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, WrapContents = false, Padding = new Padding(0, 2, 0, 0) };
			paths.Controls.Add(MakeLabel("云盘成品目录"));
			_txtDriveFolder = MakeText(236);
			paths.Controls.Add(_txtDriveFolder);
			paths.Controls.Add(MakeLabel("本地目录"));
			_txtLocalDir = MakeText(206);
			paths.Controls.Add(_txtLocalDir);
			var btnBrowse = MakeBtn("浏览", CardAlt, TextWhite, 52, 24, Border);
			btnBrowse.Click += (_, _) =>
			{
				using var dlg = new FolderBrowserDialog { Description = "选择拼屏成品本地保存目录" };
				if (dlg.ShowDialog(this) == DialogResult.OK) _txtLocalDir.Text = dlg.SelectedPath;
			};
			paths.Controls.Add(btnBrowse);
			_btnOpenCache = MakeBtn("打开缓存", CardAlt, Cyan, 74, 24, Border);
			_btnOpenCache.Click += (_, _) => OpenCacheFolder();
			paths.Controls.Add(_btnOpenCache);
			_btnClearCache = MakeBtn("清理缓存 (0.0 MB)", Color.FromArgb(46, 24, 34), Color.FromArgb(252, 165, 165), 136, 24, Color.FromArgb(108, 46, 62));
			_btnClearCache.Click += (_, _) => ClearUnusedCacheNow();
			paths.Controls.Add(_btnClearCache);

			var runRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 0) };
			runRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
			runRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
			runRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 134));
			runRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
			runRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			_btnStart = MakeBtn("▶ 开始批量合成", Green, Color.White, 140, 34);
			_btnStart.Dock = DockStyle.Fill;
			_btnStart.Margin = new Padding(0, 3, 6, 3);
			_btnStart.Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold);
			_btnStart.Click += async (_, _) => await StartBatchAsync();
			_btnStop = MakeBtn("■ 停止", Color.FromArgb(153, 38, 48), Color.White, 74, 34, Color.FromArgb(220, 60, 70));
			_btnStop.Dock = DockStyle.Fill;
			_btnStop.Margin = new Padding(0, 3, 6, 3);
			_btnStop.Enabled = false;
			_btnStop.Click += (_, _) => { _cts?.Cancel(); AppendLog("已请求停止，当前条渲染结束后退出。"); };
			_btnRetryUpload = MakeBtn("↻ 仅重传失败项", Color.FromArgb(14, 52, 74), Color.FromArgb(125, 211, 252), 128, 34, Color.FromArgb(14, 116, 144));
			_btnRetryUpload.Dock = DockStyle.Fill;
			_btnRetryUpload.Margin = new Padding(0, 3, 8, 3);
			_btnRetryUpload.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
			_tip.SetToolTip(_btnRetryUpload, "直接将已合成的本地成片重新上传至谷歌云盘并回填表格，无需重新渲染");
			_btnRetryUpload.Click += async (_, _) => await RetryFailedUploadsAsync();
			_progress = new ProgressBar { Dock = DockStyle.Fill, Margin = new Padding(2, 12, 10, 12), Style = ProgressBarStyle.Continuous };
			_lblStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Cyan, Font = new Font("Microsoft YaHei UI", 8.5f), Text = "待命：点击左侧【读取表头】与【拉取任务表】开始。", AutoEllipsis = true, UseMnemonic = false };
			runRow.Controls.Add(_btnStart, 0, 0);
			runRow.Controls.Add(_btnStop, 1, 0);
			runRow.Controls.Add(_btnRetryUpload, 2, 0);
			runRow.Controls.Add(_progress, 3, 0);
			runRow.Controls.Add(_lblStatus, 4, 0);

			bottom.Controls.Add(runRow);
			bottom.Controls.Add(paths);
			bottom.Controls.Add(opts);
			bottom.Controls.Add(bottomLine);

			// ---------- 极简暗色日志条（可拖动顶部边缘调整高度） ----------
			_txtLog = new TextBox
			{
				Dock = DockStyle.Bottom,
				Height = Math.Max(36, Math.Min(240, _settings.LogPanelHeight)),
				Multiline = true,
				ReadOnly = true,
				ScrollBars = ScrollBars.Vertical,
				BackColor = Color.FromArgb(6, 9, 17),
				ForeColor = Color.FromArgb(125, 195, 250),
				BorderStyle = BorderStyle.FixedSingle,
				Font = new Font("Consolas", 8.2f)
			};
			var logSplit = MakeStudioSplitter(DockStyle.Bottom, 36, 260);
			logSplit.SplitterMoved += (_, _) =>
			{
				_settings.LogPanelHeight = Math.Max(36, Math.Min(240, _txtLog.Height));
				_settings.Save();
			};

			// ---------- 右侧参数检查器（可拖动左侧边缘调整宽度，卡片与控件等比自适应不挤压） ----------
			_inspector = new SmoothScrollPanel { Dock = DockStyle.Right, Width = Math.Max(268, Math.Min(520, _settings.RightPanelWidth)), BackColor = PanelBg, Padding = new Padding(10, 8, 10, 8), AutoScroll = true };
			BuildInspector();
			_inspector.Resize += (_, _) => ReflowInspectorLayout();
			var rightSplit = MakeStudioSplitter(DockStyle.Right, 268, 420);
			rightSplit.SplitterMoved += (_, _) =>
			{
				_settings.RightPanelWidth = Math.Max(268, Math.Min(520, _inspector.Width));
				ReflowInspectorLayout();
				_settings.Save();
			};

			// ---------- 左侧表格与任务面板（可拖动右侧边缘调整宽度，列表列宽与字体等比自适应） ----------
			_leftPanel = new Panel { Dock = DockStyle.Left, Width = Math.Max(340, Math.Min(760, _settings.LeftPanelWidth)), BackColor = PanelBg, Padding = new Padding(10, 8, 8, 8) };
			BuildLeft(_leftPanel);
			_leftPanel.Resize += (_, _) => ReflowLeftPanelLayout();
			var leftSplit = MakeStudioSplitter(DockStyle.Left, 340, 420);
			leftSplit.SplitterMoved += (_, _) =>
			{
				_settings.LeftPanelWidth = Math.Max(340, Math.Min(760, _leftPanel.Width));
				ReflowLeftPanelLayout();
				_settings.Save();
			};

			// ---------- 中间预览舞台 ----------
			_centerPanel = new Panel { Dock = DockStyle.Fill, BackColor = DarkBg, Padding = new Padding(10, 8, 10, 6) };
			var center = _centerPanel;
			center.Resize += (_, _) => ReflowCenterLayout();
			var centerTopCard = new StudioCard
			{
				Dock = DockStyle.Top,
				Height = 44,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Cyan,
				Padding = new Padding(10, 7, 10, 6)
			};
			var centerTopFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
			_lblTaskBadge = new Label
			{
				AutoSize = false,
				Width = 42,
				Height = 24,
				TextAlign = ContentAlignment.MiddleCenter,
				BackColor = Color.FromArgb(20, 56, 92),
				ForeColor = Cyan,
				Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
				Text = "—",
				Margin = new Padding(0, 2, 8, 0)
			};
			_lblTaskTitle = new Label
			{
				AutoSize = false,
				Width = 175,
				Height = 24,
				TextAlign = ContentAlignment.MiddleLeft,
				ForeColor = TextWhite,
				Font = new Font("Microsoft YaHei UI", 9.6f, FontStyle.Bold),
				Margin = new Padding(0, 2, 8, 0),
				Text = "未选择任务",
				AutoEllipsis = true,
				UseMnemonic = false
			};
			centerTopFlow.Controls.Add(_lblTaskBadge);
			centerTopFlow.Controls.Add(_lblTaskTitle);
			centerTopFlow.Controls.Add(MakeLabel("模板", bold: true));
			_cboLayout = MakeCombo(216);
			foreach (var l in SplitScreenBatchLayoutCatalog.Layouts) _cboLayout.Items.Add(l);
			_cboLayout.SelectedIndexChanged += OnLayoutChanged;
			centerTopFlow.Controls.Add(_cboLayout);
			_chkSafeZone = new CheckBox
			{
				Text = "⊞ 安全区",
				AutoSize = true,
				ForeColor = Color.FromArgb(253, 164, 175),
				Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold),
				Margin = new Padding(8, 5, 0, 0)
			};
			_tip.SetToolTip(_chkSafeZone, "显示 Reels / TikTok 底部文案栏与右侧互动按钮参考线（仅预览提示，绝不烧入成片）");
			_chkSafeZone.CheckedChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.ShowSafeZoneGuide = _chkSafeZone.Checked;
				_canvas.ShowSafeZoneGuide = _chkSafeZone.Checked;
				_settings.Save();
			};
			centerTopFlow.Controls.Add(_chkSafeZone);
			centerTopCard.Controls.Add(centerTopFlow);

			var hintBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 28, WrapContents = false, Padding = new Padding(2, 4, 2, 0) };
			void AddChip(string text, Color fg)
			{
				var chip = new Label
				{
					AutoSize = true,
					Text = text,
					ForeColor = fg,
					BackColor = CardBg,
					Padding = new Padding(7, 2, 7, 2),
					Margin = new Padding(0, 0, 6, 0),
					Font = new Font("Microsoft YaHei UI", 7.8f),
					UseMnemonic = false
				};
				hintBar.Controls.Add(chip);
			}
			AddChip("点击选区域", Cyan);
			AddChip("画中画拖窗/拖8角缩放", Color.FromArgb(34, 211, 238));
			AddChip("双击切移窗/调人", TextWhite);
			AddChip("滚轮缩放", TextWhite);
			AddChip("按住水印直拖", Color.FromArgb(110, 231, 183));
			_lblHint = new Label { AutoSize = true, Text = "按 Ctrl 拖小窗可关闭磁吸", ForeColor = TextDim, Margin = new Padding(4, 3, 0, 0), Font = new Font("Microsoft YaHei UI", 7.8f), UseMnemonic = false };
			hintBar.Controls.Add(_lblHint);

			var playerBar = new StudioCard
			{
				Dock = DockStyle.Bottom,
				Height = 42,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Blue,
				Padding = new Padding(10, 6, 8, 6),
				Margin = new Padding(0, 4, 0, 2)
			};
			var playerFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
			_btnStagePlayPreview = MakeBtn("▶ 播放拼屏预览 (带声音)", Blue, Color.White, 178, 27);
			_btnStagePlayPreview.Click += async (_, _) => await PreviewSampleAsync();
			_cboPreviewSec = MakeCombo(94);
			_cboPreviewSec.Items.AddRange(new object[] { "前 5 秒", "前 10 秒", "前 15 秒", "完整时长" });
			_cboPreviewSec.SelectedIndex = 1;
			_btnStagePlayRegion = MakeBtn("▶ 播放选中原片", CardAlt, Cyan, 122, 27, Border);
			_btnStagePlayRegion.Click += (_, _) => PlaySelectedRegionSource();
			_btnStagePlayOutput = MakeBtn("▶ 播放本地成品", Color.FromArgb(16, 62, 52), Color.FromArgb(110, 231, 183), 116, 27, Color.FromArgb(24, 110, 86));
			_btnStagePlayOutput.Enabled = false;
			_btnStagePlayOutput.Click += (_, _) => PlayCurrentOutputVideo();
			playerFlow.Controls.Add(_btnStagePlayPreview);
			playerFlow.Controls.Add(_cboPreviewSec);
			playerFlow.Controls.Add(_btnStagePlayRegion);
			playerFlow.Controls.Add(_btnStagePlayOutput);
			playerBar.Controls.Add(playerFlow);

			_canvas = new SplitScreenBatchCanvasControl { Dock = DockStyle.Fill };
			_canvas.SelectedRegionChanged += _ => { SyncInspectorFromState(); UpdateStagePlayerButtons(); };
			_canvas.RegionViewChanged += _ => { SyncInspectorFromState(); ScheduleSave(); UpdateRiskLabel(); };
			_canvas.WatermarkDragged += OnCanvasWatermarkDragged;
			_canvas.PipEditModeChanged += _ => SyncPipModeButtons();

			center.Controls.Add(_canvas);
			center.Controls.Add(playerBar);
			center.Controls.Add(hintBar);
			center.Controls.Add(centerTopCard);

			Controls.Add(center);
			Controls.Add(rightSplit);
			Controls.Add(_inspector);
			Controls.Add(leftSplit);
			Controls.Add(_leftPanel);
			Controls.Add(logSplit);
			Controls.Add(_txtLog);
			Controls.Add(bottom);

			ResumeLayout(true);
			ReflowLeftPanelLayout();
			ReflowInspectorLayout();
			ReflowCenterLayout();
		}

		public void RefreshAppearance()
		{
			if (IsDisposed) return;
			SuspendLayout();
			try
			{
				UiAppearanceManager.ApplyToCustomSubtree(this);
				UpdateStudioCardsRecursive(this);
				if (_list != null)
				{
					_list.BackColor = CardBg;
					_list.ForeColor = TextWhite;
					_list.ScaleFontSize = UiAppearanceManager.ScaleFontSize(8.8f);
					int targetRowH = UiAppearanceManager.FontScaleLevel switch
					{
						UiFontScaleLevel.Comfort => 30,
						UiFontScaleLevel.Senior => 35,
						_ => 26
					};
					if (_list.SmallImageList != null && _list.SmallImageList.ImageSize.Height != targetRowH)
					{
						_list.SmallImageList.ImageSize = new Size(1, targetRowH);
					}
					_list.Invalidate();
				}
				ReflowLeftPanelLayout();
				ReflowInspectorLayout();
				ReflowCenterLayout();
			}
			finally
			{
				ResumeLayout(true);
				Invalidate(true);
			}
		}

		private static void UpdateStudioCardsRecursive(Control root)
		{
			if (root == null) return;
			foreach (Control c in root.Controls)
			{
				if (c is StudioCard sc)
				{
					sc.BorderColor = Border;
					sc.Invalidate();
				}
				else if (c is Splitter sp)
				{
					sp.BackColor = UiAppearanceManager.Palette.SplitterBg;
					sp.Invalidate();
				}
				UpdateStudioCardsRecursive(c);
			}
		}

		private Splitter MakeStudioSplitter(DockStyle dock, int minSize, int minExtra)
		{
			bool horiz = dock == DockStyle.Bottom || dock == DockStyle.Top;
			var sp = new Splitter
			{
				Dock = dock,
				Width = horiz ? 5 : 5,
				Height = horiz ? 5 : 5,
				BackColor = UiAppearanceManager.Palette.SplitterBg,
				MinSize = minSize,
				MinExtra = minExtra,
				Cursor = horiz ? Cursors.SizeNS : Cursors.SizeWE
			};
			bool hovered = false;
			sp.MouseEnter += (_, _) => { hovered = true; sp.BackColor = UiAppearanceManager.Palette.BorderFocus; sp.Invalidate(); };
			sp.MouseLeave += (_, _) => { hovered = false; sp.BackColor = UiAppearanceManager.Palette.SplitterBg; sp.Invalidate(); };
			sp.Paint += (_, e) =>
			{
				using var br = new SolidBrush(hovered ? UiAppearanceManager.Palette.AccentPrimary : UiAppearanceManager.Palette.BorderStrong);
				if (horiz)
				{
					int cx = sp.Width / 2;
					e.Graphics.FillRectangle(br, cx - 22, 1, 44, 3);
				}
				else
				{
					int cy = sp.Height / 2;
					e.Graphics.FillRectangle(br, 1, cy - 22, 3, 44);
				}
			};
			return sp;
		}

		private void BuildLeft(Panel host)
		{
			// 账号状态胶囊条
			var authCard = new StudioCard
			{
				Dock = DockStyle.Top,
				Height = 38,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Green,
				Padding = new Padding(10, 6, 8, 6),
				Margin = new Padding(0, 0, 0, 6)
			};
			var authTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
			authTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			authTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114f));
			_lblAuth = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold), Text = "● Google：检测中", AutoEllipsis = true, UseMnemonic = false };
			_btnAuth = MakeBtn("绑定 / 重新绑定", CardAlt, TextWhite, 108, 24, Border);
			_btnAuth.Dock = DockStyle.Fill;
			_btnAuth.Margin = Padding.Empty;
			_btnAuth.Click += async (_, _) => await AuthorizeAsync();
			authTbl.Controls.Add(_lblAuth, 0, 0);
			authTbl.Controls.Add(_btnAuth, 1, 0);
			authCard.Controls.Add(authTbl);

			// 折叠标题按钮
			var cfgSpacer = new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Color.Transparent };
			_btnToggleConfig = MakeBtn("▾  ① 表格与 A–Z 列映射配置", CardAlt, Cyan, 448, 28, Border);
			_btnToggleConfig.TextAlign = ContentAlignment.MiddleLeft;
			_btnToggleConfig.Padding = new Padding(6, 0, 0, 0);
			_btnToggleConfig.Dock = DockStyle.Top;
			_btnToggleConfig.Click += (_, _) =>
			{
				_configPanel.Visible = !_configPanel.Visible;
				_btnToggleConfig.Text = (_configPanel.Visible ? "▾" : "▸") + "  ① 表格与 A–Z 列映射配置";
			};

			// 表格与 A–Z 列映射卡片
			_configPanel = new StudioCard
			{
				Dock = DockStyle.Top,
				Height = 326,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Blue,
				Padding = new Padding(8, 8, 8, 8)
			};

			// 顶部 链接 + 工作表 + 工具栏
			var cfgTop = new TableLayoutPanel { Dock = DockStyle.Top, Height = 64, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
			cfgTop.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
			cfgTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			cfgTop.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
			cfgTop.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

			cfgTop.Controls.Add(MakeLabel("表格链接", size: 8.1f), 0, 0);
			var urlRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
			urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80f));
			_txtSheetUrl = MakeText(160);
			_txtSheetUrl.Dock = DockStyle.Fill;
			_txtSheetUrl.Margin = new Padding(0, 3, 6, 3);
			var btnHeaders = MakeBtn("读取表头", Blue, Color.White, 76, 24);
			btnHeaders.Dock = DockStyle.Fill;
			btnHeaders.Margin = new Padding(0, 2, 0, 3);
			btnHeaders.Click += async (_, _) => await LoadHeadersAsync();
			urlRow.Controls.Add(_txtSheetUrl, 0, 0);
			urlRow.Controls.Add(btnHeaders, 1, 0);
			cfgTop.Controls.Add(urlRow, 1, 0);

			cfgTop.Controls.Add(MakeLabel("工作表", size: 8.1f), 0, 1);
			_cboTab = MakeCombo(200);
			_cboTab.Dock = DockStyle.Fill;
			_cboTab.Margin = new Padding(0, 3, 0, 2);
			_cboTab.SelectedIndexChanged += async (_, _) =>
			{
				if (_loadingUi) return;
				_settings.SheetTabName = _cboTab.SelectedItem?.ToString() ?? string.Empty;
				SaveSettingsFromUi();
				await LoadHeadersAsync(false);
			};
			cfgTop.Controls.Add(_cboTab, 1, 1);

			// A-Z 工具条
			var azBar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 28, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 2, 0, 2) };
			azBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
			azBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			azBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
			azBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
			azBar.Controls.Add(new Label { Text = "列号", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = TextDim, Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold) }, 0, 0);
			azBar.Controls.Add(new Label { Text = "读取到的表头  →  下拉选择字段用途", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = TextDim, Font = new Font("Microsoft YaHei UI", 7.8f) }, 1, 0);
			_btnAutoMapCols = MakeBtn("自动匹配", Color.FromArgb(20, 56, 92), Cyan, 72, 22, Color.FromArgb(40, 100, 150));
			_btnAutoMapCols.Dock = DockStyle.Fill;
			_btnAutoMapCols.Font = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Bold);
			_btnAutoMapCols.Margin = new Padding(0, 1, 4, 1);
			_btnAutoMapCols.Click += (_, _) => ReAutoMapCurrentHeaders();
			_btnShowAllCols = MakeBtn("展开 A–Z", CardAlt, TextMuted, 82, 22, Border);
			_btnShowAllCols.Dock = DockStyle.Fill;
			_btnShowAllCols.Font = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Bold);
			_btnShowAllCols.Margin = new Padding(0, 1, 0, 1);
			_btnShowAllCols.Click += (_, _) =>
			{
				_showAllAZCols = !_showAllAZCols;
				_btnShowAllCols.Text = _showAllAZCols ? "只看有表头" : "展开 A–Z";
				RefreshAzRowVisibility();
			};
			azBar.Controls.Add(_btnAutoMapCols, 2, 0);
			azBar.Controls.Add(_btnShowAllCols, 3, 0);

			// A–Z 映射滚动列表（SmoothScrollPanel 拖动边缘滑杆实时跟手）
			_azScroll = new SmoothScrollPanel
			{
				Dock = DockStyle.Fill,
				BackColor = InputBg,
				AutoScroll = true,
				Padding = new Padding(3, 3, 3, 3)
			};
			_azFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				BackColor = InputBg,
				Padding = Padding.Empty,
				Margin = Padding.Empty
			};
			for (int i = 0; i < 26; i++)
			{
				int idx = i;
				string letter = GoogleWorkspaceClient.ColumnIndexToLetter(i);
				var rowPanel = new Panel
				{
					Width = 420,
					Height = 29,
					BackColor = i % 2 == 0 ? Color.FromArgb(15, 23, 39) : Color.FromArgb(18, 27, 45),
					Margin = new Padding(0, 0, 0, 2),
					Padding = new Padding(3, 2, 3, 2)
				};
				var badge = new Label
				{
					Text = letter,
					Width = 28,
					Height = 23,
					Location = new Point(3, 3),
					TextAlign = ContentAlignment.MiddleCenter,
					BackColor = CardAlt,
					ForeColor = TextDim,
					Font = new Font("Consolas", 9.2f, FontStyle.Bold)
				};
				var hdrLbl = new Label
				{
					Text = "—",
					Width = 210,
					Height = 23,
					Location = new Point(38, 3),
					TextAlign = ContentAlignment.MiddleLeft,
					ForeColor = TextDim,
					Font = new Font("Microsoft YaHei UI", 8.2f),
					AutoEllipsis = true,
					UseMnemonic = false
				};
				var roleCbo = new DarkComboBox
				{
					Width = 152,
					Location = new Point(256, 3)
				};
				roleCbo.Items.AddRange(ColumnRoleLabels);
				roleCbo.SelectedIndex = 0;
				roleCbo.SelectedIndexChanged += (_, _) => OnAzRoleChanged(idx);

				rowPanel.Controls.Add(badge);
				rowPanel.Controls.Add(hdrLbl);
				rowPanel.Controls.Add(roleCbo);
				_azFlow.Controls.Add(rowPanel);
				_azRows[i] = new ColMapRow
				{
					Index = i,
					Letter = letter,
					HeaderText = string.Empty,
					RowPanel = rowPanel,
					Badge = badge,
					HeaderLabel = hdrLbl,
					RoleCombo = roleCbo
				};
			}
			_azScroll.Controls.Add(_azFlow);
			_azScroll.SizeChanged += (_, _) => LayoutAzRowWidths();

			_configPanel.Controls.Add(_azScroll);
			_configPanel.Controls.Add(azBar);
			_configPanel.Controls.Add(cfgTop);

			// 双列全宽主操作按钮
			var actRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 6, 0, 2) };
			actRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
			actRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
			_btnFetch = MakeBtn("↓ 拉取任务表", Blue, Color.White, 130, 30);
			_btnFetch.Dock = DockStyle.Fill;
			_btnFetch.Margin = new Padding(0, 0, 4, 0);
			_btnFetch.Click += async (_, _) => await FetchTasksAsync();
			_btnDownload = MakeBtn("↓ 预下载全部素材", CardAlt, Cyan, 150, 30, Color.FromArgb(46, 86, 130));
			_btnDownload.Dock = DockStyle.Fill;
			_btnDownload.Margin = new Padding(4, 0, 0, 0);
			_btnDownload.Click += async (_, _) => await PreDownloadAllAsync();
			actRow.Controls.Add(_btnFetch, 0, 0);
			actRow.Controls.Add(_btnDownload, 1, 0);

			// 定时自动巡检条
			var watchBar = new StudioCard
			{
				Dock = DockStyle.Top,
				Height = 32,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Teal,
				Padding = new Padding(8, 3, 8, 3),
				Margin = new Padding(0, 4, 0, 4)
			};
			var watchRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
			_chkAutoWatch = new CheckBox
			{
				Text = "定时自动拉取并预下载",
				AutoSize = true,
				ForeColor = Cyan,
				Font = new Font("Microsoft YaHei UI", 8.1f, FontStyle.Bold),
				Margin = new Padding(0, 3, 6, 0)
			};
			_chkAutoWatch.CheckedChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.AutoWatchEnabled = _chkAutoWatch.Checked;
				SaveSettingsFromUi();
				SyncAutoWatchSchedule(resetNow: true);
			};
			_numWatchMinutes = MakeNum(1, 120, 10, 48);
			_numWatchMinutes.Margin = new Padding(0, 1, 4, 0);
			_numWatchMinutes.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.AutoWatchIntervalMinutes = (int)_numWatchMinutes.Value;
				SaveSettingsFromUi();
				SyncAutoWatchSchedule(resetNow: true);
			};
			_lblWatchState = new Label
			{
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 7.9f),
				Margin = new Padding(2, 4, 0, 0),
				Text = "分钟 · 已关闭"
			};
			watchRow.Controls.Add(_chkAutoWatch);
			watchRow.Controls.Add(_numWatchMinutes);
			watchRow.Controls.Add(_lblWatchState);
			watchBar.Controls.Add(watchRow);

			// 现代暗色任务列表
			var listWrap = new StudioCard
			{
				Dock = DockStyle.Fill,
				BackColor = CardBg,
				BorderColor = Border,
				AccentColor = Color.Transparent,
				Padding = new Padding(1)
			};
			_list = new DarkListView
			{
				Dock = DockStyle.Fill,
				View = View.Details,
				FullRowSelect = true,
				CheckBoxes = true,
				HideSelection = false,
				MultiSelect = false,
				BackColor = CardBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.None,
				GridLines = false,
				OwnerDraw = true,
				HeaderStyle = ColumnHeaderStyle.Nonclickable
			};
			_list.Columns.Add("#", 46);
			_list.Columns.Add("任务", 118);
			_list.Columns.Add("模板", 82);
			_list.Columns.Add("状态", 124);
			_list.Columns.Add("质检", 74);
			_list.ItemCheck += (_, e) =>
			{
				if (_isRendering) e.NewValue = e.CurrentValue;
			};
			_list.ItemChecked += (_, e) =>
			{
				if (e.Item?.Tag is SplitScreenBatchTaskItem t) t.Selected = e.Item.Checked;
			};
			_list.SelectedIndexChanged += (_, _) =>
			{
				if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is SplitScreenBatchTaskItem t)
				{
					SelectTask(t);
					if (!_isRendering && !string.IsNullOrWhiteSpace(t.ErrorMessage))
					{
						string hint = DiagnoseErrorHint(t.ErrorMessage, t.Status);
						SetStatus($"[{t.TaskName}] {t.Status}：{hint}（{Truncate(t.ErrorMessage, 110)}）");
					}
				}
			};
			_list.MouseMove += OnTaskListMouseMove;
			_list.MouseLeave += (_, _) =>
			{
				if (_lastHoverListIdx != -1)
				{
					_lastHoverListIdx = -1;
					_tip.SetToolTip(_list, string.Empty);
				}
			};
			_list.MouseDoubleClick += OnTaskListMouseDoubleClick;
			_list.Resize += (_, _) => ReflowTaskListColumns();
			listWrap.Controls.Add(_list);

			host.Controls.Add(listWrap);
			host.Controls.Add(watchBar);
			host.Controls.Add(actRow);
			host.Controls.Add(_configPanel);
			host.Controls.Add(_btnToggleConfig);
			host.Controls.Add(cfgSpacer);
			host.Controls.Add(authCard);
		}

		private void LayoutAzRowWidths()
		{
			if (_azScroll == null || _azFlow == null) return;
			int usable = Math.Max(300, _azScroll.ClientSize.Width - 10);
			_azFlow.Width = usable;
			int comboW = Math.Max(128, Math.Min(195, (int)Math.Round(usable * 0.36)));
			for (int i = 0; i < 26; i++)
			{
				var row = _azRows[i];
				if (row == null) continue;
				row.RowPanel.Width = usable;
				int hdrW = Math.Max(70, usable - 38 - comboW - 12);
				row.HeaderLabel.Width = hdrW;
				row.RoleCombo.Width = comboW;
				row.RoleCombo.Left = usable - comboW - 4;
			}
		}

		// ===================================================================
		// 区块拖拽自适应排版（等比例拉伸列宽、卡片与控件，绝不挤压文字）
		// ===================================================================
		private void ReflowLeftPanelLayout()
		{
			LayoutAzRowWidths();
			ReflowTaskListColumns();
		}

		private void ReflowTaskListColumns()
		{
			if (_list == null || _list.Columns.Count < 5) return;
			int avail = Math.Max(310, _list.ClientSize.Width - 2);
			// 按黄金权重等比分配 5 列宽度，同时随区域宽窄微调字号避免挤压
			float scale = Math.Max(0.92f, Math.Min(1.16f, avail / 446f));
			_list.ScaleFontSize = Math.Min(13.5f, UiAppearanceManager.ScaleFontSize(8.6f * scale));

			int c0 = Math.Max(42, (int)Math.Round(avail * 0.105));
			int c2 = Math.Max(72, (int)Math.Round(avail * 0.185));
			int c3 = Math.Max(108, (int)Math.Round(avail * 0.285));
			int c4 = Math.Max(68, (int)Math.Round(avail * 0.165));
			int c1 = Math.Max(80, avail - c0 - c2 - c3 - c4);

			_list.BeginUpdate();
			try
			{
				_list.Columns[0].Width = c0;
				_list.Columns[1].Width = c1;
				_list.Columns[2].Width = c2;
				_list.Columns[3].Width = c3;
				_list.Columns[4].Width = c4;
			}
			finally
			{
				_list.EndUpdate();
			}
			_list.Invalidate();
		}

		private void ReflowInspectorLayout()
		{
			if (_inspector == null || _inspectorStack == null) return;
			int usable = Math.Max(248, _inspector.ClientSize.Width - _inspector.Padding.Horizontal - 4);
			int innerW = Math.Max(224, usable - 22);
			float scale = Math.Max(0.92f, Math.Min(1.14f, usable / 290f));
			float btnFontPt = Math.Min(12.2f, UiAppearanceManager.ScaleFontSize(8.6f * scale));

			_inspector.SuspendLayout();
			try
			{
				_inspectorStack.Width = usable;
				if (_btnSelectPipQuick != null) _btnSelectPipQuick.Width = usable;

				foreach (Control topChild in _inspectorStack.Controls)
				{
					if (!(topChild is StudioCard card)) continue;
					card.Width = usable;
					if (card.Controls.Count == 0 || !(card.Controls[0] is FlowLayoutPanel cardInner)) continue;
					cardInner.Width = innerW;
					foreach (Control item in cardInner.Controls)
					{
						if (item is Label hdrLbl)
						{
							hdrLbl.Width = innerW - 2;
						}
						else if (item is Panel divLine && divLine.Height == 1)
						{
							divLine.Width = innerW - 2;
						}
						else if (item is FlowLayoutPanel bodyFlow)
						{
							ReflowInspectorBodyFlow(bodyFlow, innerW, btnFontPt);
						}
					}
				}
			}
			finally
			{
				_inspector.ResumeLayout(true);
			}
		}

		private void ReflowInspectorBodyFlow(FlowLayoutPanel bodyFlow, int innerW, float btnFontPt)
		{
			int ctrlW = Math.Max(218, innerW - 2);
			bodyFlow.Width = innerW;
			foreach (Control c in bodyFlow.Controls)
			{
				if (c is FlowLayoutPanel subFlow)
				{
					if (_equalButtonRows.Contains(subFlow))
					{
						int n = subFlow.Controls.Count;
						if (n > 0)
						{
							int gap = 4;
							int eachW = Math.Max(36, (ctrlW - gap * (n - 1)) / n);
							for (int i = 0; i < n; i++)
							{
								var b = subFlow.Controls[i];
								b.Width = (i == n - 1) ? Math.Max(36, ctrlW - eachW * (n - 1) - gap * (n - 1)) : eachW;
								b.Margin = new Padding(0, 0, i == n - 1 ? 0 : gap, 0);
								if (b is Button)
								{
									float fSize = n >= 5 ? Math.Max(7.0f, btnFontPt - 0.5f) : btnFontPt;
									b.Font = new Font("Microsoft YaHei UI", fSize, FontStyle.Bold);
								}
							}
						}
					}
					else if (ReferenceEquals(subFlow, _pnlWmBody) || ReferenceEquals(subFlow, _pnlWmText) || ReferenceEquals(subFlow, _pnlWmImage))
					{
						ReflowInspectorBodyFlow(subFlow, ctrlW, btnFontPt);
					}
				}
				else if (c is TrackBar || c is DarkComboBox || c is TableLayoutPanel)
				{
					c.Width = ctrlW;
				}
				else if (c is TextBox && c.Width >= 200)
				{
					c.Width = ctrlW;
				}
				else if (c is Button && c.Width >= 200)
				{
					c.Width = ctrlW;
					c.Font = new Font("Microsoft YaHei UI", btnFontPt, FontStyle.Bold);
				}
				else if (c is Label lbl && !lbl.AutoSize)
				{
					lbl.Width = ctrlW;
				}
			}
		}

		private void ReflowCenterLayout()
		{
			if (_centerPanel == null || _lblTaskTitle == null || _cboLayout == null) return;
			int avail = Math.Max(320, _centerPanel.ClientSize.Width - 28);
			// 顶部模板条按中间舞台宽度等比分配标题与下拉框，确保右侧「⊞ 安全区」永不被挤掉
			int safeW = _chkSafeZone != null ? _chkSafeZone.Width + 12 : 84;
			int fixedW = 42 + 8 + 38 + safeW + 24;
			int flex = Math.Max(160, avail - fixedW);
			int comboW = Math.Max(136, Math.Min(236, (int)Math.Round(flex * 0.56)));
			int titleW = Math.Max(76, Math.Min(260, flex - comboW - 10));
			_cboLayout.Width = comboW;
			_lblTaskTitle.Width = titleW;

			// 底部试看播放条在窄屏下等比微调按钮宽与字号
			if (_btnStagePlayPreview != null && _cboPreviewSec != null && _btnStagePlayRegion != null && _btnStagePlayOutput != null)
			{
				int pAvail = Math.Max(340, avail - 24);
				float pScale = Math.Max(0.84f, Math.Min(1.05f, pAvail / 540f));
				float fPt = Math.Max(7.5f, Math.Min(8.6f, 8.4f * pScale));
				_btnStagePlayPreview.Width = Math.Max(132, (int)Math.Round(176 * pScale));
				_cboPreviewSec.Width = Math.Max(72, (int)Math.Round(92 * pScale));
				_btnStagePlayRegion.Width = Math.Max(92, (int)Math.Round(120 * pScale));
				_btnStagePlayOutput.Width = Math.Max(88, (int)Math.Round(114 * pScale));
				foreach (var b in new[] { _btnStagePlayPreview, _btnStagePlayRegion, _btnStagePlayOutput })
					b.Font = new Font("Microsoft YaHei UI", fPt, FontStyle.Bold);
			}
		}

		// ===================================================================
		// 任务行悬停诊断提示（下载失败 / 上传失败 / 质检拦截 / 上传进度一目了然）
		// ===================================================================
		private static string DiagnoseErrorHint(string err, string status)
		{
			string e = err ?? string.Empty;
			string low = e.ToLowerInvariant();
			if (low.Contains("timed out") || low.Contains("timeout") || low.Contains("超时") || low.Contains("socketexception") || low.Contains("unable to connect") || low.Contains("eof"))
				return "网络/代理连接波动或超时，检查梯子后可点「↻ 重传失败」或重新下载";
			if (low.Contains("403") || low.Contains("forbidden") || low.Contains("permission") || low.Contains("权限"))
				return "谷歌云盘或视频来源无访问权限，请确认链接已开放共享或目标文件夹有写权限";
			if (low.Contains("404") || low.Contains("not found") || low.Contains("removed") || low.Contains("deleted") || low.Contains("unavailable"))
				return "原视频/云盘文件已被删除、设为私密或链接已失效";
			if (low.Contains("login") || low.Contains("sign in") || low.Contains("cookies") || low.Contains("private"))
				return "该平台视频需要登录/为私密内容，无法免登直下";
			if (low.Contains("401") || low.Contains("unauthorized") || low.Contains("token") || low.Contains("授权"))
				return "Google 登录授权已过期，请点左上角「绑定 / 重新绑定」重新登录";
			if (low.Contains("quota") || low.Contains("429") || low.Contains("rate limit") || low.Contains("storage"))
				return "谷歌云盘容量已满或触发接口限流，可调低并发上传数（如 2~3 路）后重试";
			if (low.Contains("缺少区域") || low.Contains("链接无效"))
				return "表格里该行素材链接为空或格式无效，请检查左侧 A-Z 列映射与表格内容";
			if (low.Contains("黑屏") || low.Contains("静音") || low.Contains("质检"))
				return "成片自动质检发现画面或声音异常，已自动拦截防止坏片上传";
			if ((status ?? string.Empty).Contains("上传失败"))
				return "成片已安全保存在本机 render_tmp，检查网络后点「↻ 重传失败」即可免重渲染续传";
			return "请查看下方详细报错，处理后重试";
		}

		private string BuildTaskHoverTooltip(SplitScreenBatchTaskItem t)
		{
			if (t == null) return string.Empty;
			var sb = new StringBuilder();
			sb.AppendLine($"【#{t.Index} {t.TaskName}】（第 {t.SheetRowNumber} 行）");
			sb.AppendLine($"当前状态：{t.Status}");

			if (!string.IsNullOrWhiteSpace(t.ErrorMessage))
			{
				sb.AppendLine($"可能原因：{DiagnoseErrorHint(t.ErrorMessage, t.Status)}");
				sb.AppendLine($"详细报错：{Truncate(t.ErrorMessage.Replace("\r", " ").Replace("\n", " "), 240)}");
				sb.Append("提示：双击该行可查看并复制完整报错信息");
				return sb.ToString();
			}
			if (t.Status == "☁ 上传中")
			{
				sb.Append($"实时上传：{t.UploadProgressPercent}%");
				if (t.UploadSpeedMbps >= 0.05) sb.Append($" · 当前速率 {t.UploadSpeedMbps:0.1} MB/s");
				return sb.ToString();
			}
			if (t.QcPassed.HasValue && !string.IsNullOrWhiteSpace(t.QcDetail))
			{
				sb.AppendLine($"质检结果：{(t.QcPassed.Value ? "✓ 通过" : "× 未通过")} — {t.QcDetail}");
			}
			if (!string.IsNullOrWhiteSpace(t.OutputDriveUrl))
			{
				sb.Append($"云盘链接：{t.OutputDriveUrl}");
			}
			else if (!string.IsNullOrWhiteSpace(t.CropRiskHint))
			{
				sb.Append(t.CropRiskHint);
			}
			return sb.ToString().TrimEnd();
		}

		private void OnTaskListMouseMove(object sender, MouseEventArgs e)
		{
			var hit = _list.HitTest(e.Location);
			int idx = hit?.Item != null ? hit.Item.Index : -1;
			if (idx == _lastHoverListIdx) return;
			_lastHoverListIdx = idx;

			if (idx >= 0 && hit.Item.Tag is SplitScreenBatchTaskItem t)
			{
				_tip.SetToolTip(_list, BuildTaskHoverTooltip(t));
			}
			else
			{
				_tip.SetToolTip(_list, string.Empty);
			}
		}

		private void OnTaskListMouseDoubleClick(object sender, MouseEventArgs e)
		{
			var hit = _list.HitTest(e.Location);
			if (hit?.Item?.Tag is SplitScreenBatchTaskItem t && !string.IsNullOrWhiteSpace(t.ErrorMessage))
			{
				string hint = DiagnoseErrorHint(t.ErrorMessage, t.Status);
				string msg = $"任务：#{t.Index} {t.TaskName}（第 {t.SheetRowNumber} 行）\n状态：{t.Status}\n\n可能原因：{hint}\n\n完整报错详情：\n{t.ErrorMessage}\n\n是否将完整报错复制到剪贴板？";
				if (MessageBox.Show(this, msg, "任务失败原因详情", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
				{
					try { Clipboard.SetText(t.ErrorMessage); } catch { }
				}
			}
		}

		private void BuildInspector()
		{
			var stack = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Width = 290,
				Margin = Padding.Empty
			};
			_inspectorStack = stack;

			TrackBar MakeTrack(int min, int max, int val) => new TrackBar { Minimum = min, Maximum = max, Value = val, TickStyle = TickStyle.None, Width = 266, Height = 26, Margin = new Padding(0) };

			// ========== 画中画快捷入口（选中主屏时提示一键切到浮窗） ==========
			_btnSelectPipQuick = MakeBtn("▣ 点击选中画中画小窗（自由调大小/比例/位置）", Color.FromArgb(14, 52, 74), Color.FromArgb(103, 232, 249), 290, 30, Color.FromArgb(14, 116, 144));
			_btnSelectPipQuick.Margin = new Padding(0, 0, 0, 8);
			_btnSelectPipQuick.Visible = false;
			_btnSelectPipQuick.Click += (_, _) =>
			{
				if (_current == null) return;
				var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
				if (layout.IsPip && layout.RegionCount > 1)
				{
					_canvas.PipWindowEditMode = true;
					_canvas.SelectedRegion = 1;
					SyncInspectorFromState();
					UpdateStagePlayerButtons();
				}
			};
			stack.Controls.Add(_btnSelectPipQuick);

			// ========== 卡片 P：画中画浮窗自由布局与样式（仅画中画浮窗选中时显示） ==========
			var cPipBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 268, Margin = Padding.Empty };

			// 双模式切换：调小窗位置大小 vs 调窗内人物构图
			var pipModeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 5) };
			_btnPipModeWin = MakeBtn("▣ 调小窗位置大小", Blue, Color.White, 130, 27, Color.FromArgb(56, 189, 248));
			_btnPipModeWin.Margin = new Padding(0, 0, 6, 0);
			_btnPipModeWin.Click += (_, _) =>
			{
				_canvas.PipWindowEditMode = true;
				SyncPipModeButtons();
			};
			_btnPipModeMedia = MakeBtn("⌖ 调窗内人物构图", CardAlt, TextMuted, 130, 27, Border);
			_btnPipModeMedia.Margin = Padding.Empty;
			_btnPipModeMedia.Click += (_, _) =>
			{
				_canvas.PipWindowEditMode = false;
				SyncPipModeButtons();
			};
			pipModeRow.Controls.AddRange(new Control[] { _btnPipModeWin, _btnPipModeMedia });
			_equalButtonRows.Add(pipModeRow);
			cPipBody.Controls.Add(pipModeRow);

			// 一键常用比例（原片比例 / 9:16 / 3:4 / 1:1 / 16:9）
			cPipBody.Controls.Add(MakeLabel("一键小窗宽高比（推荐「原片」零裁切）", size: 7.9f));
			var pipArRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 5) };
			void AddArBtn(string text, double? targetAr, int bw)
			{
				var b = MakeBtn(text, CardAlt, targetAr == null ? Color.FromArgb(110, 231, 183) : TextWhite, bw, 24, targetAr == null ? Color.FromArgb(24, 110, 86) : Border);
				b.Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
				b.Margin = new Padding(0, 0, 4, 0);
				b.Click += (_, _) => ApplyPipAspectRatioPreset(targetAr);
				pipArRow.Controls.Add(b);
			}
			AddArBtn("原片", null, 52);
			AddArBtn("9:16", 9.0 / 16.0, 48);
			AddArBtn("3:4", 3.0 / 4.0, 44);
			AddArBtn("1:1", 1.0, 44);
			AddArBtn("16:9", 16.0 / 9.0, 52);
			_equalButtonRows.Add(pipArRow);
			cPipBody.Controls.Add(pipArRow);

			// 精确宽高与锁比
			var pipWhRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
			pipWhRow.Controls.Add(MakeLabel("宽%", size: 8.0f));
			_numPipW = MakeNum(12, 96, 32, 50);
			_numPipW.ValueChanged += OnPipNumericChanged;
			pipWhRow.Controls.Add(_numPipW);
			pipWhRow.Controls.Add(MakeLabel("高%", size: 8.0f));
			_numPipH = MakeNum(8, 96, 30, 50);
			_numPipH.ValueChanged += OnPipNumericChanged;
			pipWhRow.Controls.Add(_numPipH);
			_chkPipLockAr = new CheckBox { Text = "锁比", AutoSize = true, ForeColor = Cyan, Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold), Margin = new Padding(4, 3, 0, 0) };
			_chkPipLockAr.CheckedChanged += (_, _) =>
			{
				if (_loadingUi || _current == null) return;
				var r = CurrentRegion();
				if (r != null) { r.PipLockAspect = _chkPipLockAr.Checked; ScheduleSave(); }
			};
			pipWhRow.Controls.Add(_chkPipLockAr);
			cPipBody.Controls.Add(pipWhRow);

			// 精确 XY 位置
			var pipXyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 5) };
			pipXyRow.Controls.Add(MakeLabel("X%", size: 8.0f));
			_numPipX = MakeNum(0, 88, 64, 52);
			_numPipX.ValueChanged += OnPipNumericChanged;
			pipXyRow.Controls.Add(_numPipX);
			pipXyRow.Controls.Add(MakeLabel("Y%", size: 8.0f));
			_numPipY = MakeNum(0, 92, 64, 52);
			_numPipY.ValueChanged += OnPipNumericChanged;
			pipXyRow.Controls.Add(_numPipY);
			cPipBody.Controls.Add(pipXyRow);

			// 一键安全定位（左上/右上/左下/右下/居中）
			var pipPosRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
			void AddSnapPosBtn(string text, int corner)
			{
				var b = MakeBtn(text, CardAlt, TextWhite, 49, 24, Border);
				b.Font = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Bold);
				b.Margin = new Padding(0, 0, 4, 0);
				b.Click += (_, _) => SnapPipToCorner(corner);
				pipPosRow.Controls.Add(b);
			}
			AddSnapPosBtn("↖左上", 0);
			AddSnapPosBtn("↗右上", 1);
			AddSnapPosBtn("↙左下", 2);
			AddSnapPosBtn("↘右下", 3);
			AddSnapPosBtn("◎居中", 4);
			_equalButtonRows.Add(pipPosRow);
			cPipBody.Controls.Add(pipPosRow);

			// 质感样式：圆角 + 独立描边 + 快捷描边色（分两行更清爽不挤）
			var pipStyleRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
			pipStyleRow.Controls.Add(MakeLabel("圆角 px", size: 8.0f));
			_numPipRadius = MakeNum(0, 64, 16, 52);
			_numPipRadius.ValueChanged += OnPipStyleChanged;
			pipStyleRow.Controls.Add(_numPipRadius);
			pipStyleRow.Controls.Add(MakeLabel("描边 px", size: 8.0f));
			_numPipBorder = MakeNum(0, 16, 3, 50);
			_numPipBorder.ValueChanged += OnPipStyleChanged;
			pipStyleRow.Controls.Add(_numPipBorder);
			cPipBody.Controls.Add(pipStyleRow);

			var pipColorRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 5) };
			pipColorRow.Controls.Add(MakeLabel("描边色", size: 8.0f));
			_btnPipBorderColor = MakeBtn("选色", CardAlt, TextWhite, 48, 22, Border);
			_btnPipBorderColor.Margin = new Padding(2, 0, 6, 0);
			_btnPipBorderColor.Click += (_, _) => PickPipBorderColor();
			pipColorRow.Controls.Add(_btnPipBorderColor);
			foreach (string hex in new[] { "#FFFFFF", "#FACC15", "#38BDF8", "#FB7185", "#111827" })
			{
				string h = hex;
				var sw = new Button
				{
					Width = 20,
					Height = 20,
					FlatStyle = FlatStyle.Flat,
					BackColor = SplitScreenBatchRenderEngine.ParseHexColor(h, Color.White),
					Margin = new Padding(0, 1, 5, 0),
					Cursor = Cursors.Hand
				};
				sw.FlatAppearance.BorderSize = 1;
				sw.FlatAppearance.BorderColor = Border;
				sw.Click += (_, _) =>
				{
					var r = CurrentRegion();
					if (r == null || _isRendering) return;
					r.PipBorderColorHex = h;
					if (r.PipBorderWidth == 0) r.PipBorderWidth = 3;
					SyncInspectorFromState();
					_canvas.Invalidate();
					ScheduleSave();
				};
				pipColorRow.Controls.Add(sw);
			}
			cPipBody.Controls.Add(pipColorRow);

			_btnPipApplyAll = MakeBtn("⇉ 小窗布局同步到全部同模板任务", Color.FromArgb(14, 52, 74), Color.FromArgb(103, 232, 249), 266, 27, Color.FromArgb(14, 116, 144));
			_btnPipApplyAll.Margin = new Padding(0, 4, 0, 0);
			_btnPipApplyAll.Click += (_, _) => ApplyPipLayoutToSameTemplateTasks();
			cPipBody.Controls.Add(_btnPipApplyAll);

			_btnPipReset = MakeBtn("↺ 恢复默认小窗位置与样式", CardAlt, TextMuted, 266, 24, Border);
			_btnPipReset.Margin = new Padding(0, 4, 0, 0);
			_btnPipReset.Click += (_, _) => ResetCurrentPipWindow();
			cPipBody.Controls.Add(_btnPipReset);

			_cardPip = MakeCard("▸ 画中画浮窗布局与样式", Color.FromArgb(34, 211, 238), cPipBody, 290);
			_cardPip.Visible = false;
			stack.Controls.Add(_cardPip);

			// ========== 卡片 A：当前区域构图 ==========
			var cRegionBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 268, Margin = Padding.Empty };
			_lblRegionTitle = new Label { AutoSize = false, Width = 266, Height = 20, ForeColor = TextWhite, Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold), Text = "当前区域：—", Margin = new Padding(0, 0, 0, 4), UseMnemonic = false };
			cRegionBody.Controls.Add(_lblRegionTitle);

			cRegionBody.Controls.Add(MakeLabel("画面填充方式", size: 8.1f));
			_cboFit = MakeCombo(266);
			_cboFit.Items.AddRange(new object[] { "铺满裁切（可拖拽/缩放）", "完整显示 + 模糊背景（防裁切）", "完整显示 + 纯黑底" });
			_cboFit.SelectedIndexChanged += OnFitChanged;
			cRegionBody.Controls.Add(_cboFit);

			_lblScale = MakeLabel("缩放 1.00x", muted: false, size: 8.1f);
			cRegionBody.Controls.Add(_lblScale);
			_trkScale = MakeTrack(50, 300, 100);
			_trkScale.ValueChanged += OnTrackChanged;
			cRegionBody.Controls.Add(_trkScale);

			_lblX = MakeLabel("左右位置 0", muted: false, size: 8.1f);
			cRegionBody.Controls.Add(_lblX);
			_trkX = MakeTrack(-100, 100, 0);
			_trkX.ValueChanged += OnTrackChanged;
			cRegionBody.Controls.Add(_trkX);

			_lblY = MakeLabel("上下位置 0", muted: false, size: 8.1f);
			cRegionBody.Controls.Add(_lblY);
			_trkY = MakeTrack(-100, 100, 0);
			_trkY.ValueChanged += OnTrackChanged;
			cRegionBody.Controls.Add(_trkY);

			_lblRotateState = MakeLabel("画面旋转与镜像：0°", size: 8.1f);
			cRegionBody.Controls.Add(_lblRotateState);
			var rotRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 4) };
			_btnRotLeft = MakeBtn("↺ 左转90°", CardAlt, TextWhite, 86, 26, Border);
			_btnRotLeft.Click += (_, _) => RotateCurrentRegion(-90);
			_btnRotRight = MakeBtn("↻ 右转90°", CardAlt, TextWhite, 86, 26, Border);
			_btnRotRight.Click += (_, _) => RotateCurrentRegion(90);
			_btnFlipH = MakeBtn("⇄ 镜像", CardAlt, TextWhite, 82, 26, Border);
			_btnFlipH.Margin = Padding.Empty;
			_btnFlipH.Click += (_, _) => ToggleFlipCurrentRegion();
			rotRow.Controls.AddRange(new Control[] { _btnRotLeft, _btnRotRight, _btnFlipH });
			_equalButtonRows.Add(rotRow);
			cRegionBody.Controls.Add(rotRow);

			var volResetRow = new TableLayoutPanel { Width = 266, Height = 28, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 4, 0, 0) };
			volResetRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			volResetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
			volResetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			volResetRow.Controls.Add(MakeLabel("音量%", size: 8.1f), 0, 0);
			_numVolume = MakeNum(0, 200, 0, 62);
			_numVolume.ValueChanged += (_, _) =>
			{
				if (_loadingUi || _current == null) return;
				var r = CurrentRegion();
				if (r != null) { r.VolumePercent = (int)_numVolume.Value; ScheduleSave(); }
			};
			volResetRow.Controls.Add(_numVolume, 1, 0);
			_btnResetRegion = MakeBtn("↺ 重置本区域", CardAlt, TextMuted, 110, 24, Border);
			_btnResetRegion.Dock = DockStyle.Fill;
			_btnResetRegion.Margin = new Padding(4, 1, 0, 2);
			_btnResetRegion.Click += (_, _) =>
			{
				var r = CurrentRegion();
				if (r == null) return;
				r.ScaleRatio = 1.0; r.CropXPercent = 0; r.CropYPercent = 0;
				r.RotationDegrees = 0; r.FlipHorizontal = false;
				SyncInspectorFromState();
				_canvas.Invalidate();
				UpdateRiskLabel();
				ScheduleSave();
			};
			volResetRow.Controls.Add(_btnResetRegion, 2, 0);
			cRegionBody.Controls.Add(volResetRow);

			stack.Controls.Add(MakeCard("▸ 区域构图微调", Cyan, cRegionBody, 290));

			// ========== 卡片 B：音频与审片确认 ==========
			var cAudioBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 268, Margin = Padding.Empty };
			cAudioBody.Controls.Add(MakeLabel("主区域（成片时长 & 声音跟随）", size: 8.1f));
			_cboMainRegion = MakeCombo(266);
			for (int i = 0; i < 5; i++) _cboMainRegion.Items.Add($"区域 {i + 1}" + (i == 0 ? "（默认）" : ""));
			_cboMainRegion.SelectedIndexChanged += (_, _) =>
			{
				if (_loadingUi || _current == null) return;
				_current.MainRegionIndex = Math.Max(0, _cboMainRegion.SelectedIndex);
				_canvas.Invalidate();
				ScheduleSave();
			};
			cAudioBody.Controls.Add(_cboMainRegion);

			_chkMixAudio = new CheckBox { Text = "混合所有区域声音（默认仅用主区域）", AutoSize = true, ForeColor = TextWhite, Font = new Font("Microsoft YaHei UI", 8.2f), Margin = new Padding(0, 4, 0, 4) };
			_chkMixAudio.CheckedChanged += (_, _) =>
			{
				if (_loadingUi || _current == null) return;
				_current.MixAllAudio = _chkMixAudio.Checked;
				ScheduleSave();
			};
			cAudioBody.Controls.Add(_chkMixAudio);

			_lblRisk = new Label { AutoSize = false, Width = 266, Height = 46, ForeColor = Color.FromArgb(251, 191, 36), Font = new Font("Microsoft YaHei UI", 8.0f), Text = string.Empty, Margin = new Padding(0, 2, 0, 4), UseMnemonic = false };
			cAudioBody.Controls.Add(_lblRisk);

			_btnConfirm = MakeBtn("✓ 确认本条并跳下一条", Green, Color.White, 266, 32);
			_btnConfirm.Margin = new Padding(0, 2, 0, 0);
			_btnConfirm.Click += (_, _) => ConfirmAndNext();
			cAudioBody.Controls.Add(_btnConfirm);

			_btnApplyAll = MakeBtn("⇉ 本区域构图应用到全部任务", CardAlt, Cyan, 266, 28, Color.FromArgb(46, 86, 130));
			_btnApplyAll.Margin = new Padding(0, 6, 0, 0);
			_btnApplyAll.Click += (_, _) => ApplyRegionToAll();
			cAudioBody.Controls.Add(_btnApplyAll);

			_btnPreview = MakeBtn("▶ 播放拼屏预览 (带声音)", Blue, Color.White, 266, 29);
			_btnPreview.Margin = new Padding(0, 6, 0, 0);
			_btnPreview.Click += async (_, _) => await PreviewSampleAsync();
			cAudioBody.Controls.Add(_btnPreview);

			stack.Controls.Add(MakeCard("▸ 音频与审片确认", Green, cAudioBody, 290));

			// ========== 卡片 C：输出画面与羽化 ==========
			var cOutBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 268, Margin = Padding.Empty };
			cOutBody.Controls.Add(MakeLabel("目标分辨率", size: 8.1f));
			_cboCanvasSize = MakeCombo(266);
			_cboCanvasSize.Items.AddRange(new object[] { "1080×1920 竖屏 9:16", "1920×1080 横屏 16:9", "1080×1080 方形 1:1", "720×1280 竖屏快速" });
			_cboCanvasSize.SelectedIndexChanged += (_, _) =>
			{
				if (_loadingUi) return;
				ApplyCanvasSizeFromCombo();
				RefreshCanvas();
				_settings.Save();
			};
			cOutBody.Controls.Add(_cboCanvasSize);

			var bRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
			bRow.Controls.Add(MakeLabel("区域边框 px", size: 8.1f));
			_numBorder = MakeNum(0, 24, 0, 60);
			_numBorder.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.BorderWidth = (int)_numBorder.Value;
				RefreshCanvas();
				_settings.Save();
			};
			bRow.Controls.Add(_numBorder);
			cOutBody.Controls.Add(bRow);

			_lblFeather = MakeLabel("接缝羽化融合：0 px（关闭）", muted: false, size: 8.1f);
			cOutBody.Controls.Add(_lblFeather);
			_trkFeather = new TrackBar { Minimum = 0, Maximum = 80, Value = 0, SmallChange = 2, LargeChange = 8, TickStyle = TickStyle.None, Width = 266, Height = 26, Margin = new Padding(0) };
			_trkFeather.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				int v = (_trkFeather.Value / 2) * 2;
				_settings.SeamFeatherPx = v;
				_lblFeather.Text = v <= 0 ? "接缝羽化融合：0 px（关闭）" : $"接缝羽化融合：{v} px（柔和无缝过渡）";
				RefreshCanvas();
				_settings.Save();
			};
			cOutBody.Controls.Add(_trkFeather);

			stack.Controls.Add(MakeCard("▸ 输出画布与接缝羽化", Violet, cOutBody, 290));

			// ========== 卡片 D：本板块独立视频水印 ==========
			var cWmBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 268, Margin = Padding.Empty };
			_chkWmEnabled = new CheckBox
			{
				Text = "启用独立水印（文字 / 图片）",
				AutoSize = true,
				ForeColor = Cyan,
				Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
				Margin = new Padding(0, 0, 0, 4)
			};
			_chkWmEnabled.CheckedChanged += (_, _) =>
			{
				UpdateWatermarkUiVisibility();
				if (_loadingUi) return;
				_settings.WatermarkEnabled = _chkWmEnabled.Checked;
				RefreshCanvas();
				_settings.Save();
			};
			cWmBody.Controls.Add(_chkWmEnabled);

			_pnlWmBody = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 266, Margin = Padding.Empty };

			var wmTypeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 4) };
			wmTypeRow.Controls.Add(MakeLabel("类型", size: 8.1f));
			_cboWmType = MakeCombo(220);
			_cboWmType.Items.AddRange(new object[] { "文字水印", "图片水印 (PNG/JPG)" });
			_cboWmType.SelectedIndexChanged += (_, _) =>
			{
				UpdateWatermarkUiVisibility();
				if (_loadingUi) return;
				_settings.WatermarkType = Math.Max(0, _cboWmType.SelectedIndex);
				RefreshCanvas();
				_settings.Save();
			};
			wmTypeRow.Controls.Add(_cboWmType);
			_pnlWmBody.Controls.Add(wmTypeRow);

			// 文字水印子区
			_pnlWmText = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 266, Margin = Padding.Empty };
			_pnlWmText.Controls.Add(MakeLabel("水印文字内容", size: 8.1f));
			_txtWmText = MakeText(262);
			_txtWmText.TextChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkText = _txtWmText.Text;
				RefreshCanvas();
				_settings.Save();
			};
			_pnlWmText.Controls.Add(_txtWmText);

			var wmTxtMetrics = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
			wmTxtMetrics.Controls.Add(MakeLabel("字号", size: 8.1f));
			_numWmFontSize = MakeNum(16, 120, 36, 54);
			_numWmFontSize.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkFontSize = (int)_numWmFontSize.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmTxtMetrics.Controls.Add(_numWmFontSize);
			wmTxtMetrics.Controls.Add(MakeLabel("透明度%", size: 8.1f));
			_numWmTextOpacity = MakeNum(10, 100, 80, 54);
			_numWmTextOpacity.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkTextOpacity = (int)_numWmTextOpacity.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmTxtMetrics.Controls.Add(_numWmTextOpacity);
			_pnlWmText.Controls.Add(wmTxtMetrics);

			var wmColorRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
			_btnWmColor = MakeBtn("选颜色", Color.White, Color.Black, 60, 24, Border);
			_btnWmColor.Click += (_, _) =>
			{
				using var cd = new ColorDialog { Color = SplitScreenBatchRenderEngine.ParseHexColor(_settings.WatermarkTextColorHex, Color.White), FullOpen = true };
				if (cd.ShowDialog(this) == DialogResult.OK)
					ApplyWatermarkColor(cd.Color);
			};
			wmColorRow.Controls.Add(_btnWmColor);

			foreach (var presetHex in new[] { "#FFFFFF", "#FDE047", "#EF4444", "#111827" })
			{
				var c = SplitScreenBatchRenderEngine.ParseHexColor(presetHex, Color.White);
				var dot = new Button
				{
					Width = 22,
					Height = 22,
					BackColor = c,
					FlatStyle = FlatStyle.Flat,
					Cursor = Cursors.Hand,
					Margin = new Padding(0, 1, 4, 0),
					Tag = presetHex
				};
				dot.FlatAppearance.BorderSize = 1;
				dot.FlatAppearance.BorderColor = Border;
				dot.Click += (_, _) => ApplyWatermarkColor(c);
				wmColorRow.Controls.Add(dot);
			}

			_chkWmStroke = new CheckBox { Text = "描边", AutoSize = true, ForeColor = TextWhite, Checked = true, Margin = new Padding(4, 3, 0, 0) };
			_chkWmStroke.CheckedChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkStrokeEnabled = _chkWmStroke.Checked;
				RefreshCanvas();
				_settings.Save();
			};
			wmColorRow.Controls.Add(_chkWmStroke);
			_pnlWmText.Controls.Add(wmColorRow);
			_pnlWmBody.Controls.Add(_pnlWmText);

			// 图片水印子区
			_pnlWmImage = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 266, Margin = Padding.Empty };
			_pnlWmImage.Controls.Add(MakeLabel("水印图片路径（推荐透明 PNG）", size: 8.1f));
			var wmImgFileRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
			_txtWmImgPath = MakeText(188);
			_txtWmImgPath.TextChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkImagePath = _txtWmImgPath.Text.Trim();
				RefreshCanvas();
				_settings.Save();
			};
			_btnWmPickImg = MakeBtn("选图...", CardAlt, TextWhite, 66, 24, Border);
			_btnWmPickImg.Margin = new Padding(2, 1, 0, 0);
			_btnWmPickImg.Click += (_, _) =>
			{
				using var dlg = new OpenFileDialog { Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件|*.*" };
				if (dlg.ShowDialog(this) == DialogResult.OK)
					_txtWmImgPath.Text = dlg.FileName;
			};
			wmImgFileRow.Controls.Add(_txtWmImgPath);
			wmImgFileRow.Controls.Add(_btnWmPickImg);
			_pnlWmImage.Controls.Add(wmImgFileRow);

			var wmImgOptRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
			wmImgOptRow.Controls.Add(MakeLabel("大小%", size: 8.1f));
			_numWmImgScale = MakeNum(5, 60, 20, 54);
			_numWmImgScale.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkImageScalePercent = (int)_numWmImgScale.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmImgOptRow.Controls.Add(_numWmImgScale);
			wmImgOptRow.Controls.Add(MakeLabel("透明度%", size: 8.1f));
			_numWmImgOpacity = MakeNum(10, 100, 85, 54);
			_numWmImgOpacity.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkImageOpacity = (int)_numWmImgOpacity.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmImgOptRow.Controls.Add(_numWmImgOpacity);
			_pnlWmImage.Controls.Add(wmImgOptRow);
			_pnlWmBody.Controls.Add(_pnlWmImage);

			// 水印位置与精细偏移（通用）
			var wmPosRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 2) };
			_cboWmPos = MakeCombo(106);
			_cboWmPos.Items.AddRange(new object[] { "右下角", "右上角", "左下角", "左上角", "底部居中", "顶部居中", "画面正中", "自由坐标" });
			_cboWmPos.SelectedIndexChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkPosition = Math.Max(0, _cboWmPos.SelectedIndex);
				RefreshCanvas();
				_settings.Save();
			};
			wmPosRow.Controls.Add(_cboWmPos);
			wmPosRow.Controls.Add(MakeLabel("X", size: 8.0f));
			_numWmOffX = MakeNum(0, 1920, 36, 52);
			_numWmOffX.Margin = new Padding(0, 2, 4, 0);
			_numWmOffX.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkOffsetX = (int)_numWmOffX.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmPosRow.Controls.Add(_numWmOffX);
			wmPosRow.Controls.Add(MakeLabel("Y", size: 8.0f));
			_numWmOffY = MakeNum(0, 1920, 44, 52);
			_numWmOffY.Margin = new Padding(0, 2, 0, 0);
			_numWmOffY.ValueChanged += (_, _) =>
			{
				if (_loadingUi) return;
				_settings.WatermarkOffsetY = (int)_numWmOffY.Value;
				RefreshCanvas();
				_settings.Save();
			};
			wmPosRow.Controls.Add(_numWmOffY);
			_pnlWmBody.Controls.Add(wmPosRow);

			_pnlWmBody.Controls.Add(MakeLabel("提示：开启后可在预览画布中按住水印直接拖拽", muted: true, size: 7.8f));
			cWmBody.Controls.Add(_pnlWmBody);

			stack.Controls.Add(MakeCard("▸ 本板块独立水印", Amber, cWmBody, 290));

			_inspector.Controls.Add(stack);
		}

		private void ApplyWatermarkColor(Color c)
		{
			_settings.WatermarkTextColorHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
			UpdateWatermarkColorSwatch();
			RefreshCanvas();
			_settings.Save();
		}

		private void UpdateWatermarkColorSwatch()
		{
			if (_btnWmColor == null) return;
			var c = SplitScreenBatchRenderEngine.ParseHexColor(_settings.WatermarkTextColorHex, Color.White);
			_btnWmColor.BackColor = c;
			double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
			_btnWmColor.ForeColor = luma > 140 ? Color.FromArgb(15, 23, 42) : Color.White;
		}

		private void UpdateWatermarkUiVisibility()
		{
			if (_pnlWmBody == null) return;
			bool on = _chkWmEnabled != null && _chkWmEnabled.Checked;
			_pnlWmBody.Visible = on;
			if (on)
			{
				bool isImg = _cboWmType != null && _cboWmType.SelectedIndex == 1;
				if (_pnlWmText != null) _pnlWmText.Visible = !isImg;
				if (_pnlWmImage != null) _pnlWmImage.Visible = isImg;
			}
		}

		private void OnCanvasWatermarkDragged(int nx, int ny)
		{
			RunUi(() =>
			{
				_loadingUi = true;
				try
				{
					if (_cboWmPos != null && _cboWmPos.Items.Count > 7) _cboWmPos.SelectedIndex = 7;
					if (_numWmOffX != null) _numWmOffX.Value = Math.Max(0, Math.Min(1920, nx));
					if (_numWmOffY != null) _numWmOffY.Value = Math.Max(0, Math.Min(1920, ny));
				}
				finally { _loadingUi = false; }
				_settings.Save();
			});
		}

		// ===================================================================
		// 设置读写
		// ===================================================================
		private void LoadSettingsToUi()
		{
			_loadingUi = true;
			try
			{
				_txtSheetUrl.Text = _settings.SheetUrl ?? string.Empty;
				_txtDriveFolder.Text = _settings.TargetDriveFolderUrl ?? string.Empty;
				_txtLocalDir.Text = _settings.LocalOutputDir ?? string.Empty;
				_chkUpload.Checked = _settings.AutoUploadToDrive;
				_chkKeepLocal.Checked = _settings.KeepLocalCopy;
				_chkOnlyConfirmed.Checked = _settings.OnlyRenderConfirmed;
				_chkQcEnabled.Checked = _settings.QcEnabled;
				_chkAutoCleanup.Checked = _settings.AutoCleanupSourceAfterSuccess;
				_chkAutoWatch.Checked = _settings.AutoWatchEnabled;
				_numWatchMinutes.Value = Math.Max(1, Math.Min(120, _settings.AutoWatchIntervalMinutes));
				_cboBitrate.SelectedIndex = Math.Max(0, Math.Min(2, _settings.ExportBitratePreset));
				if (_numUploadConcurrency != null) _numUploadConcurrency.Value = Math.Max(1, Math.Min(8, _settings.UploadConcurrency));
				_numBorder.Value = Math.Max(0, Math.Min(24, _settings.BorderWidth));
				int fp = Math.Max(0, Math.Min(80, _settings.SeamFeatherPx));
				_trkFeather.Value = fp;
				_lblFeather.Text = fp <= 0 ? "接缝羽化融合：0 px（关闭）" : $"接缝羽化融合：{fp} px（柔和无缝过渡）";
				if (_chkSafeZone != null) _chkSafeZone.Checked = _settings.ShowSafeZoneGuide;
				if (_canvas != null) _canvas.ShowSafeZoneGuide = _settings.ShowSafeZoneGuide;

				_chkWmEnabled.Checked = _settings.WatermarkEnabled;
				_cboWmType.SelectedIndex = Math.Max(0, Math.Min(1, _settings.WatermarkType));
				_txtWmText.Text = _settings.WatermarkText ?? string.Empty;
				_numWmFontSize.Value = Math.Max(16, Math.Min(120, _settings.WatermarkFontSize));
				_numWmTextOpacity.Value = Math.Max(10, Math.Min(100, _settings.WatermarkTextOpacity));
				_chkWmStroke.Checked = _settings.WatermarkStrokeEnabled;
				_txtWmImgPath.Text = _settings.WatermarkImagePath ?? string.Empty;
				_numWmImgScale.Value = Math.Max(5, Math.Min(60, _settings.WatermarkImageScalePercent));
				_numWmImgOpacity.Value = Math.Max(10, Math.Min(100, _settings.WatermarkImageOpacity));
				_cboWmPos.SelectedIndex = Math.Max(0, Math.Min(7, _settings.WatermarkPosition));
				_numWmOffX.Value = Math.Max(0, Math.Min(1920, _settings.WatermarkOffsetX));
				_numWmOffY.Value = Math.Max(0, Math.Min(1920, _settings.WatermarkOffsetY));
				UpdateWatermarkColorSwatch();
				UpdateWatermarkUiVisibility();
				_cboCanvasSize.SelectedIndex = (_settings.TargetWidth, _settings.TargetHeight) switch
				{
					(1920, 1080) => 1,
					(1080, 1080) => 2,
					(720, 1280) => 3,
					_ => 0
				};

				ApplyAzHeadersFromCache(_settings.CachedSheetHeaders);
				_cboTab.Items.Clear();
				foreach (var t in _settings.CachedSheetTabs ?? new List<string>()) _cboTab.Items.Add(t);
				if (!string.IsNullOrWhiteSpace(_settings.SheetTabName))
				{
					int idx = _cboTab.Items.IndexOf(_settings.SheetTabName);
					if (idx >= 0) _cboTab.SelectedIndex = idx;
				}
				ApplySavedColumnRolesToAz();
				RefreshAzRowVisibility();
			}
			finally { _loadingUi = false; }
			ApplyCanvasSizeFromCombo();
		}

		private void ApplyAzHeadersFromCache(List<string> cachedDisplays)
		{
			for (int i = 0; i < 26; i++)
			{
				_azRows[i].HeaderText = string.Empty;
			}
			if (cachedDisplays != null)
			{
				foreach (var disp in cachedDisplays)
				{
					if (string.IsNullOrWhiteSpace(disp)) continue;
					int colIdx = GoogleWorkspaceClient.ParseColumnLetterToIndex(disp);
					if (colIdx < 0 || colIdx >= 26) continue;
					string txt = disp;
					int dot = disp.IndexOf('·');
					if (dot >= 0 && dot + 1 < disp.Length) txt = disp.Substring(dot + 1).Trim();
					else if (disp.EndsWith("列", StringComparison.Ordinal)) txt = string.Empty;
					_azRows[colIdx].HeaderText = txt;
				}
			}
			UpdateAzRowTextsAndStyles();
		}

		private void ApplyAzHeaders(List<SheetColumnHeader> headers)
		{
			for (int i = 0; i < 26; i++) _azRows[i].HeaderText = string.Empty;
			if (headers != null)
			{
				foreach (var h in headers)
				{
					int colIdx = GoogleWorkspaceClient.ParseColumnLetterToIndex(h.ColumnLetter);
					if (colIdx < 0 || colIdx >= 26) continue;
					_azRows[colIdx].HeaderText = h.HeaderText?.Trim() ?? string.Empty;
				}
			}
			UpdateAzRowTextsAndStyles();
		}

		private void UpdateAzRowTextsAndStyles()
		{
			for (int i = 0; i < 26; i++)
			{
				var row = _azRows[i];
				if (row == null) continue;
				bool hasHdr = !string.IsNullOrWhiteSpace(row.HeaderText);
				row.HeaderLabel.Text = hasHdr ? row.HeaderText : "—";
				row.HeaderLabel.ForeColor = hasHdr ? TextWhite : TextDim;
				_tip.SetToolTip(row.HeaderLabel, hasHdr ? $"{row.Letter} 列：{row.HeaderText}" : $"{row.Letter} 列（表头为空）");
				StyleAzBadge(row);
			}
		}

		private static Color RoleAccentColor(int roleIdx)
		{
			if (roleIdx >= 1 && roleIdx <= 5) return roleIdx == 1 ? Cyan : Blue;
			if (roleIdx >= 6 && roleIdx <= 8) return Violet;
			if (roleIdx >= 9 && roleIdx <= 10) return Green;
			return TextDim;
		}

		private static void StyleAzBadge(ColMapRow row)
		{
			int role = row.RoleCombo.SelectedIndex;
			if (role > 0)
			{
				Color acc = RoleAccentColor(role);
				row.Badge.BackColor = acc;
				row.Badge.ForeColor = Color.FromArgb(8, 12, 21);
				row.RowPanel.BackColor = Color.FromArgb(
					Math.Min(255, 16 + acc.R / 10),
					Math.Min(255, 24 + acc.G / 10),
					Math.Min(255, 38 + acc.B / 10));
				row.RoleCombo.AccentBorderColor = acc;
			}
			else
			{
				row.Badge.BackColor = CardAlt;
				row.Badge.ForeColor = TextDim;
				row.RowPanel.BackColor = row.Index % 2 == 0 ? Color.FromArgb(15, 23, 39) : Color.FromArgb(18, 27, 45);
				row.RoleCombo.AccentBorderColor = Color.Empty;
			}
			row.RoleCombo.Invalidate();
		}

		private void RefreshAzRowVisibility()
		{
			if (_azFlow == null) return;
			bool anyHeader = _azRows.Any(r => r != null && (!string.IsNullOrWhiteSpace(r.HeaderText) || r.RoleCombo.SelectedIndex > 0));
			_azFlow.SuspendLayout();
			for (int i = 0; i < 26; i++)
			{
				var r = _azRows[i];
				if (r == null) continue;
				bool active = !string.IsNullOrWhiteSpace(r.HeaderText) || r.RoleCombo.SelectedIndex > 0;
				r.RowPanel.Visible = _showAllAZCols || (anyHeader ? active : i < 10);
			}
			_azFlow.ResumeLayout(true);
			LayoutAzRowWidths();
		}

		private void OnAzRoleChanged(int rowIdx)
		{
			if (_loadingUi) return;
			var row = _azRows[rowIdx];
			int role = row.RoleCombo.SelectedIndex;
			// 唯一角色防重：同一字段用途自动从旧列迁到新列，避免两列打架
			if (role > 0)
			{
				_loadingUi = true;
				try
				{
					for (int j = 0; j < 26; j++)
					{
						if (j != rowIdx && _azRows[j].RoleCombo.SelectedIndex == role)
						{
							_azRows[j].RoleCombo.SelectedIndex = 0;
							StyleAzBadge(_azRows[j]);
						}
					}
				}
				finally { _loadingUi = false; }
			}
			StyleAzBadge(row);
			SaveSettingsFromUi();
		}

		private void ApplySavedColumnRolesToAz()
		{
			for (int i = 0; i < 26; i++) _azRows[i].RoleCombo.SelectedIndex = 0;
			void Assign(string saved, int roleIdx)
			{
				int c = GoogleWorkspaceClient.ParseColumnLetterToIndex(saved);
				if (c >= 0 && c < 26 && _azRows[c].RoleCombo.SelectedIndex == 0)
					_azRows[c].RoleCombo.SelectedIndex = roleIdx;
			}
			Assign(_settings.ColRegion1, 1);
			Assign(_settings.ColRegion2, 2);
			Assign(_settings.ColRegion3, 3);
			Assign(_settings.ColRegion4, 4);
			Assign(_settings.ColRegion5, 5);
			Assign(_settings.ColLayout, 6);
			Assign(_settings.ColTaskName, 7);
			Assign(_settings.ColTaskSeq, 8);
			Assign(_settings.ColOutputLink, 9);
			Assign(_settings.ColStatus, 10);
			for (int i = 0; i < 26; i++) StyleAzBadge(_azRows[i]);
		}

		private string GetAzColumnSpecForRole(int roleIdx)
		{
			for (int i = 0; i < 26; i++)
			{
				if (_azRows[i]?.RoleCombo.SelectedIndex == roleIdx)
				{
					string hdr = _azRows[i].HeaderText;
					return string.IsNullOrWhiteSpace(hdr) ? $"{_azRows[i].Letter} 列" : $"{_azRows[i].Letter} 列 · {hdr}";
				}
			}
			return string.Empty;
		}

		private void ReAutoMapCurrentHeaders()
		{
			var headers = new List<SheetColumnHeader>();
			for (int i = 0; i < 26; i++)
			{
				if (!string.IsNullOrWhiteSpace(_azRows[i].HeaderText))
					headers.Add(new SheetColumnHeader { ColumnLetter = _azRows[i].Letter, HeaderText = _azRows[i].HeaderText });
			}
			if (headers.Count == 0)
			{
				SetStatus("▲ 请先点击【读取表头】读取表格第一行标题。");
				return;
			}
			_loadingUi = true;
			try
			{
				AutoMapAzColumns(headers, preferSaved: false);
			}
			finally { _loadingUi = false; }
			RefreshAzRowVisibility();
			SaveSettingsFromUi();
			int mapped = _azRows.Count(r => r.RoleCombo.SelectedIndex > 0);
			SetStatus($"● 已按表头自动匹配 {mapped} 列（未使用的列保持跳过）。");
		}

		private void AutoMapAzColumns(List<SheetColumnHeader> headers, bool preferSaved)
		{
			for (int i = 0; i < 26; i++) _azRows[i].RoleCombo.SelectedIndex = 0;
			var usedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			void Pick(int roleIdx, string saved, params string[] keywords)
			{
				SheetColumnHeader kwMatch = null;
				foreach (var kw in keywords)
				{
					var m = headers.FirstOrDefault(h => !usedCols.Contains(h.ColumnLetter) && HeaderMatchesKeyword(h.HeaderText, kw));
					if (m != null) { kwMatch = m; break; }
				}

				if (preferSaved && !string.IsNullOrWhiteSpace(saved))
				{
					string savedLetter = GoogleWorkspaceClient.ColumnIndexToLetter(GoogleWorkspaceClient.ParseColumnLetterToIndex(saved));
					if (!string.IsNullOrWhiteSpace(savedLetter) && !usedCols.Contains(savedLetter))
					{
						var savedHdr = headers.FirstOrDefault(h => string.Equals(h.ColumnLetter, savedLetter, StringComparison.OrdinalIgnoreCase));
						bool savedMatchesSelf = savedHdr != null && keywords.Any(kw => HeaderMatchesKeyword(savedHdr.HeaderText, kw));
						if (savedHdr != null && (savedMatchesSelf || kwMatch == null))
						{
							int sc = GoogleWorkspaceClient.ParseColumnLetterToIndex(savedLetter);
							if (sc >= 0 && sc < 26)
							{
								_azRows[sc].RoleCombo.SelectedIndex = roleIdx;
								usedCols.Add(savedLetter);
								return;
							}
						}
					}
				}

				if (kwMatch != null)
				{
					int kc = GoogleWorkspaceClient.ParseColumnLetterToIndex(kwMatch.ColumnLetter);
					if (kc >= 0 && kc < 26)
					{
						_azRows[kc].RoleCombo.SelectedIndex = roleIdx;
						usedCols.Add(kwMatch.ColumnLetter);
					}
				}
			}

			Pick(1, _settings.ColRegion1, "区1", "区域1", "区域 1", "素材1", "视频1", "链接1", "主视频", "上");
			Pick(2, _settings.ColRegion2, "区2", "区域2", "区域 2", "素材2", "视频2", "链接2", "副视频", "下");
			Pick(3, _settings.ColRegion3, "区3", "区域3", "区域 3", "素材3", "视频3", "链接3");
			Pick(4, _settings.ColRegion4, "区4", "区域4", "区域 4", "素材4", "视频4", "链接4");
			Pick(5, _settings.ColRegion5, "区5", "区域5", "区域 5", "素材5", "视频5", "链接5");
			Pick(6, _settings.ColLayout, "拼屏模板", "模板", "版式", "布局");
			Pick(7, _settings.ColTaskName, "成品命名", "成品名", "任务名", "文件名", "名称", "标题");
			Pick(8, _settings.ColTaskSeq, "任务编号", "任务序号", "序号", "编号");
			Pick(9, _settings.ColOutputLink, "成品链接", "成片链接", "成品回填", "输出链接", "回填", "输出");
			Pick(10, _settings.ColStatus, "制作状态", "状态", "status");

			for (int i = 0; i < 26; i++) StyleAzBadge(_azRows[i]);
		}

		private void SaveSettingsFromUi()
		{
			if (_loadingUi) return;
			_settings.SheetUrl = _txtSheetUrl.Text.Trim();
			_settings.SheetTabName = _cboTab.SelectedItem?.ToString() ?? _settings.SheetTabName;
			_settings.ColRegion1 = GetAzColumnSpecForRole(1);
			_settings.ColRegion2 = GetAzColumnSpecForRole(2);
			_settings.ColRegion3 = GetAzColumnSpecForRole(3);
			_settings.ColRegion4 = GetAzColumnSpecForRole(4);
			_settings.ColRegion5 = GetAzColumnSpecForRole(5);
			_settings.ColLayout = GetAzColumnSpecForRole(6);
			_settings.ColTaskName = GetAzColumnSpecForRole(7);
			_settings.ColTaskSeq = GetAzColumnSpecForRole(8);
			_settings.ColOutputLink = GetAzColumnSpecForRole(9);
			_settings.ColStatus = GetAzColumnSpecForRole(10);
			_settings.TargetDriveFolderUrl = _txtDriveFolder.Text.Trim();
			_settings.LocalOutputDir = _txtLocalDir.Text.Trim();
			_settings.AutoUploadToDrive = _chkUpload.Checked;
			_settings.AutoWriteBackSheet = _chkUpload.Checked;
			_settings.KeepLocalCopy = _chkKeepLocal.Checked;
			_settings.OnlyRenderConfirmed = _chkOnlyConfirmed.Checked;
			_settings.QcEnabled = _chkQcEnabled.Checked;
			_settings.QcBlockUploadOnFail = _chkQcEnabled.Checked;
			_settings.AutoCleanupSourceAfterSuccess = _chkAutoCleanup.Checked;
			_settings.AutoWatchEnabled = _chkAutoWatch.Checked;
			_settings.AutoWatchIntervalMinutes = (int)_numWatchMinutes.Value;
			_settings.SeamFeatherPx = (_trkFeather.Value / 2) * 2;
			_settings.WatermarkEnabled = _chkWmEnabled.Checked;
			_settings.WatermarkType = Math.Max(0, _cboWmType.SelectedIndex);
			_settings.WatermarkText = _txtWmText.Text;
			_settings.WatermarkFontSize = (int)_numWmFontSize.Value;
			_settings.WatermarkTextOpacity = (int)_numWmTextOpacity.Value;
			_settings.WatermarkStrokeEnabled = _chkWmStroke.Checked;
			_settings.WatermarkImagePath = _txtWmImgPath.Text.Trim();
			_settings.WatermarkImageScalePercent = (int)_numWmImgScale.Value;
			_settings.WatermarkImageOpacity = (int)_numWmImgOpacity.Value;
			_settings.WatermarkPosition = Math.Max(0, _cboWmPos.SelectedIndex);
			_settings.WatermarkOffsetX = (int)_numWmOffX.Value;
			_settings.WatermarkOffsetY = (int)_numWmOffY.Value;
			_settings.ExportBitratePreset = Math.Max(0, _cboBitrate.SelectedIndex);
			if (_numUploadConcurrency != null) _settings.UploadConcurrency = Math.Max(1, Math.Min(8, (int)_numUploadConcurrency.Value));
			_settings.Save();
		}

		private void ApplyCanvasSizeFromCombo()
		{
			switch (_cboCanvasSize.SelectedIndex)
			{
				case 1: _settings.TargetWidth = 1920; _settings.TargetHeight = 1080; break;
				case 2: _settings.TargetWidth = 1080; _settings.TargetHeight = 1080; break;
				case 3: _settings.TargetWidth = 720; _settings.TargetHeight = 1280; break;
				default: _settings.TargetWidth = 1080; _settings.TargetHeight = 1920; break;
			}
		}

		// ===================================================================
		// Google 账号 / 表头 / 任务拉取
		// ===================================================================
		private void UpdateAuthLabel()
		{
			if (_auth.HasGoogleAuth)
			{
				_lblAuth.Text = "● Google：" + (string.IsNullOrWhiteSpace(_auth.GoogleAccountEmail) ? "已绑定（与智能合成共用）" : _auth.GoogleAccountEmail);
				_lblAuth.ForeColor = Color.FromArgb(110, 231, 183);
			}
			else
			{
				_lblAuth.Text = "● Google：未绑定（在【智能合成】导入凭据后共用）";
				_lblAuth.ForeColor = Color.FromArgb(252, 165, 165);
			}
		}

		private async Task AuthorizeAsync()
		{
			try
			{
				if (string.IsNullOrWhiteSpace(_auth.GoogleClientId))
				{
					MessageBox.Show(this, "尚未导入 Google 凭据。请先到【智能合成】板块导入 client_secret.json（一次即可，本页自动共用同一账号）。", "需要先导入凭据", MessageBoxButtons.OK, MessageBoxIcon.Information);
					return;
				}
				SetStatus("请在弹出的浏览器中登录 Gmail 并允许授权...");
				using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
				string email = await Task.Run(() => GoogleWorkspaceClient.AuthorizeInteractiveAsync(_auth, cts.Token));
				UpdateAuthLabel();
				SetStatus("● 已绑定 " + email);
			}
			catch (Exception ex)
			{
				SetStatus("× 绑定未完成：" + ex.Message);
			}
		}

		private async Task<SmartComposeSettings> CloneAuthForSheetAsync(CancellationToken ct)
		{
			await GoogleWorkspaceClient.EnsureValidAccessTokenAsync(_auth, ct).ConfigureAwait(true);
			var js = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
			var clone = js.Deserialize<SmartComposeSettings>(js.Serialize(_auth));
			clone.SheetUrl = _txtSheetUrl.Text.Trim();
			clone.SheetTabName = _cboTab.SelectedItem?.ToString() ?? string.Empty;
			return clone;
		}

		private async Task LoadHeadersAsync(bool preferUrlGid = true)
		{
			try
			{
				string prevUrl = _settings.SheetUrl ?? string.Empty;
				string prevTab = _settings.SheetTabName ?? string.Empty;
				_settings.SheetUrl = _txtSheetUrl.Text.Trim();
				SetStatus("正在读取表格工作表与表头...");
				using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
				var clone = await CloneAuthForSheetAsync(cts.Token);
				var (tabs, selected, headers) = await Task.Run(() =>
					GoogleWorkspaceClient.ReadSheetTabsAndHeadersAsync(clone, clone.SheetTabName, cts.Token, preferUrlGid));

				bool sheetOrTabChanged = !string.Equals(prevUrl.Trim(), _settings.SheetUrl.Trim(), StringComparison.OrdinalIgnoreCase)
					|| (!string.IsNullOrWhiteSpace(prevTab) && !string.Equals(prevTab, selected, StringComparison.OrdinalIgnoreCase));

				_settings.CachedSheetTabs = tabs.ToList();
				_settings.CachedSheetHeaders = headers.Select(h => h.Display).ToList();
				_loadingUi = true;
				try
				{
					_cboTab.Items.Clear();
					foreach (var t in tabs) _cboTab.Items.Add(t);
					int idx = tabs.IndexOf(selected);
					_cboTab.SelectedIndex = idx >= 0 ? idx : 0;
					ApplyAzHeaders(headers);
					AutoMapAzColumns(headers, preferSaved: !sheetOrTabChanged);
					RefreshAzRowVisibility();
				}
				finally { _loadingUi = false; }
				SaveSettingsFromUi();
				int mappedCount = _azRows.Count(r => r.RoleCombo.SelectedIndex > 0);
				SetStatus($"● 已读取「{selected}」{headers.Count} 列，自动匹配 {mappedCount} 个字段（未用列保持跳过）。");
			}
			catch (Exception ex)
			{
				SetStatus("× 读取表头失败：" + ex.Message);
				AppendLog("读取表头失败：" + ex.Message);
			}
		}

		private static bool HeaderMatchesKeyword(string headerText, string kw)
		{
			if (string.IsNullOrWhiteSpace(headerText) || string.IsNullOrWhiteSpace(kw)) return false;
			int pos = headerText.IndexOf(kw, StringComparison.OrdinalIgnoreCase);
			if (pos < 0) return false;
			// 若关键词以数字结尾（如 "区1"），避免误匹配 "区15"、"区10"
			if (char.IsDigit(kw[kw.Length - 1]))
			{
				int after = pos + kw.Length;
				if (after < headerText.Length && char.IsDigit(headerText[after]))
					return false;
			}
			return true;
		}

		private async Task FetchTasksAsync()
		{
			if (_isBusy || _isRendering) return;
			SaveSettingsFromUi();
			try
			{
				SetBusy(true);
				SetStatus("正在从谷歌表格拉取拼屏任务...");
				using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
				var list = await Task.Run(() => GoogleWorkspaceClient.ReadSplitScreenSheetTasksAsync(_auth, _settings, cts.Token));
				_tasks.Clear();
				_tasks.AddRange(list);
				RebuildList();
				UpdateRetryUploadButton();
				SetStatus($"✓ 已拉取 {_tasks.Count} 条待处理拼屏任务（已自动跳过已完成/已有成品链接的行）。");
				AppendLog($"拉取完成：{_tasks.Count} 条任务。");
				if (_tasks.Count > 0)
				{
					_list.Items[0].Selected = true;
				}
				else
				{
					SelectTask(null);
				}
			}
			catch (Exception ex)
			{
				SetStatus("× 拉取失败：" + ex.Message);
				AppendLog("拉取任务失败：" + ex.Message);
			}
			finally { SetBusy(false); }
		}

		private void RebuildList()
		{
			_list.BeginUpdate();
			_list.Items.Clear();
			foreach (var t in _tasks)
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(t.LayoutId);
				var it = new ListViewItem(t.Index.ToString()) { Tag = t, Checked = t.Selected };
				it.SubItems.Add(t.TaskName);
				it.SubItems.Add($"{layout.RegionCount}格·{layout.DisplayName}");
				it.SubItems.Add(t.Status);
				it.SubItems.Add(string.IsNullOrWhiteSpace(t.QcSummary) ? "—" : t.QcSummary);
				ColorRow(it, t);
				_list.Items.Add(it);
			}
			_list.EndUpdate();
		}

		private static void ColorRow(ListViewItem it, SplitScreenBatchTaskItem t)
		{
			string s = t.Status ?? string.Empty;
			it.ForeColor = (s.StartsWith("▲") || s.StartsWith("⚠")) ? Color.FromArgb(251, 191, 36)
				: (s.StartsWith("✓") || s.StartsWith("✅")) ? Color.FromArgb(110, 231, 183)
				: (s.StartsWith("×") || s.StartsWith("❌")) ? Color.FromArgb(252, 165, 165)
				: TextWhite;
		}

		private void RefreshRow(SplitScreenBatchTaskItem t)
		{
			if (IsDisposed) return;
			if (InvokeRequired) { BeginInvoke(new Action(() => RefreshRow(t))); return; }
			foreach (ListViewItem it in _list.Items)
			{
				if (!ReferenceEquals(it.Tag, t)) continue;
				var layout = SplitScreenBatchLayoutCatalog.GetById(t.LayoutId);
				it.SubItems[1].Text = t.TaskName;
				it.SubItems[2].Text = $"{layout.RegionCount}格·{layout.DisplayName}";
				string stText;
				if (t.Status == "☁ 上传中")
				{
					if (t.UploadProgressPercent > 0)
						stText = t.UploadSpeedMbps >= 0.05
							? $"☁ {t.UploadProgressPercent}% · {t.UploadSpeedMbps:0.0}M/s"
							: $"☁ {t.UploadProgressPercent}%";
					else
						stText = "☁ 上传 0%";
				}
				else if (t.Status == "合成中" && t.ProgressPercent > 0 && t.ProgressPercent < 100)
				{
					stText = $"合成中 {t.ProgressPercent}%";
				}
				else
				{
					stText = t.Status;
				}
				it.SubItems[3].Text = stText;
				if (it.SubItems.Count > 4)
					it.SubItems[4].Text = string.IsNullOrWhiteSpace(t.QcSummary) ? "—" : t.QcSummary;
				ColorRow(it, t);
				break;
			}
		}

		// ===================================================================
		// 预下载
		// ===================================================================
		private async Task PreDownloadAllAsync()
		{
			if (_isBusy || _isRendering || _tasks.Count == 0) return;
			SaveSettingsFromUi();
			string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
			string ffprobe = ResolveFfprobe(ffmpeg);
			_cts = new CancellationTokenSource();
			try
			{
				SetBusy(true);
				int done = 0, total = _tasks.Count, failed = 0;
				using var sem = new SemaphoreSlim(3);
				var jobs = _tasks.Select(async t =>
				{
					await sem.WaitAsync(_cts.Token).ConfigureAwait(false);
					try
					{
						t.Status = "↓ 下载中...";
						t.ErrorMessage = string.Empty;
						RefreshRow(t);
						await SplitScreenBatchRenderEngine.DownloadAndPrepareTaskMediaAsync(t, _auth, _settings, ffmpeg, ffprobe, AppendLog, _cts.Token, downloadAllFilledRegions: true).ConfigureAwait(false);
					}
					catch (OperationCanceledException) { t.Status = "已取消"; }
					catch (Exception ex)
					{
						Interlocked.Increment(ref failed);
						t.Status = "× 下载失败";
						t.ErrorMessage = ex.Message;
						AppendLog($"[{t.TaskName}] 下载失败：{ex.Message}");
					}
					finally
					{
						sem.Release();
						int d = Interlocked.Increment(ref done);
						RefreshRow(t);
						RunUi(() =>
						{
							_progress.Value = Math.Min(100, d * 100 / Math.Max(1, total));
							SetStatus($"预下载素材 {d}/{total}（失败 {failed}）...");
							if (ReferenceEquals(t, _current)) { SelectTask(t, true); }
						});
					}
				}).ToList();
				await Task.WhenAll(jobs);
				SetStatus($"✓ 预下载完成：成功 {total - failed}，失败 {failed}。请逐条审片、微调构图后确认。");
				_progress.Value = 0;
				RefreshCacheStatsLabel();
				if (_current != null) SelectTask(_current, true);
			}
			catch (Exception ex)
			{
				SetStatus("× 预下载中断：" + ex.Message);
			}
			finally { SetBusy(false); }
		}

		private static string ResolveFfprobe(string ffmpeg)
		{
			try
			{
				string dir = Path.GetDirectoryName(ffmpeg);
				if (!string.IsNullOrEmpty(dir))
				{
					string p = Path.Combine(dir, "ffprobe.exe");
					if (File.Exists(p)) return p;
				}
			}
			catch { }
			return "ffprobe.exe";
		}

		// ===================================================================
		// 任务选择与检查器同步
		// ===================================================================
		private void SelectTask(SplitScreenBatchTaskItem t, bool keepRegion = false)
		{
			_current = t;
			_loadingUi = true;
			try
			{
				if (t == null)
				{
					if (_lblTaskBadge != null) _lblTaskBadge.Text = "—";
					_lblTaskTitle.Text = "未选择任务";
					_canvas.SetTask(null, _settings.TargetWidth, _settings.TargetHeight, 0, Color.White);
					_lblRegionTitle.Text = "当前区域：—";
					if (_cardPip != null) _cardPip.Visible = false;
					if (_btnSelectPipQuick != null) _btnSelectPipQuick.Visible = false;
					return;
				}
				if (_lblTaskBadge != null) _lblTaskBadge.Text = $"#{t.Index}";
				_lblTaskTitle.Text = $"{t.TaskName}  ·  第 {t.SheetRowNumber} 行";
				var layout = SplitScreenBatchLayoutCatalog.GetById(t.LayoutId);
				for (int i = 0; i < _cboLayout.Items.Count; i++)
				{
					if (_cboLayout.Items[i] is SplitScreenBatchLayoutSpec s && s.Id == layout.Id) { _cboLayout.SelectedIndex = i; break; }
				}
				if (!keepRegion) _canvas.SelectedRegion = (layout.IsPip && layout.RegionCount > 1) ? 1 : 0;
				_cboMainRegion.Items.Clear();
				for (int i = 0; i < layout.RegionCount; i++) _cboMainRegion.Items.Add($"区域 {i + 1}" + (i == 0 ? "（默认）" : ""));
				_cboMainRegion.SelectedIndex = Math.Max(0, Math.Min(layout.RegionCount - 1, t.MainRegionIndex));
				_chkMixAudio.Checked = t.MixAllAudio;
				RefreshCanvas();
			}
			finally { _loadingUi = false; }
			SyncInspectorFromState();
			UpdateRiskLabel();
			UpdateStagePlayerButtons();
		}

		private void UpdateStagePlayerButtons()
		{
			RunUi(() =>
			{
				bool allowPlay = !_isBusy && !_isRendering;
				bool hasTask = _current != null;
				bool allReady = hasTask && _current.AllActiveDownloaded;
				var curReg = CurrentRegion();
				bool hasRegVideo = curReg != null && !string.IsNullOrWhiteSpace(curReg.LocalVideoPath) && File.Exists(curReg.LocalVideoPath);
				bool hasOutVideo = hasTask && !string.IsNullOrWhiteSpace(_current.OutputLocalPath) && File.Exists(_current.OutputLocalPath);
				if (_btnStagePlayPreview != null) _btnStagePlayPreview.Enabled = allowPlay && allReady;
				if (_cboPreviewSec != null) _cboPreviewSec.Enabled = allowPlay;
				if (_btnStagePlayRegion != null) _btnStagePlayRegion.Enabled = allowPlay && hasRegVideo;
				if (_btnStagePlayOutput != null) _btnStagePlayOutput.Enabled = allowPlay && hasOutVideo;
			});
		}

		private double? GetSelectedPreviewDurationSec()
		{
			int idx = _cboPreviewSec?.SelectedIndex ?? 1;
			return idx switch
			{
				0 => 5.0,
				1 => 10.0,
				2 => 15.0,
				_ => (double?)null
			};
		}

		private void PlaySelectedRegionSource()
		{
			var reg = CurrentRegion();
			if (reg == null || string.IsNullOrWhiteSpace(reg.LocalVideoPath) || !File.Exists(reg.LocalVideoPath))
			{
				MessageBox.Show(this, "当前区域素材尚未下载到本地，请先点击【预下载全部素材】。", "素材未就绪", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			int regionNo = _canvas.SelectedRegion + 1;
			using var f = new VideoPreviewForm(reg.LocalVideoPath, $"区域 {regionNo} 原片预览 · {_current?.TaskName}", deleteOnClose: false);
			f.ShowDialog(FindForm());
		}

		private void PlayCurrentOutputVideo()
		{
			if (_current == null || string.IsNullOrWhiteSpace(_current.OutputLocalPath) || !File.Exists(_current.OutputLocalPath))
			{
				MessageBox.Show(this, "当前任务暂无本地成品视频（若仅上传云盘，可勾选「本地留一份」）。", "暂无本地成品", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			using var f = new VideoPreviewForm(_current.OutputLocalPath, $"拼屏成品播放 · {_current.TaskName}", deleteOnClose: false);
			f.ShowDialog(FindForm());
		}

		private void RefreshCanvas()
		{
			Color bc = Color.White;
			try { bc = ColorTranslator.FromHtml(string.IsNullOrWhiteSpace(_settings.BorderColorHex) ? "#FFFFFF" : _settings.BorderColorHex); } catch { }
			_canvas.SetTask(_current, _settings.TargetWidth, _settings.TargetHeight, _settings.BorderWidth, bc, _settings.SeamFeatherPx, _settings);
		}

		private SplitScreenRegionViewState CurrentRegion()
		{
			if (_current == null) return null;
			int idx = Math.Max(0, Math.Min(4, _canvas.SelectedRegion));
			return _current.Regions != null && idx < _current.Regions.Length ? _current.Regions[idx] : null;
		}

		private void SyncInspectorFromState()
		{
			if (InvokeRequired) { BeginInvoke(new Action(SyncInspectorFromState)); return; }
			var r = CurrentRegion();
			bool has = r != null;
			_inspector.Enabled = !_isRendering;
			bool regionEnabled = has && !_isRendering;
			foreach (Control c in new Control[] { _cboFit, _trkScale, _trkX, _trkY, _btnRotLeft, _btnRotRight, _btnFlipH, _numVolume, _btnResetRegion, _cboMainRegion, _chkMixAudio, _btnConfirm, _btnApplyAll, _btnPreview, _btnPipModeWin, _btnPipModeMedia, _numPipW, _numPipH, _numPipX, _numPipY, _chkPipLockAr, _numPipRadius, _numPipBorder, _btnPipBorderColor, _btnPipApplyAll, _btnPipReset })
			{
				if (c != null) c.Enabled = regionEnabled;
			}
			if (!has)
			{
				if (_cardPip != null) _cardPip.Visible = false;
				if (_btnSelectPipQuick != null) _btnSelectPipQuick.Visible = false;
				return;
			}
			_loadingUi = true;
			try
			{
				int sel = _canvas.SelectedRegion;
				var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
				bool isPipFloat = layout.IsPip && sel > 0 && sel < layout.RegionCount;
				if (_cardPip != null) _cardPip.Visible = isPipFloat;
				if (_btnSelectPipQuick != null) _btnSelectPipQuick.Visible = layout.IsPip && sel == 0 && layout.RegionCount > 1;
				if (isPipFloat)
				{
					var effRect = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, sel);
					int wp = Math.Max(12, Math.Min(96, (int)Math.Round(effRect.Width * 100.0)));
					int hp = Math.Max(8, Math.Min(96, (int)Math.Round(effRect.Height * 100.0)));
					int xp = Math.Max(0, Math.Min(88, (int)Math.Round(effRect.X * 100.0)));
					int yp = Math.Max(0, Math.Min(92, (int)Math.Round(effRect.Y * 100.0)));
					_numPipW.Value = wp;
					_numPipH.Value = hp;
					_numPipX.Value = xp;
					_numPipY.Value = yp;
					_chkPipLockAr.Checked = r.PipLockAspect;
					_numPipRadius.Value = Math.Max(0, Math.Min(64, r.PipCornerRadius));
					_numPipBorder.Value = Math.Max(0, Math.Min(16, r.PipBorderWidth));
					if (_btnPipBorderColor != null)
					{
						Color bc = SplitScreenBatchRenderEngine.ParseHexColor(r.PipBorderColorHex, Color.White);
						_btnPipBorderColor.BackColor = bc;
						_btnPipBorderColor.ForeColor = (bc.R * 0.299 + bc.G * 0.587 + bc.B * 0.114) > 150 ? Color.Black : Color.White;
					}
					SyncPipModeButtons();
				}

				var effSz = r.SourceWidth > 0 ? SplitScreenBatchRenderEngine.GetEffectiveSourceSize(r.SourceWidth, r.SourceHeight, r) : (0, 0);
				_lblRegionTitle.Text = $"当前区域：区域 {sel + 1}" + (sel == _current.MainRegionIndex ? "（主）" : string.Empty)
					+ (effSz.Item1 > 0 ? $"  ·  {effSz.Item1}×{effSz.Item2}" : string.Empty);
				_cboFit.SelectedIndex = Math.Max(0, Math.Min(2, r.FitMode));
				int sc = (int)Math.Round(r.ScaleRatio * 100);
				_trkScale.Value = Math.Max(_trkScale.Minimum, Math.Min(_trkScale.Maximum, sc));
				_trkX.Value = Math.Max(-100, Math.Min(100, r.CropXPercent));
				_trkY.Value = Math.Max(-100, Math.Min(100, r.CropYPercent));
				_numVolume.Value = Math.Max(0, Math.Min(200, r.VolumePercent));
				_lblScale.Text = $"缩放 {r.ScaleRatio:0.00}x";
				_lblX.Text = $"左右位置 {r.CropXPercent}";
				_lblY.Text = $"上下位置 {r.CropYPercent}";
				int rot = SplitScreenBatchRenderEngine.NormalizeRotationDegrees(r.RotationDegrees);
				if (_lblRotateState != null)
					_lblRotateState.Text = $"画面旋转与镜像：{rot}°" + (r.FlipHorizontal ? " · 水平镜像" : string.Empty);
				if (_btnFlipH != null)
				{
					_btnFlipH.BackColor = r.FlipHorizontal ? Blue : CardAlt;
					_btnFlipH.ForeColor = r.FlipHorizontal ? Color.White : TextWhite;
				}
			}
			finally { _loadingUi = false; }
		}

		private void RotateCurrentRegion(int deltaDeg)
		{
			if (_isRendering || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			r.RotationDegrees = SplitScreenBatchRenderEngine.NormalizeRotationDegrees(r.RotationDegrees + deltaDeg);
			SyncInspectorFromState();
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void ToggleFlipCurrentRegion()
		{
			if (_isRendering || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			r.FlipHorizontal = !r.FlipHorizontal;
			SyncInspectorFromState();
			_canvas.Invalidate();
			ScheduleSave();
		}

		// ===================================================================
		// 画中画 (PiP) 浮窗自由调节 / 比例预设 / 磁吸定位 / 圆角描边 / 批量同步
		// ===================================================================
		private void SyncPipModeButtons()
		{
			if (_btnPipModeWin == null || _btnPipModeMedia == null) return;
			bool winMode = _canvas != null && _canvas.PipWindowEditMode;
			_btnPipModeWin.BackColor = winMode ? Color.FromArgb(8, 145, 178) : CardAlt;
			_btnPipModeWin.ForeColor = winMode ? Color.White : TextMuted;
			_btnPipModeWin.FlatAppearance.BorderColor = winMode ? Color.FromArgb(56, 189, 248) : Border;
			_btnPipModeMedia.BackColor = !winMode ? Blue : CardAlt;
			_btnPipModeMedia.ForeColor = !winMode ? Color.White : TextMuted;
			_btnPipModeMedia.FlatAppearance.BorderColor = !winMode ? Color.FromArgb(96, 165, 250) : Border;
		}

		private void OnPipNumericChanged(object sender, EventArgs e)
		{
			if (_loadingUi || _isRendering || _current == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
			int sel = _canvas.SelectedRegion;
			if (!layout.IsPip || sel <= 0 || sel >= layout.RegionCount) return;
			var r = CurrentRegion();
			if (r == null) return;

			var cur = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, sel);
			double w = (double)_numPipW.Value / 100.0;
			double h = (double)_numPipH.Value / 100.0;
			double x = (double)_numPipX.Value / 100.0;
			double y = (double)_numPipY.Value / 100.0;

			if (r.PipLockAspect && cur.Width > 0.01f && cur.Height > 0.01f)
			{
				double ratio = cur.Width / (double)cur.Height;
				if (ReferenceEquals(sender, _numPipW))
				{
					h = Math.Max(0.08, Math.Min(0.96, w / ratio));
				}
				else if (ReferenceEquals(sender, _numPipH))
				{
					w = Math.Max(0.12, Math.Min(0.96, h * ratio));
				}
			}

			w = Math.Max(0.12, Math.Min(0.96, w));
			h = Math.Max(0.08, Math.Min(0.96, h));
			x = Math.Max(0.0, Math.Min(1.0 - w, x));
			y = Math.Max(0.0, Math.Min(1.0 - h, y));

			r.HasCustomWindow = true;
			r.WindowW = Math.Round(w, 4);
			r.WindowH = Math.Round(h, 4);
			r.WindowX = Math.Round(x, 4);
			r.WindowY = Math.Round(y, 4);

			SyncInspectorFromState();
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void OnPipStyleChanged(object sender, EventArgs e)
		{
			if (_loadingUi || _isRendering || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			r.PipCornerRadius = (int)_numPipRadius.Value;
			r.PipBorderWidth = (int)_numPipBorder.Value;
			_canvas.Invalidate();
			ScheduleSave();
		}

		private void PickPipBorderColor()
		{
			var r = CurrentRegion();
			if (r == null || _isRendering) return;
			using var cd = new ColorDialog { FullOpen = true, Color = SplitScreenBatchRenderEngine.ParseHexColor(r.PipBorderColorHex, Color.White) };
			if (cd.ShowDialog(FindForm()) == DialogResult.OK)
			{
				r.PipBorderColorHex = $"#{cd.Color.R:X2}{cd.Color.G:X2}{cd.Color.B:X2}";
				if (r.PipBorderWidth == 0) r.PipBorderWidth = 3;
				SyncInspectorFromState();
				_canvas.Invalidate();
				ScheduleSave();
			}
		}

		private void ApplyPipAspectRatioPreset(double? targetPixelAr)
		{
			if (_isRendering || _current == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
			int sel = _canvas.SelectedRegion;
			if (!layout.IsPip || sel <= 0 || sel >= layout.RegionCount) return;
			var r = CurrentRegion();
			if (r == null) return;

			double ar;
			if (targetPixelAr.HasValue)
			{
				ar = targetPixelAr.Value;
			}
			else if (r.SourceWidth > 0 && r.SourceHeight > 0)
			{
				var eff = SplitScreenBatchRenderEngine.GetEffectiveSourceSize(r.SourceWidth, r.SourceHeight, r);
				ar = eff.Width / (double)Math.Max(1, eff.Height);
			}
			else
			{
				ar = 9.0 / 16.0;
			}

			var cur = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, sel);
			double cw = Math.Max(360, _settings.TargetWidth);
			double ch = Math.Max(360, _settings.TargetHeight);
			double cx = cur.X + cur.Width / 2.0;
			double cy = cur.Y + cur.Height / 2.0;

			// 保持当前小窗宽度占比基准，按目标像素宽高比反推最匹配的高度占比
			double targetPxW = Math.Max(cw * 0.18, cur.Width * cw);
			double targetPxH = targetPxW / Math.Max(0.2, ar);
			if (targetPxH > ch * 0.85)
			{
				targetPxH = ch * 0.85;
				targetPxW = targetPxH * ar;
			}
			if (targetPxW > cw * 0.90)
			{
				targetPxW = cw * 0.90;
				targetPxH = targetPxW / ar;
			}

			double nw = Math.Max(0.12, Math.Min(0.96, targetPxW / cw));
			double nh = Math.Max(0.08, Math.Min(0.96, targetPxH / ch));
			double nx = Math.Max(0.0, Math.Min(1.0 - nw, cx - nw / 2.0));
			double ny = Math.Max(0.0, Math.Min(1.0 - nh, cy - nh / 2.0));

			r.HasCustomWindow = true;
			r.WindowW = Math.Round(nw, 4);
			r.WindowH = Math.Round(nh, 4);
			r.WindowX = Math.Round(nx, 4);
			r.WindowY = Math.Round(ny, 4);

			SyncInspectorFromState();
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void SnapPipToCorner(int corner)
		{
			if (_isRendering || _current == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
			int sel = _canvas.SelectedRegion;
			if (!layout.IsPip || sel <= 0 || sel >= layout.RegionCount) return;
			var r = CurrentRegion();
			if (r == null) return;

			var cur = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, sel);
			double nw = cur.Width;
			double nh = cur.Height;
			double leftM = 0.04;
			double rightEdge = _settings.ShowSafeZoneGuide ? 0.85 : 0.96;
			double topM = _settings.ShowSafeZoneGuide ? 0.10 : 0.04;
			double botEdge = _settings.ShowSafeZoneGuide ? 0.82 : 0.96;

			double nx, ny;
			switch (corner)
			{
				case 0: nx = leftM; ny = topM; break; // 左上
				case 1: nx = rightEdge - nw; ny = topM; break; // 右上
				case 2: nx = leftM; ny = botEdge - nh; break; // 左下
				case 3: nx = rightEdge - nw; ny = botEdge - nh; break; // 右下
				default: nx = (1.0 - nw) / 2.0; ny = (1.0 - nh) / 2.0; break; // 居中
			}

			r.HasCustomWindow = true;
			r.WindowW = Math.Round(nw, 4);
			r.WindowH = Math.Round(nh, 4);
			r.WindowX = Math.Round(Math.Max(0.0, Math.Min(1.0 - nw, nx)), 4);
			r.WindowY = Math.Round(Math.Max(0.0, Math.Min(1.0 - nh, ny)), 4);

			SyncInspectorFromState();
			_canvas.Invalidate();
			ScheduleSave();
		}

		private void ResetCurrentPipWindow()
		{
			if (_isRendering || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			r.HasCustomWindow = false;
			r.WindowX = -1.0;
			r.WindowY = -1.0;
			r.WindowW = -1.0;
			r.WindowH = -1.0;
			r.PipLockAspect = false;
			r.PipCornerRadius = 16;
			r.PipBorderWidth = 3;
			r.PipBorderColorHex = "#FFFFFF";
			SyncInspectorFromState();
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void ApplyPipLayoutToSameTemplateTasks()
		{
			if (_isRendering || _current == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_current.LayoutId);
			int sel = _canvas.SelectedRegion;
			if (!layout.IsPip || sel <= 0 || sel >= layout.RegionCount) return;
			var r = CurrentRegion();
			if (r == null) return;

			var targets = _tasks.Where(t => string.Equals(t.LayoutId, _current.LayoutId, StringComparison.OrdinalIgnoreCase)).ToList();
			if (MessageBox.Show(this,
				$"将当前「区域 {sel + 1}」的小窗位置、大小、宽高比、圆角与描边样式，一键同步到全部 {targets.Count} 条「{layout.DisplayName}」任务？",
				"同步画中画小窗布局", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;

			var eff = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, sel);
			foreach (var t in targets)
			{
				if (t.Regions == null || sel >= t.Regions.Length) continue;
				var tr = t.Regions[sel];
				tr.HasCustomWindow = r.HasCustomWindow;
				tr.WindowX = r.HasCustomWindow ? r.WindowX : eff.X;
				tr.WindowY = r.HasCustomWindow ? r.WindowY : eff.Y;
				tr.WindowW = r.HasCustomWindow ? r.WindowW : eff.Width;
				tr.WindowH = r.HasCustomWindow ? r.WindowH : eff.Height;
				tr.PipLockAspect = r.PipLockAspect;
				tr.PipCornerRadius = r.PipCornerRadius;
				tr.PipBorderWidth = r.PipBorderWidth;
				tr.PipBorderColorHex = r.PipBorderColorHex;
				SplitScreenBatchRenderEngine.EvaluateCropRisk(t, _settings.TargetWidth, _settings.TargetHeight);
				PersistTaskOverride(t);
				RefreshRow(t);
			}
			_settings.Save();
			SetStatus($"✅ 已将画中画小窗布局同步到全部 {targets.Count} 条「{layout.DisplayName}」任务。");
		}

		private void OnTrackChanged(object sender, EventArgs e)
		{
			if (_loadingUi || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			double scale = _trkScale.Value / 100.0;
			scale = r.FitMode == 0 ? Math.Max(1.0, Math.Min(3.0, scale)) : Math.Max(0.5, Math.Min(2.0, scale));
			r.ScaleRatio = scale;
			r.CropXPercent = _trkX.Value;
			r.CropYPercent = _trkY.Value;
			_lblScale.Text = $"缩放 {r.ScaleRatio:0.00}x";
			_lblX.Text = $"左右位置 {r.CropXPercent}";
			_lblY.Text = $"上下位置 {r.CropYPercent}";
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void OnFitChanged(object sender, EventArgs e)
		{
			if (_loadingUi || _current == null) return;
			var r = CurrentRegion();
			if (r == null) return;
			r.FitMode = Math.Max(0, _cboFit.SelectedIndex);
			if (r.FitMode == 0 && r.ScaleRatio < 1.0) r.ScaleRatio = 1.0;
			if (r.FitMode != 0 && r.ScaleRatio > 2.0) r.ScaleRatio = 1.0;
			SyncInspectorFromState();
			_canvas.Invalidate();
			UpdateRiskLabel();
			ScheduleSave();
		}

		private void OnLayoutChanged(object sender, EventArgs e)
		{
			if (_loadingUi || _current == null) return;
			if (!(_cboLayout.SelectedItem is SplitScreenBatchLayoutSpec spec)) return;
			if (spec.Id == _current.LayoutId) return;
			var targetTask = _current;
			targetTask.LayoutId = spec.Id;
			targetTask.MainRegionIndex = 0;
			targetTask.FramingConfirmed = false;
			targetTask.Status = targetTask.AllActiveDownloaded ? "待审构图" : targetTask.Status;
			SplitScreenBatchRenderEngine.EvaluateCropRisk(targetTask, _settings.TargetWidth, _settings.TargetHeight);
			RefreshRow(targetTask);
			SelectTask(targetTask);
			ScheduleSave();

			// 切换为 3/4/5 格模板时，若新增格子在表格里已有链接但尚未预下载，自动静默补下载并即时刷新画布！
			bool needFetchExtra = false;
			int need = Math.Min(spec.RegionCount, targetTask.Regions?.Length ?? 0);
			for (int i = 0; i < need; i++)
			{
				var reg = targetTask.Regions[i];
				if (reg != null && reg.HasSource && !reg.IsDownloaded)
				{
					needFetchExtra = true;
					break;
				}
			}
			if (needFetchExtra && !_isRendering && !_isBusy)
			{
				_ = AutoDownloadMissingRegionsForTaskAsync(targetTask);
			}
		}

		private async Task AutoDownloadMissingRegionsForTaskAsync(SplitScreenBatchTaskItem task)
		{
			if (task == null || _isRendering) return;
			try
			{
				string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
				string ffprobe = ResolveFfprobe(ffmpeg);
				task.Status = "↓ 补下新区域...";
				task.ErrorMessage = string.Empty;
				RefreshRow(task);
				SetStatus($"已切换模板，正在自动补下载 [{task.TaskName}] 缺失区域素材...");
				await SplitScreenBatchRenderEngine.DownloadAndPrepareTaskMediaAsync(
					task, _auth, _settings, ffmpeg, ffprobe, AppendLog, CancellationToken.None, downloadAllFilledRegions: true);
				RefreshRow(task);
				RefreshCacheStatsLabel();
				if (ReferenceEquals(_current, task))
				{
					RunUi(() =>
					{
						RefreshCanvas();
						SyncInspectorFromState();
						UpdateRiskLabel();
						UpdateStagePlayerButtons();
						SetStatus($"✓ [{task.TaskName}] 全部区域素材已就绪，可直接微调构图！");
					});
				}
			}
			catch (Exception ex)
			{
				task.Status = "× 下载失败";
				task.ErrorMessage = ex.Message;
				RefreshRow(task);
				AppendLog($"[{task.TaskName}] 补下区域素材失败：{ex.Message}");
				SetStatus($"× [{task.TaskName}] 补下区域素材失败：{Truncate(ex.Message, 90)}");
			}
		}

		private void UpdateRiskLabel()
		{
			if (_current == null) { _lblRisk.Text = string.Empty; return; }
			SplitScreenBatchRenderEngine.EvaluateCropRisk(_current, _settings.TargetWidth, _settings.TargetHeight);
			_lblRisk.Text = _current.HasCropRisk ? _current.CropRiskHint : (_current.AllActiveDownloaded ? "✔ 当前构图无明显裁切风险。" : "尚未下载全部素材，无法评估构图。");
			_lblRisk.ForeColor = _current.HasCropRisk ? Color.FromArgb(251, 191, 36) : Color.FromArgb(110, 231, 183);
			if (!_isRendering && !_current.FramingConfirmed && _current.AllActiveDownloaded)
			{
				_current.Status = _current.HasCropRisk ? "▲ 待调构图" : "待审构图";
				RefreshRow(_current);
			}
		}

		// ===================================================================
		// 构图保存 / 确认 / 应用到全部
		// ===================================================================
		private void ScheduleSave()
		{
			_saveTimer.Stop();
			_saveTimer.Start();
		}

		private void PersistCurrentTaskOverride(bool saveFile)
		{
			if (_current == null) return;
			PersistTaskOverride(_current);
			if (saveFile) _settings.Save();
		}

		private void PersistTaskOverride(SplitScreenBatchTaskItem t)
		{
			if (t == null || t.SheetRowNumber <= 1) return;
			var ov = new SplitScreenTaskSavedOverride
			{
				SourceFingerprint = t.ComputeSourceFingerprint(),
				LayoutId = t.LayoutId,
				MainRegionIndex = t.MainRegionIndex,
				MixAllAudio = t.MixAllAudio,
				FramingConfirmed = t.FramingConfirmed,
				Regions = t.Regions.Select(r => new SplitScreenRegionViewState
				{
					FitMode = r.FitMode,
					ScaleRatio = r.ScaleRatio,
					CropXPercent = r.CropXPercent,
					CropYPercent = r.CropYPercent,
					RotationDegrees = r.RotationDegrees,
					FlipHorizontal = r.FlipHorizontal,
					VolumePercent = r.VolumePercent,
					HasCustomWindow = r.HasCustomWindow,
					WindowX = r.WindowX,
					WindowY = r.WindowY,
					WindowW = r.WindowW,
					WindowH = r.WindowH,
					PipLockAspect = r.PipLockAspect,
					PipCornerRadius = r.PipCornerRadius,
					PipBorderWidth = r.PipBorderWidth,
					PipBorderColorHex = string.IsNullOrWhiteSpace(r.PipBorderColorHex) ? "#FFFFFF" : r.PipBorderColorHex
				}).ToList()
			};
			_settings.SavedTaskOverrides[_settings.BuildTaskOverrideKey(t.SheetRowNumber)] = ov;
		}

		private void ConfirmAndNext()
		{
			if (_current == null) return;
			_current.FramingConfirmed = true;
			_current.Status = "✓ 已确认";
			PersistCurrentTaskOverride(true);
			RefreshRow(_current);
			int idx = _tasks.IndexOf(_current);
			if (idx >= 0 && idx + 1 < _tasks.Count)
			{
				_list.Items[idx + 1].Selected = true;
				_list.Items[idx + 1].EnsureVisible();
			}
			else
			{
				SetStatus("✓ 已是最后一条，全部构图审完！可点击【开始批量合成】。");
			}
		}

		private void ApplyRegionToAll()
		{
			var r = CurrentRegion();
			if (r == null || _current == null) return;
			int idx = _canvas.SelectedRegion;
			if (MessageBox.Show(this, $"把当前「区域 {idx + 1}」的填充方式 / 缩放 / 位置，覆盖到全部 {_tasks.Count} 条任务的同序号区域？\n（适用于同一批素材比例统一的情况）", "应用到全部任务", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;
			foreach (var t in _tasks)
			{
				if (t.Regions == null || idx >= t.Regions.Length) continue;
				t.Regions[idx].FitMode = r.FitMode;
				t.Regions[idx].ScaleRatio = r.ScaleRatio;
				t.Regions[idx].CropXPercent = r.CropXPercent;
				t.Regions[idx].CropYPercent = r.CropYPercent;
				t.Regions[idx].RotationDegrees = r.RotationDegrees;
				t.Regions[idx].FlipHorizontal = r.FlipHorizontal;
				SplitScreenBatchRenderEngine.EvaluateCropRisk(t, _settings.TargetWidth, _settings.TargetHeight);
				PersistTaskOverride(t);
				RefreshRow(t);
			}
			_settings.Save();
			SetStatus($"✅ 已将区域 {idx + 1} 构图应用到全部任务。");
		}

		// ===================================================================
		// 试合成 / 批量合成
		// ===================================================================
		private string BuildOutputName(SplitScreenBatchTaskItem t)
		{
			string baseName = !string.IsNullOrWhiteSpace(t.TaskName) ? t.TaskName : $"拼屏{t.Index:D3}";
			foreach (char c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
			baseName = baseName.Trim();
			if (baseName.Length > 80) baseName = baseName.Substring(0, 80);
			return baseName;
		}

		private async Task PreviewSampleAsync()
		{
			if (_current == null || _isBusy || _isRendering) return;
			if (!_current.AllActiveDownloaded)
			{
				MessageBox.Show(this, "请先点击【预下载全部素材】，等本条素材下载完成后再播放预览。", "素材未就绪", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			SaveSettingsFromUi();
			double? durLimit = GetSelectedPreviewDurationSec();
			string durLabel = durLimit.HasValue ? $"前 {durLimit.Value:0} 秒" : "完整时长";
			string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
			string ffprobe = ResolveFfprobe(ffmpeg);
			string tmp = Path.Combine(Path.GetTempPath(), "ssb_preview_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4");
			var snap = _current.CloneForRender();
			_cts = new CancellationTokenSource();
			try
			{
				SetBusy(true);
				if (_btnStagePlayPreview != null) _btnStagePlayPreview.Text = "⏳ 正在生成预览...";
				SetStatus($"正在生成拼屏动态预览（{durLabel}，含羽化/水印/声音）...");
				await Task.Run(() => SplitScreenBatchRenderEngine.RenderTaskSinglePassAsync(snap, _settings, ffmpeg, ffprobe, tmp, durLimit,
					p => RunUi(() => _progress.Value = Math.Max(0, Math.Min(100, p))), AppendLog, _cts.Token));
				_progress.Value = 0;
				SetStatus($"✓ 预览已生成（{durLabel}），正在播放...");
				using var f = new VideoPreviewForm(tmp, $"拼屏效果预览 · {_current.TaskName}（{durLabel}）", deleteOnClose: true);
				f.ShowDialog(FindForm());
				SetStatus("预览播放结束，可继续微调构图或开始批量合成。");
			}
			catch (OperationCanceledException) { SetStatus("已取消预览生成。"); }
			catch (Exception ex)
			{
				SetStatus("× 预览生成失败：" + ex.Message);
				AppendLog("预览生成失败：" + ex.Message);
				try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
			}
			finally
			{
				if (_btnStagePlayPreview != null) _btnStagePlayPreview.Text = "▶ 播放拼屏预览 (带声音)";
				SetBusy(false);
			}
		}

		private async Task StartBatchAsync()
		{
			if (_isBusy || _isRendering) return;
			SaveSettingsFromUi();
			PersistCurrentTaskOverride(true);

			var picked = _tasks.Where(t => t.Selected && (!_settings.OnlyRenderConfirmed || t.FramingConfirmed)).ToList();
			if (picked.Count == 0)
			{
				MessageBox.Show(this, _settings.OnlyRenderConfirmed ? "没有已勾选且已确认构图的任务。" : "请先拉取任务表并勾选要合成的任务。", "没有可合成任务", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			bool upload = _settings.AutoUploadToDrive;
			if (upload && string.IsNullOrWhiteSpace(_settings.TargetDriveFolderUrl))
			{
				if (MessageBox.Show(this, "已开启自动上传云盘，但未填写「云盘成品文件夹链接」。\n是否改为仅保存到本地目录继续合成？", "缺少云盘文件夹", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
					return;
				upload = false;
			}
			bool keepLocal = _settings.KeepLocalCopy || !upload;
			string localDir = string.IsNullOrWhiteSpace(_settings.LocalOutputDir)
				? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "视频拼屏批量成品")
				: _settings.LocalOutputDir;
			string workDir = keepLocal ? localDir : Path.Combine(SplitScreenBatchSettings.CacheRootDir, "render_tmp");
			Directory.CreateDirectory(workDir);

			string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
			string ffprobe = ResolveFfprobe(ffmpeg);
			var snapshots = picked.Select(t => new { Original = t, Snap = t.CloneForRender() }).ToList();

			_cts = new CancellationTokenSource();
			var ct = _cts.Token;
			SetRendering(true);
			int ok = 0, fail = 0;
			int pendingUploads = 0;
			var uploadTasks = new List<Task>();
			var cleanupLock = new object();
			int maxUploadConc = Math.Max(1, Math.Min(8, _settings.UploadConcurrency));
			using var uploadSem = new SemaphoreSlim(maxUploadConc);
			int totalUploadsQueued = 0;
			int totalUploadsFinished = 0;
			bool renderLoopFinished = false;
			try
			{
				for (int i = 0; i < snapshots.Count && !ct.IsCancellationRequested; i++)
				{
					var orig = snapshots[i].Original;
					var snap = snapshots[i].Snap;
					string tag = $"[{i + 1}/{snapshots.Count}] {orig.TaskName}";
					string outPath = null;
					try
					{
						orig.Status = "↓ 准备素材";
						RefreshRow(orig);
						SetStatus($"{tag}：准备素材...");
						await SplitScreenBatchRenderEngine.DownloadAndPrepareTaskMediaAsync(snap, _auth, _settings, ffmpeg, ffprobe, AppendLog, ct);
						// 回写下载结果到原任务（供界面/下次复用）
						for (int r = 0; r < 5; r++)
						{
							orig.Regions[r].LocalVideoPath = snap.Regions[r].LocalVideoPath;
							orig.Regions[r].ThumbnailPath = snap.Regions[r].ThumbnailPath;
							orig.Regions[r].SourceWidth = snap.Regions[r].SourceWidth;
							orig.Regions[r].SourceHeight = snap.Regions[r].SourceHeight;
						}

						string name = BuildOutputName(orig);
						outPath = Path.Combine(workDir, name + ".mp4");
						int dup = 2;
						while (File.Exists(outPath)) outPath = Path.Combine(workDir, $"{name}_{dup++}.mp4");

						orig.Status = "合成中";
						orig.QcPassed = null;
						orig.QcSummary = string.Empty;
						orig.QcDetail = string.Empty;
						RefreshRow(orig);
						int baseIdx = i;
						var renderInfo = await Task.Run(() => SplitScreenBatchRenderEngine.RenderTaskSinglePassAsync(snap, _settings, ffmpeg, ffprobe, outPath, null,
							p =>
							{
								orig.ProgressPercent = p;
								RefreshRow(orig);
								RunUi(() =>
								{
									_progress.Value = Math.Max(0, Math.Min(100, (int)Math.Round((baseIdx + p / 100.0) * 100.0 / snapshots.Count)));
									int upCnt = Volatile.Read(ref pendingUploads);
									string upHint = upCnt > 0 ? $"（后台正并发上传 {upCnt} 条）" : string.Empty;
									SetStatus($"{tag}：合成 {p}%{upHint}");
								});
							}, AppendLog, ct), ct);

						orig.OutputLocalPath = outPath;

						// 成片 4 维自动质检（画面分辨率 / 时长 / 声音电平 / 黑屏检测）
						if (_settings.QcEnabled)
						{
							orig.Status = "质检中";
							RefreshRow(orig);
							SetStatus($"{tag}：正在执行 4 维成片质检（画面/声音/时长/黑屏）...");
							var qc = await SplitScreenBatchRenderEngine.RunOutputQualityCheckAsync(
								outPath, _settings.TargetWidth, _settings.TargetHeight,
								renderInfo.RenderedDuration, renderInfo.ExpectedAudio, ffmpeg, ffprobe, ct);
							orig.QcPassed = qc.Passed;
							orig.QcSummary = qc.ShortBadge;
							orig.QcDetail = qc.DetailSummary;
							AppendLog($"{tag} 质检：{(qc.Passed ? "通过" : "未通过")} — {qc.DetailSummary}");
							RefreshRow(orig);

							if (!qc.Passed && _settings.QcBlockUploadOnFail)
							{
								Interlocked.Increment(ref fail);
								orig.Status = "× 质检拦截";
								orig.ErrorMessage = qc.DetailSummary;
								RefreshRow(orig);
								continue;
							}
						}

						if (upload)
						{
							// 流水线异步后台多路并发上传 + 实时进度速率可视化 + 回填表格
							orig.Status = "☁ 排队上传";
							orig.ProgressPercent = 100;
							orig.UploadProgressPercent = 0;
							orig.UploadSpeedMbps = 0;
							RefreshRow(orig);
							Interlocked.Increment(ref pendingUploads);
							Interlocked.Increment(ref totalUploadsQueued);

							var uOrig = orig;
							var uTag = tag;
							var uOutPath = outPath;
							bool uKeepLocal = keepLocal;
							bool uAutoClean = _settings.AutoCleanupSourceAfterSuccess;

							var upTask = Task.Run(async () =>
							{
								await uploadSem.WaitAsync(ct).ConfigureAwait(false);
								try
								{
									uOrig.Status = "☁ 上传中";
									uOrig.ErrorMessage = string.Empty;
									uOrig.UploadProgressPercent = 0;
									uOrig.UploadSpeedMbps = 0;
									RefreshRow(uOrig);

									int lastUiPct = -1;
									long lastUiTick = 0;
									string driveUrl = await GoogleWorkspaceClient.UploadFileAndShareAsync(
										_auth, uOutPath, _settings.TargetDriveFolderUrl,
										(pct, mbps) =>
										{
											uOrig.UploadProgressPercent = pct;
											uOrig.UploadSpeedMbps = mbps;
											long nowTick = Environment.TickCount;
											if (pct >= 100 || pct - lastUiPct >= 2 || (nowTick - lastUiTick) >= 220)
											{
												lastUiPct = pct;
												lastUiTick = nowTick;
												RefreshRow(uOrig);
												if (Volatile.Read(ref renderLoopFinished))
												{
													double totalSpeed = 0;
													int activeCnt = 0;
													foreach (var tk in _tasks)
													{
														if (tk != null && tk.Status == "☁ 上传中") { activeCnt++; totalSpeed += tk.UploadSpeedMbps; }
													}
													int left = Volatile.Read(ref pendingUploads);
													int qTotal = Math.Max(1, Volatile.Read(ref totalUploadsQueued));
													int qDone = Volatile.Read(ref totalUploadsFinished);
													int overallPct = Math.Max(0, Math.Min(99, (int)Math.Round(qDone * 100.0 / qTotal)));
													RunUi(() => { _progress.Value = overallPct; });
													string spTxt = totalSpeed >= 0.05 ? $" · 总速率 {totalSpeed:0.1} MB/s" : string.Empty;
													SetStatus($"全部合成完毕 · 后台 {activeCnt}/{maxUploadConc} 路并发上传中（剩余 {left} 条{spTxt}）...");
												}
											}
										}, ct).ConfigureAwait(false);

									uOrig.UploadProgressPercent = 100;
									uOrig.Status = "☁ 回填表格";
									RefreshRow(uOrig);
									uOrig.OutputDriveUrl = driveUrl;
									await GoogleWorkspaceClient.UpdateSplitScreenSheetRowAsync(_auth, _settings, uOrig.SheetRowNumber, driveUrl, "已完成", ct).ConfigureAwait(false);
									if (!uKeepLocal)
									{
										try { File.Delete(uOutPath); } catch { }
										uOrig.OutputLocalPath = string.Empty;
									}
									uOrig.Status = "✓ 已上传回填";
									uOrig.UploadSpeedMbps = 0;
									Interlocked.Increment(ref ok);
									AppendLog($"{uTag} 上传回填完成 → {driveUrl}");

									if (uAutoClean)
									{
										int cleaned;
										lock (cleanupLock)
										{
											cleaned = SplitScreenBatchRenderEngine.CleanupTaskSourceMedia(uOrig, _tasks);
										}
										if (cleaned > 0) AppendLog($"{uTag} 已自动清理 {cleaned} 个临时源素材缓存文件。");
										RefreshCacheStatsLabel();
									}
								}
								catch (OperationCanceledException)
								{
									uOrig.Status = "已取消";
									uOrig.UploadSpeedMbps = 0;
								}
								catch (Exception ex)
								{
									Interlocked.Increment(ref fail);
									uOrig.Status = "× 上传失败";
									uOrig.UploadSpeedMbps = 0;
									uOrig.ErrorMessage = ex.Message;
									AppendLog($"{uTag} 上传/回填失败：{ex.Message}");
									try { await GoogleWorkspaceClient.UpdateSplitScreenSheetRowAsync(_auth, _settings, uOrig.SheetRowNumber, null, "上传失败：" + Truncate(ex.Message, 60), CancellationToken.None).ConfigureAwait(false); } catch { }
								}
								finally
								{
									uploadSem.Release();
									Interlocked.Decrement(ref pendingUploads);
									Interlocked.Increment(ref totalUploadsFinished);
									RefreshRow(uOrig);
								}
							});
							uploadTasks.Add(upTask);
						}
						else
						{
							orig.Status = "✓ 已完成(本地)";
							orig.ProgressPercent = 100;
							Interlocked.Increment(ref ok);
							AppendLog($"{tag} 完成 → {outPath}");
							RefreshRow(orig);

							if (_settings.AutoCleanupSourceAfterSuccess)
							{
								int cleaned = SplitScreenBatchRenderEngine.CleanupTaskSourceMedia(orig, _tasks);
								if (cleaned > 0) AppendLog($"{tag} 已自动清理 {cleaned} 个临时源素材缓存文件。");
								RefreshCacheStatsLabel();
							}
						}
					}
					catch (OperationCanceledException)
					{
						orig.Status = "已取消";
						if (outPath != null) try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
						RefreshRow(orig);
						break;
					}
					catch (Exception ex)
					{
						Interlocked.Increment(ref fail);
						orig.Status = "× 失败";
						orig.ErrorMessage = ex.Message;
						AppendLog($"{tag} 失败：{ex.Message}");
						if (outPath != null) try { if (File.Exists(outPath) && new FileInfo(outPath).Length < 4096) File.Delete(outPath); } catch { }
						if (upload)
						{
							try { await GoogleWorkspaceClient.UpdateSplitScreenSheetRowAsync(_auth, _settings, orig.SheetRowNumber, null, "失败：" + Truncate(ex.Message, 60), CancellationToken.None); } catch { }
						}
						RefreshRow(orig);
					}
				}

				Volatile.Write(ref renderLoopFinished, true);
				if (uploadTasks.Count > 0)
				{
					int leftUp = Volatile.Read(ref pendingUploads);
					if (leftUp > 0) SetStatus($"全部合成完毕 · 后台 {maxUploadConc} 路并发上传中（剩余 {leftUp} 条）...");
					try { await Task.WhenAll(uploadTasks); } catch { }
				}

				_progress.Value = 0;
				SetStatus($"✓ 批量合成结束：成功 {ok}，失败 {fail}" + (ct.IsCancellationRequested ? "（已手动停止）" : "。"));
				if (keepLocal && ok > 0)
				{
					try { Process.Start(new ProcessStartInfo { FileName = localDir, UseShellExecute = true }); } catch { }
				}
			}
			finally
			{
				SetRendering(false);
				UpdateStagePlayerButtons();
				UpdateRetryUploadButton();
			}
		}

		private string ResolveExistingRenderedVideoPath(SplitScreenBatchTaskItem t)
		{
			if (t == null) return string.Empty;
			if (!string.IsNullOrWhiteSpace(t.OutputLocalPath) && File.Exists(t.OutputLocalPath) && new FileInfo(t.OutputLocalPath).Length >= 20480)
				return t.OutputLocalPath;

			string baseName = BuildOutputName(t);
			string renderTmp = Path.Combine(SplitScreenBatchSettings.CacheRootDir, "render_tmp");
			string cand1 = Path.Combine(renderTmp, baseName + ".mp4");
			if (File.Exists(cand1) && new FileInfo(cand1).Length >= 20480) return cand1;

			string localDir = string.IsNullOrWhiteSpace(_settings?.LocalOutputDir)
				? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "视频拼屏批量成品")
				: _settings.LocalOutputDir;
			string cand2 = Path.Combine(localDir, baseName + ".mp4");
			if (File.Exists(cand2) && new FileInfo(cand2).Length >= 20480) return cand2;

			return string.Empty;
		}

		private void UpdateRetryUploadButton()
		{
			RunUi(() =>
			{
				if (_btnRetryUpload == null) return;
				int failedCnt = 0;
				int cachedReadyCnt = 0;
				foreach (var t in _tasks)
				{
					if (t == null) continue;
					string st = t.Status ?? string.Empty;
					if (st.StartsWith("✓ 已上传")) continue;
					string existing = ResolveExistingRenderedVideoPath(t);
					if (string.IsNullOrEmpty(existing)) continue;
					if (st.Contains("上传失败") || st.Contains("排队上传") || st.Contains("上传中") || st == "已取消")
						failedCnt++;
					else
						cachedReadyCnt++;
				}

				if (failedCnt > 0)
				{
					_btnRetryUpload.Text = $"↻ 重传失败 ({failedCnt})";
					_btnRetryUpload.BackColor = Color.FromArgb(146, 64, 14);
					_btnRetryUpload.ForeColor = Color.FromArgb(254, 243, 199);
					_btnRetryUpload.FlatAppearance.BorderColor = Color.FromArgb(245, 158, 11);
				}
				else if (cachedReadyCnt > 0)
				{
					_btnRetryUpload.Text = $"↻ 续传缓存 ({cachedReadyCnt})";
					_btnRetryUpload.BackColor = Color.FromArgb(14, 52, 74);
					_btnRetryUpload.ForeColor = Color.FromArgb(125, 211, 252);
					_btnRetryUpload.FlatAppearance.BorderColor = Color.FromArgb(56, 189, 248);
				}
				else
				{
					_btnRetryUpload.Text = "↻ 仅重传失败项";
					_btnRetryUpload.BackColor = Color.FromArgb(14, 52, 74);
					_btnRetryUpload.ForeColor = Color.FromArgb(125, 211, 252);
					_btnRetryUpload.FlatAppearance.BorderColor = Color.FromArgb(14, 116, 144);
				}
				_btnRetryUpload.Enabled = !_isBusy && !_isRendering;
			});
		}

		private async Task RetryFailedUploadsAsync()
		{
			if (_isBusy || _isRendering) return;
			SaveSettingsFromUi();
			if (string.IsNullOrWhiteSpace(_settings.TargetDriveFolderUrl))
			{
				MessageBox.Show(this, "请先填写「云盘成品目录」链接，再执行重传。", "缺少云盘目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			// 1) 优先收集所有「× 上传失败 / 中断未传完」且已有成片的任务
			var queue = new List<(SplitScreenBatchTaskItem Task, string VideoPath)>();
			foreach (var t in _tasks)
			{
				if (t == null) continue;
				string st = t.Status ?? string.Empty;
				if (st.StartsWith("✓ 已上传")) continue;
				if (st.Contains("上传失败") || st.Contains("排队上传") || st.Contains("上传中") || st == "已取消")
				{
					string p = ResolveExistingRenderedVideoPath(t);
					if (!string.IsNullOrEmpty(p)) queue.Add((t, p));
				}
			}

			// 2) 若当前无明确“上传失败”标记（例如重启软件重新拉表后），自动扫描 render_tmp / 本地目录里已有成片的待传任务
			if (queue.Count == 0)
			{
				foreach (var t in _tasks)
				{
					if (t == null || !t.Selected) continue;
					string st = t.Status ?? string.Empty;
					if (st.StartsWith("✓ 已上传")) continue;
					string p = ResolveExistingRenderedVideoPath(t);
					if (!string.IsNullOrEmpty(p)) queue.Add((t, p));
				}
				if (queue.Count > 0)
				{
					if (MessageBox.Show(this,
						$"检测到 {queue.Count} 条待完成任务在本机缓存/目录中已有合成好的成片（无需重新渲染）。\n\n是否立即直接上传谷歌云盘并回填表格？",
						"发现可续传的已合成成片", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
						return;
				}
			}

			if (queue.Count == 0)
			{
				MessageBox.Show(this, "当前没有可重传的本地成片（所有失败项需先有已合成的成片文件）。", "无可重传项", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			bool keepLocal = _settings.KeepLocalCopy;
			bool autoClean = _settings.AutoCleanupSourceAfterSuccess;
			string renderTmpDir = Path.GetFullPath(Path.Combine(SplitScreenBatchSettings.CacheRootDir, "render_tmp")) + Path.DirectorySeparatorChar;
			_cts?.Dispose();
			_cts = new CancellationTokenSource();
			var ct = _cts.Token;
			SetRendering(true);
			int ok = 0, fail = 0, done = 0;
			var cleanupLock = new object();

			try
			{
				int maxUploadConc = Math.Max(1, Math.Min(8, _settings.UploadConcurrency));
				SetStatus($"正在 {maxUploadConc} 路并发续传 {queue.Count} 条已合成成片至谷歌云盘（跳过重新渲染）...");
				AppendLog($"开始仅重传失败/缓存成片：共 {queue.Count} 条，并发 {maxUploadConc} 路。");
				using var uploadSem = new SemaphoreSlim(maxUploadConc);
				var tasks = new List<Task>();

				for (int qi = 0; qi < queue.Count; qi++)
				{
					var (uOrig, uPath) = queue[qi];
					string uTag = $"[重传 {qi + 1}/{queue.Count}] {uOrig.TaskName}";
					uOrig.OutputLocalPath = uPath;
					uOrig.Status = "☁ 排队上传";
					uOrig.UploadProgressPercent = 0;
					uOrig.UploadSpeedMbps = 0;
					RefreshRow(uOrig);

					tasks.Add(Task.Run(async () =>
					{
						await uploadSem.WaitAsync(ct).ConfigureAwait(false);
						try
						{
							ct.ThrowIfCancellationRequested();
							uOrig.Status = "☁ 上传中";
							uOrig.UploadProgressPercent = 0;
							uOrig.UploadSpeedMbps = 0;
							RefreshRow(uOrig);

							int lastUiPct = -1;
							long lastUiTick = 0;
							string driveUrl = await GoogleWorkspaceClient.UploadFileAndShareAsync(
								_auth, uPath, _settings.TargetDriveFolderUrl,
								(pct, mbps) =>
								{
									uOrig.UploadProgressPercent = pct;
									uOrig.UploadSpeedMbps = mbps;
									long nowTick = Environment.TickCount;
									if (pct >= 100 || pct - lastUiPct >= 2 || (nowTick - lastUiTick) >= 220)
									{
										lastUiPct = pct;
										lastUiTick = nowTick;
										RefreshRow(uOrig);
										double totalSpeed = 0;
										int activeCnt = 0;
										foreach (var tk in _tasks)
										{
											if (tk != null && tk.Status == "☁ 上传中") { activeCnt++; totalSpeed += tk.UploadSpeedMbps; }
										}
										int curDone = Volatile.Read(ref done);
										string spTxt = totalSpeed >= 0.05 ? $" · 总速率 {totalSpeed:0.1} MB/s" : string.Empty;
										SetStatus($"续传成片 ({curDone}/{queue.Count}) · {activeCnt}/{maxUploadConc} 路并发上传中{spTxt}...");
									}
								}, ct).ConfigureAwait(false);

							uOrig.UploadProgressPercent = 100;
							uOrig.Status = "☁ 回填表格";
							RefreshRow(uOrig);
							uOrig.OutputDriveUrl = driveUrl;
							await GoogleWorkspaceClient.UpdateSplitScreenSheetRowAsync(_auth, _settings, uOrig.SheetRowNumber, driveUrl, "已完成", ct).ConfigureAwait(false);

							bool isInRenderTmp = Path.GetFullPath(uPath).StartsWith(renderTmpDir, StringComparison.OrdinalIgnoreCase);
							if (!keepLocal && isInRenderTmp)
							{
								try { File.Delete(uPath); } catch { }
								uOrig.OutputLocalPath = string.Empty;
							}
							uOrig.Status = "✓ 已上传回填";
							uOrig.UploadSpeedMbps = 0;
							Interlocked.Increment(ref ok);
							AppendLog($"{uTag} 重传回填完成 → {driveUrl}");

							if (autoClean)
							{
								int cleaned;
								lock (cleanupLock)
								{
									cleaned = SplitScreenBatchRenderEngine.CleanupTaskSourceMedia(uOrig, _tasks);
								}
								if (cleaned > 0) AppendLog($"{uTag} 已自动清理 {cleaned} 个临时源素材缓存文件。");
								RefreshCacheStatsLabel();
							}
						}
						catch (OperationCanceledException)
						{
							uOrig.Status = "已取消";
							uOrig.UploadSpeedMbps = 0;
						}
						catch (Exception ex)
						{
							Interlocked.Increment(ref fail);
							uOrig.Status = "× 上传失败";
							uOrig.UploadSpeedMbps = 0;
							uOrig.ErrorMessage = ex.Message;
							AppendLog($"{uTag} 重传失败：{ex.Message}");
							try { await GoogleWorkspaceClient.UpdateSplitScreenSheetRowAsync(_auth, _settings, uOrig.SheetRowNumber, null, "上传失败：" + Truncate(ex.Message, 60), CancellationToken.None).ConfigureAwait(false); } catch { }
						}
						finally
						{
							uploadSem.Release();
							int curDone = Interlocked.Increment(ref done);
							int pct = (int)Math.Round(curDone * 100.0 / Math.Max(1, queue.Count));
							RunUi(() => { _progress.Value = Math.Max(0, Math.Min(100, pct)); });
							SetStatus($"正在续传成片 ({curDone}/{queue.Count})：成功 {Volatile.Read(ref ok)}，失败 {Volatile.Read(ref fail)}...");
							RefreshRow(uOrig);
						}
					}));
				}

				try { await Task.WhenAll(tasks); } catch { }
				RunUi(() => _progress.Value = 0);
				SetStatus($"✓ 重传结束：成功 {ok}，失败 {fail}" + (ct.IsCancellationRequested ? "（已手动停止）" : "。"));
			}
			finally
			{
				SetRendering(false);
				UpdateStagePlayerButtons();
				UpdateRetryUploadButton();
				RefreshCacheStatsLabel();
			}
		}

		private static string Truncate(string s, int max)
		{
			if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? string.Empty;
			return s.Substring(0, max) + "…";
		}

		// ===================================================================
		// 状态与锁定
		// ===================================================================
		private void SetBusy(bool busy)
		{
			_isBusy = busy;
			_btnFetch.Enabled = !busy && !_isRendering;
			_btnDownload.Enabled = !busy && !_isRendering;
			_btnStart.Enabled = !busy && !_isRendering;
			if (_btnRetryUpload != null) _btnRetryUpload.Enabled = !busy && !_isRendering;
			_btnPreview.Enabled = !busy && !_isRendering;
			_btnStop.Enabled = busy || _isRendering;
			UpdateStagePlayerButtons();
		}

		private void SetRendering(bool rendering)
		{
			_isRendering = rendering;
			_canvas.IsLocked = rendering;
			// 保持右侧参数栏与左侧任务列表可自由滚动查看（包括合成/后台上传期间查看第 25~30 条进度），仅锁定可编辑控件
			_inspector.Enabled = true;
			SyncInspectorFromState();
			foreach (Control c in new Control[] { _cboCanvasSize, _numBorder, _trkFeather, _chkWmEnabled, _pnlWmBody })
			{
				if (c != null) c.Enabled = !rendering;
			}
			_cboLayout.Enabled = !rendering;
			_list.Enabled = true;
			_configPanel.Enabled = !rendering;
			_btnFetch.Enabled = !rendering;
			_btnDownload.Enabled = !rendering;
			_btnStart.Enabled = !rendering;
			if (_btnRetryUpload != null) _btnRetryUpload.Enabled = !rendering;
			_btnPreview.Enabled = !rendering;
			_btnStop.Enabled = rendering;
			_chkUpload.Enabled = !rendering;
			_chkKeepLocal.Enabled = !rendering;
			_chkOnlyConfirmed.Enabled = !rendering;
			_chkQcEnabled.Enabled = !rendering;
			_chkAutoCleanup.Enabled = !rendering;
			_chkAutoWatch.Enabled = !rendering;
			_numWatchMinutes.Enabled = !rendering;
			if (_numUploadConcurrency != null) _numUploadConcurrency.Enabled = !rendering;
			_btnClearCache.Enabled = !rendering;
			UpdateStagePlayerButtons();
			if (rendering) SetStatus("[已锁定] 批量合成中，构图参数已锁定，避免中途改动造成不一致。");
		}

		// ===================================================================
		// 缓存查看 / 清理 & 定时自动巡检（增量拉取 + 静默预下载，不打扰调参）
		// ===================================================================
		private void RefreshCacheStatsLabel()
		{
			RunUi(() =>
			{
				if (_btnClearCache == null) return;
				var (_, bytes) = SplitScreenBatchRenderEngine.GetCacheStats();
				double mb = bytes / (1024.0 * 1024.0);
				_btnClearCache.Text = $"清理缓存 ({mb:0.0} MB)";
			});
		}

		private void OpenCacheFolder()
		{
			try
			{
				string dir = SplitScreenBatchSettings.CacheRootDir;
				Directory.CreateDirectory(Path.Combine(dir, "render_tmp"));
				Directory.CreateDirectory(Path.Combine(dir, "videos"));
				Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
			}
			catch (Exception ex)
			{
				SetStatus("打开缓存目录失败：" + ex.Message);
			}
		}

		private void ClearUnusedCacheNow()
		{
			if (_isRendering) return;
			var (deleted, freed) = SplitScreenBatchRenderEngine.ClearUnusedCache(_tasks);
			RefreshCacheStatsLabel();
			double mb = freed / (1024.0 * 1024.0);
			SetStatus(deleted > 0
				? $"✓ 已安全清理 {deleted} 个冗余缓存文件，释放 {mb:0.0} MB（未完成任务的素材已自动保留）。"
				: "当前没有可清理的冗余缓存文件（正在待处理的素材已受保护）。");
		}

		private void SyncAutoWatchSchedule(bool resetNow)
		{
			if (_lblWatchState == null) return;
			if (!_settings.AutoWatchEnabled)
			{
				_nextAutoWatchAt = DateTime.MaxValue;
				_lblWatchState.Text = "分钟 · 已关闭";
				_lblWatchState.ForeColor = TextMuted;
				return;
			}
			int mins = Math.Max(1, Math.Min(120, _settings.AutoWatchIntervalMinutes));
			if (resetNow || _nextAutoWatchAt == DateTime.MaxValue)
				_nextAutoWatchAt = DateTime.Now.AddMinutes(mins);
			_lblWatchState.Text = $"分钟 · 下次 {_nextAutoWatchAt:HH:mm}";
			_lblWatchState.ForeColor = Color.FromArgb(110, 231, 183);
		}

		private async Task OnAutoWatchTickAsync()
		{
			if (!_settings.AutoWatchEnabled || _isAutoWatchChecking || _isBusy || _isRendering) return;
			if (DateTime.Now < _nextAutoWatchAt) return;
			if (!_auth.HasGoogleAuth || string.IsNullOrWhiteSpace(_settings.SheetUrl))
			{
				SyncAutoWatchSchedule(resetNow: true);
				return;
			}

			_isAutoWatchChecking = true;
			try
			{
				_lblWatchState.Text = "分钟 · 巡检中...";
				_lblWatchState.ForeColor = Color.FromArgb(251, 191, 36);

				using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
				var fetched = await Task.Run(() => GoogleWorkspaceClient.ReadSplitScreenSheetTasksAsync(_auth, _settings, cts.Token));
				var existingRows = new HashSet<int>(_tasks.Select(x => x.SheetRowNumber));
				var added = fetched.Where(x => !existingRows.Contains(x.SheetRowNumber)).ToList();

				if (added.Count > 0)
				{
					int nextIdx = _tasks.Count > 0 ? _tasks.Max(x => x.Index) + 1 : 1;
					foreach (var item in added)
					{
						item.Index = nextIdx++;
						_tasks.Add(item);
					}
					RebuildList();
					AppendLog($"[定时巡检] 发现 {added.Count} 条新任务，正在后台静默预下载等待您调参...");
					SetStatus($"● 定时巡检发现 {added.Count} 条新任务，正在后台预下载...");

					string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
					string ffprobe = ResolveFfprobe(ffmpeg);
					using var sem = new SemaphoreSlim(2);
					var dlJobs = added.Select(async t =>
					{
						await sem.WaitAsync().ConfigureAwait(false);
						try
						{
							t.Status = "↓ 下载中...";
							RefreshRow(t);
							await SplitScreenBatchRenderEngine.DownloadAndPrepareTaskMediaAsync(t, _auth, _settings, ffmpeg, ffprobe, AppendLog, CancellationToken.None, downloadAllFilledRegions: true).ConfigureAwait(false);
						}
						catch (Exception ex)
						{
							t.Status = "× 下载失败";
							t.ErrorMessage = ex.Message;
							AppendLog($"[定时巡检] [{t.TaskName}] 预下载失败：{ex.Message}");
						}
						finally
						{
							sem.Release();
							RefreshRow(t);
						}
					}).ToList();
					await Task.WhenAll(dlJobs);
					RefreshCacheStatsLabel();
					SetStatus($"✓ 定时巡检完成：已自动预下载 {added.Count} 条新任务，随时可微调构图！");
				}
			}
			catch (Exception ex)
			{
				AppendLog("[定时巡检] 拉取异常：" + ex.Message);
			}
			finally
			{
				_isAutoWatchChecking = false;
				SyncAutoWatchSchedule(resetNow: true);
			}
		}

		private void SetStatus(string msg)
		{
			RunUi(() => { _lblStatus.Text = msg; });
		}

		private void AppendLog(string msg)
		{
			RunUi(() =>
			{
				if (_txtLog.TextLength > 60000) _txtLog.Clear();
				_txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
			});
		}

		private void RunUi(Action a)
		{
			if (IsDisposed) return;
			if (InvokeRequired) { try { BeginInvoke(a); } catch { } }
			else a();
		}

		public void OnActivated()
		{
			UpdateAuthLabel();
			RefreshCacheStatsLabel();
		}

		/// <summary>
		/// 实时拖拽滚动条跟随面板：拦截 WM_VSCROLL / WM_HSCROLL 的 SB_THUMBTRACK 消息，
		/// 解决默认 WinForms Panel 拖拽边缘滑块时内容不动、松手才跳动的卡顿手感。
		/// </summary>
		private sealed class SmoothScrollPanel : Panel
		{
			private const int WM_HSCROLL = 0x0114;
			private const int WM_VSCROLL = 0x0115;
			private const int SB_HORZ = 0;
			private const int SB_VERT = 1;
			private const int SB_THUMBPOSITION = 4;
			private const int SB_THUMBTRACK = 5;
			private const uint SIF_TRACKPOS = 0x10;

			[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
			private struct SCROLLINFO
			{
				public uint cbSize;
				public uint fMask;
				public int nMin;
				public int nMax;
				public uint nPage;
				public int nPos;
				public int nTrackPos;
			}

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			private static extern bool GetScrollInfo(IntPtr hwnd, int fnBar, ref SCROLLINFO lpsi);

			public SmoothScrollPanel()
			{
				SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
			}

			// 返回 AutoScrollPosition（不含 Padding.Top 偏移），彻底消除点击 NumericUpDown 上下三角时滚动条每次上移 8px 的跳动 Bug！
			protected override Point ScrollToControl(Control activeControl) => AutoScrollPosition;

			protected override void WndProc(ref Message m)
			{
				if (m.Msg == WM_VSCROLL || m.Msg == WM_HSCROLL)
				{
					int code = (int)(m.WParam.ToInt64() & 0xFFFF);
					if (code == SB_THUMBTRACK || code == SB_THUMBPOSITION)
					{
						bool isVert = m.Msg == WM_VSCROLL;
						var si = new SCROLLINFO
						{
							cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(SCROLLINFO)),
							fMask = SIF_TRACKPOS
						};
						if (GetScrollInfo(Handle, isVert ? SB_VERT : SB_HORZ, ref si))
						{
							if (isVert)
							{
								int pos = Math.Max(VerticalScroll.Minimum, Math.Min(VerticalScroll.Maximum, si.nTrackPos));
								AutoScrollPosition = new Point(-AutoScrollPosition.X, pos);
							}
							else
							{
								int pos = Math.Max(HorizontalScroll.Minimum, Math.Min(HorizontalScroll.Maximum, si.nTrackPos));
								AutoScrollPosition = new Point(pos, -AutoScrollPosition.Y);
							}
							Invalidate(true);
							Update();
							return;
						}
					}
				}
				base.WndProc(ref m);
			}

			protected override void OnMouseWheel(MouseEventArgs e)
			{
				base.OnMouseWheel(e);
				Invalidate(true);
				Update();
			}
		}

		/// <summary>
		/// 现代暗色卡片容器：绘制 1px 细边框与顶部/左侧微光强调条，告别平庸素黑框。
		/// </summary>
		private sealed class StudioCard : Panel
		{
			public Color BorderColor { get; set; } = Border;
			public Color AccentColor { get; set; } = Color.Transparent;

			public StudioCard()
			{
				DoubleBuffered = true;
				SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			}

			protected override void OnPaint(PaintEventArgs e)
			{
				base.OnPaint(e);
				var g = e.Graphics;
				using (var pen = new Pen(BorderColor, 1f))
				{
					g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
				}
				if (AccentColor.A > 0)
				{
					using var br = new SolidBrush(AccentColor);
					g.FillRectangle(br, 1, 1, 3, Math.Max(0, Height - 2));
				}
			}
		}

		/// <summary>
		/// 全暗色自绘下拉框：消除 WinForms 默认白边/灰箭头割裂感，支持角色强调色高亮边框。
		/// </summary>
		private sealed class DarkComboBox : ComboBox
		{
			private const int WM_PAINT = 0x000F;
			private const int WM_PRINT = 0x0317;
			private const int WM_PRINTCLIENT = 0x0318;
			public Color AccentBorderColor { get; set; } = Color.Empty;

			public DarkComboBox()
			{
				DropDownStyle = ComboBoxStyle.DropDownList;
				FlatStyle = FlatStyle.Flat;
				DrawMode = DrawMode.OwnerDrawFixed;
				ItemHeight = 19;
				Height = 23;
				BackColor = InputBg;
				ForeColor = TextWhite;
				Font = new Font("Microsoft YaHei UI", 8.2f);
			}

			protected override void OnDrawItem(DrawItemEventArgs e)
			{
				var pal = UiAppearanceManager.Palette;
				if (e.Index < 0 || e.Index >= Items.Count)
				{
					using var emptyBg = new SolidBrush(pal.InputBg);
					e.Graphics.FillRectangle(emptyBg, e.Bounds);
					return;
				}
				bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
				bool isEdit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
				Color bg = selected && !isEdit ? pal.AccentPrimary : pal.InputBg;
				string txt = Items[e.Index]?.ToString() ?? string.Empty;
				bool isSkip = txt.StartsWith("（跳过）");
				Color fg = selected && !isEdit ? Color.White : (isSkip ? pal.TextMuted : pal.TextPrimary);

				using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
				var tr = new Rectangle(e.Bounds.X + 5, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 18), e.Bounds.Height);
				TextRenderer.DrawText(e.Graphics, txt, Font, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}

			private void PaintDarkChrome(Graphics g)
			{
				var pal = UiAppearanceManager.Palette;
				Color bColor = AccentBorderColor.IsEmpty
					? (Focused || DroppedDown ? pal.BorderFocus : pal.BorderStrong)
					: AccentBorderColor;
				var arrowRect = new Rectangle(Width - 20, 1, 19, Height - 2);
				using (var ab = new SolidBrush(pal.InputBg)) g.FillRectangle(ab, arrowRect);
				using (var div = new Pen(pal.Border, 1f))
					g.DrawLine(div, Width - 20, 3, Width - 20, Height - 4);
				int cx = Width - 10;
				int cy = Height / 2;
				Point[] tri = { new Point(cx - 4, cy - 2), new Point(cx + 4, cy - 2), new Point(cx, cy + 3) };
				g.SmoothingMode = SmoothingMode.AntiAlias;
				using (var tb = new SolidBrush(AccentBorderColor.IsEmpty ? pal.TextMuted : AccentBorderColor))
					g.FillPolygon(tb, tri);
				using var bp = new Pen(bColor, 1f);
				g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);
			}

			protected override void WndProc(ref Message m)
			{
				base.WndProc(ref m);
				if (m.Msg == WM_PAINT)
				{
					using var g = Graphics.FromHwnd(Handle);
					PaintDarkChrome(g);
				}
				else if ((m.Msg == WM_PRINT || m.Msg == WM_PRINTCLIENT) && m.WParam != IntPtr.Zero)
				{
					using var g = Graphics.FromHdc(m.WParam);
					PaintDarkChrome(g);
				}
			}
		}

		/// <summary>
		/// 现代暗色自绘任务列表：暗色表头 + 斑马纹行 + 柔和选中条 + 语义化状态色。
		/// </summary>
		private sealed class DarkListView : ListView
		{
			private const int WM_ERASEBKGND = 0x0014;
			public float ScaleFontSize { get; set; } = 8.0f;

			public DarkListView()
			{
				DoubleBuffered = true;
				OwnerDraw = true;
				SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
			}

			protected override void WndProc(ref Message m)
			{
				if (m.Msg == WM_ERASEBKGND && m.WParam != IntPtr.Zero)
				{
					// 用深色底填充列表末尾空白区域，彻底消除滚动到底部或行数较少时的底部白块
					using var g = Graphics.FromHdc(m.WParam);
					using var br = new SolidBrush(BackColor);
					g.FillRectangle(br, ClientRectangle);
					m.Result = (IntPtr)1;
					return;
				}
				base.WndProc(ref m);
			}

			protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
			{
				var pal = UiAppearanceManager.Palette;
				using (var bg = new SolidBrush(pal.TableHeaderBg))
					e.Graphics.FillRectangle(bg, e.Bounds);
				using (var line = new Pen(pal.Border, 1f))
				{
					e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
					e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
				}
				var tr = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 10), e.Bounds.Height);
				Font hdrFont = UiAppearanceManager.GetCachedFont("Microsoft YaHei UI", UiAppearanceManager.ScaleFontSize(8.6f, 8.6f), FontStyle.Bold);
				TextRenderer.DrawText(e.Graphics, e.Header.Text, hdrFont, tr, pal.TableHeaderFg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}

			protected override void OnDrawItem(DrawListViewItemEventArgs e)
			{
				// 子项由 OnDrawSubItem 统一绘制，防止闪烁
			}

			protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
			{
				var pal = UiAppearanceManager.Palette;
				bool isSel = e.Item.Selected;
				Color bg = isSel
					? pal.RowSelectedBg
					: (e.ItemIndex % 2 == 0 ? pal.RowEvenBg : pal.RowOddBg);

				using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);

				// 状态列内置可视化实时进度条（上传中 / 合成中一眼看清进度条与百分比速率）
				if (e.ColumnIndex == 3 && e.Item?.Tag is SplitScreenBatchTaskItem taskItem)
				{
					int barPct = 0;
					Color barFill = Color.Empty;
					Color barLine = Color.Empty;
					if (taskItem.Status == "☁ 上传中" || taskItem.Status == "☁ 回填表格")
					{
						barPct = taskItem.Status == "☁ 回填表格" ? 100 : Math.Max(0, Math.Min(100, taskItem.UploadProgressPercent));
						barFill = pal.ProgressUploadFill;
						barLine = pal.SemanticInfo;
					}
					else if (taskItem.Status == "合成中" && taskItem.ProgressPercent > 0)
					{
						barPct = Math.Max(0, Math.Min(100, taskItem.ProgressPercent));
						barFill = pal.ProgressRenderFill;
						barLine = pal.SemanticSuccess;
					}
					if (barPct > 0 && e.Bounds.Width > 8)
					{
						int fillW = Math.Max(3, (int)Math.Round((e.Bounds.Width - 2) * (barPct / 100.0)));
						using var pb = new SolidBrush(barFill);
						e.Graphics.FillRectangle(pb, e.Bounds.X + 1, e.Bounds.Y + 2, fillW, Math.Max(2, e.Bounds.Height - 5));
						using var pl = new SolidBrush(barLine);
						e.Graphics.FillRectangle(pl, e.Bounds.X + 1, e.Bounds.Bottom - 3, fillW, 2);
					}
				}
				if (isSel && e.ColumnIndex == 0)
				{
					using var acc = new SolidBrush(pal.AccentPrimary);
					e.Graphics.FillRectangle(acc, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
				}
				using (var sep = new Pen(pal.Border, 1f))
				{
					e.Graphics.DrawLine(sep, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
				}

				int leftPad = 6;
				if (CheckBoxes && e.ColumnIndex == 0)
				{
					int boxSz = UiAppearanceManager.FontScaleLevel == UiFontScaleLevel.Senior ? 15 : 13;
					var box = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - boxSz) / 2, boxSz, boxSz);
					using (var bb = new SolidBrush(e.Item.Checked ? pal.AccentPrimary : pal.InputBg)) e.Graphics.FillRectangle(bb, box);
					using (var bp = new Pen(e.Item.Checked ? pal.BorderFocus : pal.BorderStrong, 1f)) e.Graphics.DrawRectangle(bp, box);
					if (e.Item.Checked)
					{
						using var cp = new Pen(Color.White, 1.8f);
						e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
						e.Graphics.DrawLines(cp, new[]
						{
							new Point(box.X + 3, box.Y + boxSz / 2),
							new Point(box.X + boxSz / 2, box.Y + boxSz - 3),
							new Point(box.X + boxSz - 3, box.Y + 3)
						});
					}
					leftPad = boxSz + 10;
				}

				Color fg = pal.TextPrimary;
				string txt = e.SubItem.Text ?? string.Empty;
				if (e.ColumnIndex == 0) fg = pal.TextMuted;
				else if (e.ColumnIndex == 2) fg = pal.TextSecondary;
				else if (e.ColumnIndex == 3 || e.ColumnIndex == 4)
				{
					if (txt.StartsWith("✓") || txt.StartsWith("✅")) fg = pal.SemanticSuccess;
					else if (txt.StartsWith("▲") || txt.StartsWith("⚠")) fg = pal.SemanticWarning;
					else if (txt.StartsWith("×") || txt.StartsWith("❌")) fg = pal.SemanticDanger;
					else if (txt.StartsWith("↓") || txt.StartsWith("☁") || txt.StartsWith("渲染") || txt.StartsWith("合成")) fg = pal.SemanticInfo;
					else fg = pal.TextMuted;
				}

				var tr = new Rectangle(e.Bounds.X + leftPad, e.Bounds.Y, Math.Max(4, e.Bounds.Width - leftPad - 4), e.Bounds.Height);
				float effFontSize = Math.Max(UiAppearanceManager.MinReadableFontSize, Math.Min(13.5f, ScaleFontSize));
				Font cellFont = UiAppearanceManager.GetCachedFont("Microsoft YaHei UI", effFontSize, e.ColumnIndex == 1 ? FontStyle.Bold : FontStyle.Regular);
				TextRenderer.DrawText(e.Graphics, txt, cellFont, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}
		}
	}
}
