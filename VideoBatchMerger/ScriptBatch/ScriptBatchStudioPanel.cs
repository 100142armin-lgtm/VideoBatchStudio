using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace VideoBatchMerger.ScriptBatch
{
	internal sealed class ScriptBatchStudioPanel : UserControl
	{
		private readonly MainForm _mainForm;
		private readonly ScriptBatchSettings _settings;
		private readonly List<ScriptBatchItem> _items = new List<ScriptBatchItem>();
		private readonly List<string> _footageFiles = new List<string>();

		private CancellationTokenSource _cts;
		private bool _isProcessing = false;

		// 控件引用：文案表格
		private DataGridView _grid;

		// 控件引用：语音与引擎
		private ComboBox _cboTtsEngine;
		private ComboBox _cboDefaultVoice;
		private Button _btnElevenKeys;
		private Button _btnFetchCloudVoices;
		private Button _btnChatterboxSettings;
		private CancellationTokenSource _auditionCts;
		private bool _isLoadingSettings = false;
		private Panel _pnlCustomVoiceId;
		private TextBox _txtCustomVoiceId;
		private Label _lblVoiceHint;
		private ComboBox _cboRate;
		private Button _btnAudition;
		private bool _isAuditioning = false;

		// 控件引用：团队制作人员与命名规范
		private TextBox _txtProducerName;
		private CheckBox _chkNamingRule;
		private Label _lblFileNamePreview;

		// 控件引用：画面与素材池
		private ComboBox _cboCanvasRatio;
		private ComboBox _cboFootageStrategy;
		private TextBox _txtFootageFolder;
		private Label _lblFootageCount;
		private CheckBox _chkBgmEnabled;
		private TextBox _txtBgmPath;
		private TrackBar _trkBgmVol;
		private Label _lblBgmVol;

		// 控件引用：字幕样式与 XY 轴位置调节
		private ComboBox _cboSubtitleStyle;
		private NumericUpDown _numSubtitleSize;
		private ComboBox _cboSubtitleMode;
		private CheckBox _chkSubtitleUppercase;
		private CheckBox _chkSubtitleScrollPanel;
		private TrackBar _trkSubtitlePos;
		private Label _lblSubtitlePos;
		private TrackBar _trkSubtitleX;
		private Label _lblSubtitleX;
		private Button _btnPresetLibrary;
		private Label _lblCloudStyleSummary;

		// 控件引用：视频水印 (文字水印 / 图片水印 与 XY 轴位置调节)
		private CheckBox _chkWatermarkEnabled;
		private ComboBox _cboWatermarkType;
		private Panel _pnlTextWatermark;
		private Panel _pnlImageWatermark;
		private TextBox _txtWatermarkText;
		private ComboBox _cboWatermarkFontSize;
		private Button _btnWatermarkColor;
		private TrackBar _trkWatermarkOpacity;
		private Label _lblWatermarkOpacity;
		private TextBox _txtWatermarkImgPath;
		private TrackBar _trkWatermarkScale;
		private Label _lblWatermarkScale;
		private TrackBar _trkWatermarkImgOpacity;
		private Label _lblWatermarkImgOpacity;
		private ComboBox _cboWatermarkPos;
		private TrackBar _trkWatermarkX;
		private Label _lblWatermarkX;
		private TrackBar _trkWatermarkY;
		private Label _lblWatermarkY;

		// 控件引用：GIF 动图贴纸 与 云端特效实时微调
		private CloudStyle.CloudFxInspectorControl _cloudFxInspector;
		private GifStickerItem _selectedSticker = null;
		private ListBox _lstGifStickers;
		private Panel _pnlStickerDetails;
		private TextBox _txtStickerPath;
		private TrackBar _trkStickerX;
		private Label _lblStickerX;
		private TrackBar _trkStickerY;
		private Label _lblStickerY;
		private TrackBar _trkStickerScale;
		private Label _lblStickerScale;
		private TrackBar _trkStickerRotate;
		private Label _lblStickerRotate;
		private TrackBar _trkStickerOpacity;
		private Label _lblStickerOpacity;
		private NumericUpDown _numStickerStart;
		private NumericUpDown _numStickerDuration;
		private ComboBox _cboStickerMotion;
		private Panel _pnlStickerMotionParams;
		private TrackBar _trkStickerEndX;
		private TrackBar _trkStickerEndY;
		private TrackBar _trkStickerStartX;
		private TrackBar _trkStickerStartY;
		private Label _lblStickerStartX;
		private Label _lblStickerStartY;
		private Label _lblStickerEndX;
		private Label _lblStickerEndY;
		private NumericUpDown _numStickerMoveDuration;
		private bool _isSyncingStickerDetails;
		private CheckBox _chkStickerLoop;
		private readonly Dictionary<string, Image> _stickerImageCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, MemoryStream> _stickerPreviewStreams = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, EventHandler> _stickerAnimationHandlers = new Dictionary<string, EventHandler>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _stickerPreviewPending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _stickerPreviewFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		// 控件引用：输出与控制台
		private FlowLayoutPanel _leftTopBar;
		private FlowLayoutPanel _rightSettingsFlow;
		private Panel _pnlTopExec;
		private Panel _pnlSettingsLockedBanner;
		private TextBox _txtOutputDir;
		private Button _btnBrowseOutput;
		private Button _btnStartBatch;
		private Button _btnStopBatch;
		private ProgressBar _progressBar;
		private Label _lblStatusText;
		private Button _btnOpenOutput;
		private Button _btnPreviewSelected;
		private ComboBox _cboPreviewDuration;
		private Button _btnPlayPreview;
		private Panel _previewHeaderPanel;
		private Panel _previewBottomContainer;
		private WebView2 _videoPreviewView;
		private CancellationTokenSource _previewCts;
		private bool _isPreviewRendering;
		private bool _isPreviewPlaying;
		private string _lastPreviewVideoPath;
		private string _lastPreviewHtmlPath;
		private string _cachedPreviewScriptKey;
		private string _cachedPreviewAudioPath;
		private string _cachedPreviewSrtPath;

		// 实时预览视窗 (WebView2 60FPS 所见即所得引擎 + GDI+ 兜底)
		private PreviewCanvasBox _previewCanvas;
		private Image _cachedFootageThumbnail = null;
		private string _cachedFootageThumbnailBase64 = null;
		private string _cachedFootageThumbnailUrl = null;
		private string _cachedFootageVideoPath = null;
		private string _mappedFootageDir = null;
		private readonly string _previewMediaCacheDir = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"VideoBatchStudio",
			"ScriptBatchPreviewCache"
		);
		private readonly Dictionary<string, string> _stagedStickerUrlMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		private int _thumbnailRequestId;
		private Microsoft.Web.WebView2.WinForms.WebView2 _webViewPreview;
		private bool _isWebViewReady = false;
		private bool _isWebViewUpdating = false;

		// 调色板
		private static Color BgCanvas => UiAppearanceManager.Palette.CanvasBg;
		private static Color CardBg => UiAppearanceManager.Palette.CardBg;
		private static Color CardBorder => UiAppearanceManager.Palette.CardAltBg;
		private static Color InputBg => UiAppearanceManager.Palette.InputBg;
		private static Color TextPrimary => UiAppearanceManager.Palette.TextPrimary;
		private static Color TextMuted => UiAppearanceManager.Palette.TextMuted;
		private static Color AccentBlue => UiAppearanceManager.Palette.AccentPrimary;
		private static Color AccentYellow => UiAppearanceManager.Palette.SemanticWarning;
		private static Color AccentGreen => UiAppearanceManager.Palette.SemanticSuccess;
		private static readonly Color AccentOrange = Color.FromArgb(234, 88, 12);

		public ScriptBatchStudioPanel(MainForm mainForm)
		{
			_mainForm = mainForm;
			_settings = ScriptBatchSettings.Load();

			Dock = DockStyle.Fill;
			BackColor = BgCanvas;
			Font = new Font("Microsoft YaHei UI", 9f);

			InitializeUi();
			ApplyLoadedSettings();
			ScanFootageFolder();
			UpdateKeyButtonText();
			UpdatePreview();
			UpdateFileNamePreview();

			if (_mainForm != null)
			{
				_mainForm.FormClosing += (_, _) => { _previewCts?.Cancel(); SaveSettings(); };
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				_auditionCts?.Cancel();
				foreach (var pair in _stickerImageCache)
				{
					if (_stickerAnimationHandlers.TryGetValue(pair.Key, out var handler))
						ImageAnimator.StopAnimate(pair.Value, handler);
					pair.Value.Dispose();
				}
				foreach (var stream in _stickerPreviewStreams.Values) stream.Dispose();
				_cachedFootageThumbnail?.Dispose();
			}
			base.Dispose(disposing);
		}

		private void InitializeUi()
		{
			// 三栏可拖拽布局：左(文案表格) | 中(实时预览) | 右(参数控制台)
			// 栏与栏之间各有一条 6px 拖拽分隔条，鼠标悬停变为 ↔ 光标，拖动时三栏内容实时等比例缩放
			var host = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = BgCanvas
			};

			var leftPanel = BuildLeftScriptGridPanel();
			var centerPanel = BuildCenterPreviewPanel();
			var rightPanel = BuildRightSettingsPanel();
			leftPanel.Dock = DockStyle.None;
			centerPanel.Dock = DockStyle.None;
			rightPanel.Dock = DockStyle.None;

			var splitterL = CreateColumnSplitter();
			var splitterR = CreateColumnSplitter();

			host.Controls.Add(leftPanel);
			host.Controls.Add(splitterL);
			host.Controls.Add(centerPanel);
			host.Controls.Add(splitterR);
			host.Controls.Add(rightPanel);

			const int SplitW = 6;
			const int MinLeft = 320, MinCenter = 260, MinRight = 300;

			double leftRatio = _settings.LayoutLeftRatio > 0.1 && _settings.LayoutLeftRatio < 0.8 ? _settings.LayoutLeftRatio : 0.38;
			double rightRatio = _settings.LayoutRightRatio > 0.1 && _settings.LayoutRightRatio < 0.8 ? _settings.LayoutRightRatio : 0.28;

			void Relayout()
			{
				int totalW = host.ClientSize.Width;
				int h = host.ClientSize.Height;
				if (totalW <= 0 || h <= 0) return;

				int usable = Math.Max(0, totalW - SplitW * 2);
				int lw = (int)Math.Round(usable * leftRatio);
				int rw = (int)Math.Round(usable * rightRatio);

				// 最小宽度保护 (窗口过窄时按比例让步)
				if (usable >= MinLeft + MinCenter + MinRight)
				{
					lw = Math.Max(MinLeft, lw);
					rw = Math.Max(MinRight, rw);
					if (usable - lw - rw < MinCenter)
					{
						int deficit = MinCenter - (usable - lw - rw);
						int takeL = Math.Min(deficit / 2 + deficit % 2, lw - MinLeft);
						lw -= takeL;
						deficit -= takeL;
						rw -= Math.Min(deficit, rw - MinRight);
					}
				}
				int cw = Math.Max(0, usable - lw - rw);

				host.SuspendLayout();
				leftPanel.SetBounds(0, 0, lw, h);
				splitterL.SetBounds(lw, 0, SplitW, h);
				centerPanel.SetBounds(lw + SplitW, 0, cw, h);
				splitterR.SetBounds(lw + SplitW + cw, 0, SplitW, h);
				rightPanel.SetBounds(lw + SplitW * 2 + cw, 0, rw, h);
				host.ResumeLayout(true);
			}

			void WireDrag(Panel splitter, bool isLeft)
			{
				bool dragging = false;
				splitter.MouseDown += (_, e) =>
				{
					if (e.Button != MouseButtons.Left) return;
					dragging = true;
					splitter.Capture = true;
					splitter.BackColor = Color.FromArgb(59, 130, 246);
				};
				splitter.MouseMove += (_, e) =>
				{
					if (!dragging) return;
					int usable = Math.Max(1, host.ClientSize.Width - SplitW * 2);
					int x = host.PointToClient(splitter.PointToScreen(e.Location)).X;
					if (isLeft)
					{
						int lw = Math.Max(MinLeft, Math.Min(x, usable - (int)(usable * rightRatio) - MinCenter));
						leftRatio = lw / (double)usable;
					}
					else
					{
						int rw = host.ClientSize.Width - x - SplitW;
						rw = Math.Max(MinRight, Math.Min(rw, usable - (int)(usable * leftRatio) - MinCenter));
						rightRatio = rw / (double)usable;
					}
					Relayout();
					host.Update(); // 拖动过程中立即重绘，实时看到缩放效果
				};
				splitter.MouseUp += (_, _) =>
				{
					if (!dragging) return;
					dragging = false;
					splitter.Capture = false;
					splitter.BackColor = Color.FromArgb(30, 41, 59);
					_settings.LayoutLeftRatio = leftRatio;
					_settings.LayoutRightRatio = rightRatio;
					SaveSettings();
				};
				// 双击分隔条恢复默认比例
				splitter.DoubleClick += (_, _) =>
				{
					leftRatio = 0.38;
					rightRatio = 0.28;
					Relayout();
					_settings.LayoutLeftRatio = leftRatio;
					_settings.LayoutRightRatio = rightRatio;
					SaveSettings();
				};
			}

			WireDrag(splitterL, true);
			WireDrag(splitterR, false);
			host.Resize += (_, _) => Relayout();

			Controls.Add(host);
			Relayout();
		}

		private Panel CreateColumnSplitter()
		{
			var splitter = new Panel
			{
				Cursor = Cursors.VSplit,
				BackColor = UiAppearanceManager.Palette.Border
			};
			// 中间绘制三个小圆点作为抓手提示
			splitter.Paint += (s, e) =>
			{
				var p = (Panel)s;
				int cx = p.Width / 2;
				int cy = p.Height / 2;
				using var dotBrush = new SolidBrush(UiAppearanceManager.Palette.TextMuted);
				for (int i = -1; i <= 1; i++)
				{
					e.Graphics.FillEllipse(dotBrush, cx - 1.5f, cy + i * 8 - 1.5f, 3, 3);
				}
			};
			splitter.MouseEnter += (s, _) => { var p = (Panel)s; if (!p.Capture) p.BackColor = UiAppearanceManager.Palette.BorderStrong; };
			splitter.MouseLeave += (s, _) => { var p = (Panel)s; if (!p.Capture) p.BackColor = UiAppearanceManager.Palette.Border; };
			return splitter;
		}

		private Panel BuildLeftScriptGridPanel()
		{
			var panel = new Panel
			{
				Dock = DockStyle.Fill,
				Padding = new Padding(10),
				BackColor = BgCanvas
			};

			var topBar = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				Height = 44,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				Padding = new Padding(0, 0, 0, 6)
			};
			_leftTopBar = topBar;

			var btnPaste = CreateButton("📋 粘贴剪贴板 (Ctrl+V)", AccentBlue, Color.White, 160);
			btnPaste.Click += (_, _) => PasteClipboardData();
			topBar.Controls.Add(btnPaste);

			var btnImport = CreateButton("📄 导入表格/TXT", CardBorder, TextPrimary, 120);
			btnImport.Click += (_, _) => ImportTextOrCsvFile();
			topBar.Controls.Add(btnImport);

			var btnAddRow = CreateButton("➕ 新建空行", CardBorder, TextPrimary, 95);
			btnAddRow.Click += (_, _) => AddEmptyRow();
			topBar.Controls.Add(btnAddRow);

			var btnDelete = CreateButton("🗑️ 删除选中", CardBorder, TextPrimary, 90);
			btnDelete.Click += (_, _) => DeleteSelectedRows();
			topBar.Controls.Add(btnDelete);

			var btnClear = CreateButton("🧹 全部清空", CardBorder, TextPrimary, 90);
			btnClear.Click += (_, _) => ClearAllRows();
			topBar.Controls.Add(btnClear);

			panel.Controls.Add(topBar);

			// 表格组件
			_grid = new DataGridView
			{
				Dock = DockStyle.Fill,
				BackgroundColor = CardBg,
				ForeColor = TextPrimary,
				GridColor = CardBorder,
				BorderStyle = BorderStyle.None,
				RowHeadersVisible = false,
				AllowUserToAddRows = false,
				SelectionMode = DataGridViewSelectionMode.FullRowSelect,
				EnableHeadersVisualStyles = false,
				ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
				ColumnHeadersHeight = 38
			};

			_grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(24, 34, 53);
			_grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
			_grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
			_grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

			_grid.DefaultCellStyle.BackColor = CardBg;
			_grid.DefaultCellStyle.ForeColor = TextPrimary;
			_grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(37, 99, 235);
			_grid.DefaultCellStyle.SelectionForeColor = Color.White;
			_grid.RowTemplate.Height = 34;

			var colId = new DataGridViewTextBoxColumn { HeaderText = "#", Width = 45, ReadOnly = true, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter } };
			var colCode = new DataGridViewTextBoxColumn { HeaderText = "文案代码", Width = 85, DefaultCellStyle = { ForeColor = AccentYellow } };
			var colTitle = new DataGridViewTextBoxColumn { HeaderText = "中文文案/标题", Width = 145 };
			var colScript = new DataGridViewTextBoxColumn { HeaderText = "目标配音文案 (葡语)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
			var colVoice = new DataGridViewTextBoxColumn { HeaderText = "指定音色", Width = 150 };
			var colStatus = new DataGridViewTextBoxColumn { HeaderText = "状态", Width = 85, ReadOnly = true };
			var colQc = new DataGridViewTextBoxColumn
			{
				HeaderText = "4重质检雷达 (点击查看)",
				Width = 145,
				ReadOnly = true,
				DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter }
			};

			_grid.Columns.AddRange(colId, colCode, colTitle, colScript, colVoice, colStatus, colQc);

			_grid.CellClick += (s, e) =>
			{
				if (e.RowIndex >= 0 && e.ColumnIndex == 6)
				{
					if (_grid.Rows[e.RowIndex].Tag is ScriptBatchItem item)
					{
						using var dlg = new QcReportDialog(item);
						dlg.ShowDialog(this);
					}
				}
			};

			_grid.KeyDown += (s, e) =>
			{
				if (e.Control && e.KeyCode == Keys.V)
				{
					PasteClipboardData();
					e.Handled = true;
				}
				else if (e.KeyCode == Keys.Delete)
				{
					DeleteSelectedRows();
					e.Handled = true;
				}
			};

			_grid.SelectionChanged += (s, e) =>
			{
				UpdatePreview();
				UpdateFileNamePreview();
			};

			_grid.CellValueChanged += (s, e) =>
			{
				SyncGridEditsToItems();
				UpdateFileNamePreview();
				UpdatePreview();
			};

			panel.Controls.Add(_grid);
			_grid.BringToFront();

			return panel;
		}

		private Panel BuildCenterPreviewPanel()
		{
			var panel = new Panel
			{
				Dock = DockStyle.Fill,
				Padding = new Padding(6, 10, 6, 10),
				BackColor = BgCanvas
			};

			var container = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				BackColor = CardBg,
				Padding = new Padding(10),
				ColumnCount = 1,
				RowCount = 3
			};
			container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			container.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));
			container.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
			container.RowStyles.Add(new RowStyle(SizeType.Absolute, 74f));
			var previewViewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.FromArgb(7, 10, 18) };

			// 顶部栏：预览标题 + 右侧【时长选择 + ▶ 实机播放 + 🎨 字幕预设库】
			var headerPanel = new Panel
			{
				Dock = DockStyle.Fill,
				Height = 38,
				Margin = Padding.Empty,
				BackColor = Color.FromArgb(20, 28, 44),
				Padding = new Padding(10, 4, 8, 4)
			};
			_previewHeaderPanel = headerPanel;

			var rightHeaderPanel = new Panel
			{
				Dock = DockStyle.Right,
				Width = 316,
				Height = 30
			};

			_cboPreviewDuration = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Location = new Point(0, 3),
				Width = 72,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 8.2f)
			};
			_cboPreviewDuration.Items.AddRange(new object[] { "5 秒", "8 秒", "10 秒", "完整视频" });
			_cboPreviewDuration.SelectedIndexChanged += (_, _) => SaveSettings();
			rightHeaderPanel.Controls.Add(_cboPreviewDuration);

			_btnPlayPreview = CreateButton("▶ 实机播放", AccentGreen, Color.White, 110);
			_btnPlayPreview.Location = new Point(78, 1);
			_btnPlayPreview.Height = 28;
			_btnPlayPreview.Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold);
			_btnPlayPreview.Click += async (_, _) => await StartOrStopVideoPreviewAsync();
			rightHeaderPanel.Controls.Add(_btnPlayPreview);

			_btnPresetLibrary = CreateButton("🎨 字幕预设库", AccentOrange, Color.White, 122);
			_btnPresetLibrary.Location = new Point(194, 1);
			_btnPresetLibrary.Height = 28;
			_btnPresetLibrary.Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold);
			_btnPresetLibrary.Click += (_, _) =>
			{
				using var dlg = new SubtitlePresetDialog(_settings, () =>
				{
					ApplyLoadedSettings();
					UpdatePreview();
				});
				dlg.ShowDialog(this);
			};
			rightHeaderPanel.Controls.Add(_btnPresetLibrary);

			var lblTitle = new Label
			{
				Dock = DockStyle.Fill,
				AutoSize = false,
				AutoEllipsis = true,
				Text = "📱 手机成片实时预览 (9:16)",
				Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold),
				ForeColor = AccentYellow,
				TextAlign = ContentAlignment.MiddleLeft
			};
			headerPanel.Controls.Add(lblTitle);
			headerPanel.Controls.Add(rightHeaderPanel);

			// 底部控件区：字幕位置微调 + 实时命名预览 (高度 74px，双行精准对齐，绝不换行遮挡)
			var bottomContainer = new Panel
			{
				Dock = DockStyle.Fill,
				Height = 74,
				Margin = Padding.Empty,
				BackColor = Color.FromArgb(20, 28, 44),
				Padding = new Padding(8, 4, 8, 4)
			};
			_previewBottomContainer = bottomContainer;

			// 第1行：Y轴垂直滑杆 + [底 82%] [中 50%] [顶 20%]
			var rowY = new Panel
			{
				Dock = DockStyle.Top,
				Height = 25,
				Margin = new Padding(0)
			};
			_lblSubtitlePos = new Label
			{
				Dock = DockStyle.Left,
				Width = 82,
				TextAlign = ContentAlignment.MiddleLeft,
				Text = $"↕️ 垂直: {_settings.SubtitleVerticalPercent}%",
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold)
			};
			var btnYGroup = new FlowLayoutPanel
			{
				Dock = DockStyle.Right,
				AutoSize = true,
				WrapContents = false,
				Margin = new Padding(0),
				Padding = new Padding(0)
			};
			var btnBottom = CreateButton("底 82%", CardBorder, TextPrimary, 48);
			btnBottom.Height = 22;
			btnBottom.Font = new Font("Microsoft YaHei UI", 7.8f);
			btnBottom.Click += (_, _) =>
			{
				_trkSubtitlePos.Value = 82;
				_settings.SubtitleVerticalPercent = 82;
				_lblSubtitlePos.Text = "↕️ 垂直: 82%";
				UpdatePreview();
				SaveSettings();
			};
			btnYGroup.Controls.Add(btnBottom);

			var btnMid = CreateButton("中 50%", CardBorder, TextPrimary, 48);
			btnMid.Height = 22;
			btnMid.Font = new Font("Microsoft YaHei UI", 7.8f);
			btnMid.Click += (_, _) =>
			{
				_trkSubtitlePos.Value = 50;
				_settings.SubtitleVerticalPercent = 50;
				_lblSubtitlePos.Text = "↕️ 垂直: 50%";
				UpdatePreview();
				SaveSettings();
			};
			btnYGroup.Controls.Add(btnMid);

			var btnTop = CreateButton("顶 20%", CardBorder, TextPrimary, 48);
			btnTop.Height = 22;
			btnTop.Font = new Font("Microsoft YaHei UI", 7.8f);
			btnTop.Click += (_, _) =>
			{
				_trkSubtitlePos.Value = 20;
				_settings.SubtitleVerticalPercent = 20;
				_lblSubtitlePos.Text = "↕️ 垂直: 20%";
				UpdatePreview();
				SaveSettings();
			};
			btnYGroup.Controls.Add(btnTop);

			_trkSubtitlePos = new TrackBar
			{
				Dock = DockStyle.Fill,
				Height = 22,
				TickStyle = TickStyle.None,
				Minimum = 15,
				Maximum = 88,
				Value = Math.Max(15, Math.Min(88, _settings.SubtitleVerticalPercent))
			};
			WireLiveTrackBar(_trkSubtitlePos, val =>
			{
				_settings.SubtitleVerticalPercent = val;
				_lblSubtitlePos.Text = $"↕️ 垂直: {val}%";
			}, () => SaveSettings());

			rowY.Controls.Add(_trkSubtitlePos);
			rowY.Controls.Add(btnYGroup);
			rowY.Controls.Add(_lblSubtitlePos);

			// 第2行：X轴水平滑杆 + [🎯 居中 0]
			var rowX = new Panel
			{
				Dock = DockStyle.Top,
				Height = 25,
				Margin = new Padding(0)
			};
			_lblSubtitleX = new Label
			{
				Dock = DockStyle.Left,
				Width = 82,
				TextAlign = ContentAlignment.MiddleLeft,
				Text = $"↔️ 水平: {_settings.SubtitleOffsetX}px",
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold)
			};
			var btnResetX = CreateButton("🎯 居中 0", CardBorder, TextPrimary, 58);
			btnResetX.Dock = DockStyle.Right;
			btnResetX.Height = 22;
			btnResetX.Font = new Font("Microsoft YaHei UI", 7.8f);
			btnResetX.Click += (_, _) =>
			{
				_trkSubtitleX.Value = 0;
				_settings.SubtitleOffsetX = 0;
				_lblSubtitleX.Text = "↔️ 水平: 0px";
				UpdatePreview();
				SaveSettings();
			};

			_trkSubtitleX = new TrackBar
			{
				Dock = DockStyle.Fill,
				Height = 22,
				TickStyle = TickStyle.None,
				Minimum = -350,
				Maximum = 350,
				Value = Math.Max(-350, Math.Min(350, _settings.SubtitleOffsetX))
			};
			WireLiveTrackBar(_trkSubtitleX, val =>
			{
				_settings.SubtitleOffsetX = val;
				_lblSubtitleX.Text = $"↔️ 水平: {val}px";
			}, () => SaveSettings());

			rowX.Controls.Add(_trkSubtitleX);
			rowX.Controls.Add(btnResetX);
			rowX.Controls.Add(_lblSubtitleX);

			// 第3行：实时命名预览行
			_lblFileNamePreview = new Label
			{
				Dock = DockStyle.Bottom,
				Height = 18,
				Text = "📌 导出成片命名预览: 加载中...",
				ForeColor = Color.FromArgb(147, 197, 253),
				Font = new Font("Microsoft YaHei UI", 8f),
				AutoEllipsis = true
			};

			bottomContainer.Controls.Add(_lblFileNamePreview);
			bottomContainer.Controls.Add(rowX);
			bottomContainer.Controls.Add(rowY);

			// 手机模拟大屏画布 (全景真机渲染)
			_previewCanvas = new PreviewCanvasBox(this)
			{
				Dock = DockStyle.Fill,
				BackColor = Color.FromArgb(7, 10, 18)
			};

			// 独立的中间单元格限定手机画布高度，避免 Fill 控件延伸到工具栏背后。
			previewViewport.Controls.Add(_previewCanvas);
			container.Controls.Add(headerPanel, 0, 0);
			container.Controls.Add(previewViewport, 0, 1);
			container.Controls.Add(bottomContainer, 0, 2);

			try
			{
				EnsureWebView2LoaderArchitecture();
				_webViewPreview = new Microsoft.Web.WebView2.WinForms.WebView2
				{
					Dock = DockStyle.Fill,
					Visible = false
				};
				previewViewport.Controls.Add(_webViewPreview);
				_webViewPreview.BringToFront();

				_videoPreviewView = new WebView2 { Dock = DockStyle.Fill, Visible = false };
				previewViewport.Controls.Add(_videoPreviewView);

				InitializeWebViewAsync();
			}
			catch (Exception ex)
			{
				Debug.WriteLine("WebView2 control creation error: " + ex.Message);
			}

			panel.Controls.Add(container);
			return panel;
		}

		private Panel BuildRightSettingsPanel()
		{
			var outer = new Panel
			{
				Dock = DockStyle.Fill,
				Padding = new Padding(6, 6, 6, 6),
				BackColor = BgCanvas
			};

			var scrollContainer = new SmoothScrollPanel
			{
				Dock = DockStyle.Fill,
				AutoScroll = true,
				BackColor = CardBg,
				Padding = new Padding(8, 6, 8, 8)
			};

			var flow = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Width = 320
			};
			_rightSettingsFlow = flow;

			// ========================================================
			// 0. 置顶核心控制台: 批量交付流水线 (开始生产 / 停止 / 进度 / 输出目录)
			// 用户特别要求: 这些最核心的操作按钮置顶在最上方，触手可及
			// ========================================================
			var pnlTopExec = new Panel
			{
				Width = 310,
				BackColor = Color.FromArgb(24, 33, 49),
				Padding = new Padding(8, 8, 8, 10),
				Margin = new Padding(0, 0, 0, 10)
			};
			_pnlTopExec = pnlTopExec;

			var topFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Width = 294
			};

			topFlow.Controls.Add(CreateSectionHeader("🚀 批量交付流水线 (一键成片)"));

			topFlow.Controls.Add(CreateLabel("输出保存目录:"));
			var outRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_txtOutputDir = new TextBox { Width = 225, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle };
			_txtOutputDir.TextChanged += (_, _) => SaveSettings();
			outRow.Controls.Add(_txtOutputDir);

			_btnBrowseOutput = CreateButton("浏览...", AccentBlue, Color.White, 70);
			_btnBrowseOutput.Click += (_, _) => BrowseOutputFolder();
			outRow.Controls.Add(_btnBrowseOutput);
			topFlow.Controls.Add(outRow);

			_progressBar = new ProgressBar { Width = 300, Height = 12, Style = ProgressBarStyle.Continuous, Margin = new Padding(0, 8, 0, 4) };
			topFlow.Controls.Add(_progressBar);

			_lblStatusText = new Label { Text = "准备就绪: 调节参数所见即所得，随时可批量出片。", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
			topFlow.Controls.Add(_lblStatusText);

			var actionRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 4) };
			_btnStartBatch = CreateButton("🎬 开始批量生产成品视频", Color.FromArgb(37, 99, 235), Color.White, 210);
			_btnStartBatch.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
			_btnStartBatch.Height = 36;
			_btnStartBatch.Click += async (_, _) => await StartBatchProcessingAsync();
			actionRow.Controls.Add(_btnStartBatch);

			_btnStopBatch = CreateButton("⏹️ 停止", Color.FromArgb(220, 38, 38), Color.White, 85);
			_btnStopBatch.Height = 36;
			_btnStopBatch.Enabled = false;
			_btnStopBatch.Click += (_, _) => StopBatchProcessing();
			actionRow.Controls.Add(_btnStopBatch);
			topFlow.Controls.Add(actionRow);

			var bottomTools = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 2) };
			_btnPreviewSelected = CreateButton("🔍 极速大屏预览选中成品", CardBorder, TextPrimary, 165);
			_btnPreviewSelected.Click += (_, _) => PreviewSelectedVideo();
			bottomTools.Controls.Add(_btnPreviewSelected);

			_btnOpenOutput = CreateButton("📁 打开输出目录", CardBorder, TextPrimary, 130);
			_btnOpenOutput.Click += (_, _) => OpenOutputFolder();
			bottomTools.Controls.Add(_btnOpenOutput);
			topFlow.Controls.Add(bottomTools);

			pnlTopExec.Controls.Add(topFlow);
			void UpdateTopExecHeight()
			{
				topFlow.PerformLayout();
				pnlTopExec.Height = topFlow.PreferredSize.Height + 20;
			}
			topFlow.SizeChanged += (_, _) => UpdateTopExecHeight();
			UpdateTopExecHeight();
			flow.Controls.Add(pnlTopExec);

			_pnlSettingsLockedBanner = new Panel
			{
				Width = 310,
				Height = 30,
				BackColor = Color.FromArgb(120, 53, 15),
				Padding = new Padding(8, 0, 8, 0),
				Margin = new Padding(0, 0, 0, 8),
				Visible = false
			};
			_pnlSettingsLockedBanner.Controls.Add(new Label
			{
				Text = "🔒 合成进行中，参数已锁定（停止或完成后解锁）",
				Dock = DockStyle.Fill,
				ForeColor = Color.FromArgb(254, 243, 199),
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold),
				TextAlign = ContentAlignment.MiddleLeft
			});
			flow.Controls.Add(_pnlSettingsLockedBanner);

			// 1. 语音引擎与高保真音色 (默认展开)
			var voiceFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			voiceFlow.Controls.Add(CreateLabel("TTS 配音服务商引擎:"));
			_cboTtsEngine = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 300,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				FlatStyle = FlatStyle.Flat
			};
			_cboTtsEngine.Items.AddRange(new object[]
			{
				"🌐 微软 Edge-TTS (完全免费 · 纯正葡语神父腔 · 0额度限制)",
				"✨ ElevenLabs 官方 API (超自然情感 · 多Key轮询 · 0额度试听)",
				"🎙 Chatterbox 本地配音（免费 · 离线 · 情绪可调）"
			});
			_cboTtsEngine.SelectedIndexChanged += (_, _) =>
			{
				if (_isLoadingSettings) return;
				int idx = _cboTtsEngine.SelectedIndex;
				_settings.TtsEngine = idx == 2 ? "chatterbox" : (idx == 1 ? "elevenlabs" : "edge_tts");
				UpdateVoiceDropdownItems();
				SaveSettings();
			};
			voiceFlow.Controls.Add(_cboTtsEngine);

			var keyActionRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 4) };
			_btnElevenKeys = CreateButton("🔑 ElevenLabs 密钥管理", AccentBlue, Color.White, 190);
			_btnElevenKeys.Click += (_, _) =>
			{
				using var dlg = new ElevenLabsKeyDialog();
				dlg.ShowDialog(this);
				UpdateKeyButtonText();
			};
			keyActionRow.Controls.Add(_btnElevenKeys);

			_btnFetchCloudVoices = CreateButton("☁️ 同步声音", CardBorder, TextPrimary, 105);
			_btnFetchCloudVoices.Click += async (_, _) => await FetchCloudVoicesAsync();
			keyActionRow.Controls.Add(_btnFetchCloudVoices);
			voiceFlow.Controls.Add(keyActionRow);
			_btnChatterboxSettings = CreateButton("🎙 Chatterbox 设置 / 安装", AccentBlue, Color.White, 300);
			_btnChatterboxSettings.Click += (_, _) =>
			{
				using (var dialog = new ChatterboxSettingsDialog(_settings))
				{
					var result = dialog.ShowDialog(this);
					UpdateVoiceDropdownItems();
					if (result == DialogResult.OK) SaveSettings();
				}
			};
			voiceFlow.Controls.Add(_btnChatterboxSettings);

			voiceFlow.Controls.Add(CreateLabel("音色精选:"));
			_cboDefaultVoice = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 300,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				FlatStyle = FlatStyle.Flat
			};
			_cboDefaultVoice.SelectedIndexChanged += (_, _) =>
			{
				if (_isLoadingSettings) return;
				SaveSettings();
				UpdatePreview();

				if (_cboDefaultVoice.SelectedItem is VoiceOption vo)
				{
					foreach (var it in _items)
					{
						if (it.Status == "等待中" || it.Status == "语音失败" || it.Status.Contains("失败"))
						{
							it.VoiceKey = vo.Key;
						}
					}
					for (int r = 0; r < _grid.Rows.Count; r++)
					{
						if (_grid.Rows[r].Tag is ScriptBatchItem rowItem &&
							(rowItem.Status == "等待中" || rowItem.Status == "语音失败" || rowItem.Status.Contains("失败")))
						{
							_grid.Rows[r].Cells[4].Value = _cboDefaultVoice.Text;
						}
					}
				}
			};
			voiceFlow.Controls.Add(_cboDefaultVoice);

			_lblVoiceHint = new Label
			{
				Text = "💡 提示: ElevenLabs 采用多密钥池智能轮询；试听使用官方云端 CDN 零额度直连播放，绝不消耗任何字符配额！",
				ForeColor = AccentYellow,
				Font = new Font("Microsoft YaHei UI", 7.5f),
				Width = 300,
				Height = 36,
				Margin = new Padding(0, 2, 0, 4)
			};
			voiceFlow.Controls.Add(_lblVoiceHint);

			_pnlCustomVoiceId = new Panel { AutoSize = true, Visible = false, Margin = new Padding(0, 2, 0, 4) };
			_pnlCustomVoiceId.Controls.Add(new Label { Text = "自定义 Voice ID:", ForeColor = AccentYellow, AutoSize = true });
			_txtCustomVoiceId = new TextBox
			{
				Width = 300,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.FixedSingle,
				Location = new Point(0, 18)
			};
			_txtCustomVoiceId.TextChanged += (_, _) => SaveSettings();
			_pnlCustomVoiceId.Controls.Add(_txtCustomVoiceId);
			voiceFlow.Controls.Add(_pnlCustomVoiceId);

			var rateRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			rateRow.Controls.Add(new Label { Text = "语速: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
			_cboRate = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 100,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				FlatStyle = FlatStyle.Flat
			};
			_cboRate.Items.AddRange(new object[] { "正常 (1.0x)", "略快 (1.05x)", "快速 (1.10x)", "沉缓 (0.95x)", "舒缓 (0.90x)", "庄重 (0.85x)", "慢速 (0.80x)" });
			_cboRate.SelectedIndexChanged += (_, _) => SaveSettings();
			rateRow.Controls.Add(_cboRate);

			_btnAudition = CreateButton("🔊 极速试听", AccentBlue, Color.White, 95);
			_btnAudition.Click += async (_, _) => await AuditionVoiceAsync();
			rateRow.Controls.Add(_btnAudition);
			voiceFlow.Controls.Add(rateRow);

			flow.Controls.Add(CreateCollapsibleCard("🎙️ 语音引擎与高保真音色", voiceFlow, true));

			// 2. 字幕视觉模板与预设库 (默认展开)
			var subFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			var btnOpenPreset2 = CreateButton("🎨 字幕预设库（本机 + 云端 1,614+款）", AccentOrange, Color.White, 300);
			btnOpenPreset2.Height = 34;
			btnOpenPreset2.Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
			btnOpenPreset2.Click += (_, _) =>
			{
				using var dlg = new SubtitlePresetDialog(_settings, () =>
				{
					ApplyLoadedSettings();
					UpdatePreview();
				});
				dlg.ShowDialog(this);
			};
			subFlow.Controls.Add(btnOpenPreset2);

			_lblCloudStyleSummary = new Label
			{
				Text = "☁️ 云端：字幕:内置库",
				AutoSize = false,
				Width = 300,
				Height = 20,
				AutoEllipsis = true,
				ForeColor = Color.FromArgb(148, 163, 184),
				Font = new Font("Microsoft YaHei UI", 8.2f),
				Margin = new Padding(2, 4, 0, 6)
			};
			subFlow.Controls.Add(_lblCloudStyleSummary);

			_cboSubtitleStyle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			foreach (var p in SubtitlePresetCatalog.Presets)
			{
				_cboSubtitleStyle.Items.Add($"[{p.Category}] {p.Name}");
			}
			_cboSubtitleStyle.SelectedIndexChanged += (_, _) =>
			{
				if (_isLoadingSettings) return;
				if (_cboSubtitleStyle.SelectedIndex >= 0 && _cboSubtitleStyle.SelectedIndex < SubtitlePresetCatalog.Presets.Count)
				{
					var sel = SubtitlePresetCatalog.Presets[_cboSubtitleStyle.SelectedIndex];
					sel.ApplyToSettings(_settings);
				_isLoadingSettings = true;
				try
				{
					if (_cboSubtitleMode != null) _cboSubtitleMode.SelectedIndex = Math.Min(8, Math.Max(0, sel.DisplayMode));
					if (_numSubtitleSize != null)
						_numSubtitleSize.Value = Math.Max(_numSubtitleSize.Minimum, Math.Min(_numSubtitleSize.Maximum, sel.FontSize));
					if (_chkSubtitleScrollPanel != null)
					{
						_chkSubtitleScrollPanel.Checked = sel.ScrollPanelEnabled;
						_chkSubtitleScrollPanel.Visible = sel.DisplayMode == 4 || sel.DisplayMode == 7;
					}
				}
				finally { _isLoadingSettings = false; }
					_settings.Save();
					UpdatePreview();
				}
			};
			subFlow.Controls.Add(_cboSubtitleStyle);
			var btnSubtitleEditor = CreateButton("✎ 自定义字体 / 颜色 / 描边 / 透明度 / 底板", CardBorder, TextPrimary, 300);
			btnSubtitleEditor.Click += (_, _) =>
			{
				using var editor = new SubtitleStyleEditorDialog(_settings, () =>
				{
					bool loading = _isLoadingSettings;
					_isLoadingSettings = true;
					try
					{
						_numSubtitleSize.Value = Math.Max(_numSubtitleSize.Minimum, Math.Min(_numSubtitleSize.Maximum, _settings.SubtitleFontSize));
						_chkSubtitleUppercase.Checked = _settings.SubtitleUppercase;
						if (_cboSubtitleMode != null && _cboSubtitleMode.Items.Count > 0)
							_cboSubtitleMode.SelectedIndex = Math.Max(0, Math.Min(_cboSubtitleMode.Items.Count - 1, _settings.SubtitleDisplayMode));
						if (_chkSubtitleScrollPanel != null)
						{
							_chkSubtitleScrollPanel.Checked = _settings.SubtitleScrollPanelEnabled;
							_chkSubtitleScrollPanel.Visible = _settings.SubtitleDisplayMode == 4 || _settings.SubtitleDisplayMode == 7;
						}
					}
					finally { _isLoadingSettings = loading; }
					UpdatePreview();
				});
				editor.ShowDialog(this);
				_settings.Save();
				UpdatePreview();
			};
			subFlow.Controls.Add(btnSubtitleEditor);

			var subOptRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 2) };
			subOptRow.Controls.Add(new Label { Text = "字号: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_numSubtitleSize = new NumericUpDown { Minimum = 24, Maximum = 160, Width = 82, BackColor = InputBg, ForeColor = TextPrimary, Value = Math.Max(24, Math.Min(160, _settings.SubtitleFontSize)) };
			_numSubtitleSize.ValueChanged += (_, _) =>
			{
				if (_isLoadingSettings) return;
				_settings.SubtitleFontSize = (int)_numSubtitleSize.Value;
				SaveSettings();
				UpdatePreview();
			};
			subOptRow.Controls.Add(_numSubtitleSize);

			subOptRow.Controls.Add(new Label { Text = "模式: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(6, 4, 2, 0) });
			_cboSubtitleMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			_cboSubtitleMode.Items.AddRange(new object[]
			{
				"0. 句级自然居中",
				"1. 逐词高亮跳动",
				"2. 动感回弹弹出",
				"3. 逐词红底框高亮",
				"4. 随语音逐行上滚",
				"5. 明亮分句·重点词",
				"6. 逐字手写·游标跟读",
				"7. 纱条滚动·金笔流光",
				"8. 三行斜体·红带推进"
			});
			_cboSubtitleMode.SelectedIndexChanged += (_, _) =>
			{
				_settings.SubtitleDisplayMode = _cboSubtitleMode.SelectedIndex;
				if (_chkSubtitleScrollPanel != null) _chkSubtitleScrollPanel.Visible = _settings.SubtitleDisplayMode == 4 || _settings.SubtitleDisplayMode == 7;
				SaveSettings();
				UpdatePreview();
			};
			subOptRow.Controls.Add(_cboSubtitleMode);
			subFlow.Controls.Add(subOptRow);
			_chkSubtitleUppercase = new CheckBox
			{
				Text = "字幕全部大写（仅改变画面文字）",
				Checked = _settings.SubtitleUppercase,
				ForeColor = TextPrimary,
				AutoSize = true,
				Margin = new Padding(0, 3, 0, 4)
			};
			_chkSubtitleUppercase.CheckedChanged += (_, _) =>
			{
				if (_isLoadingSettings) return;
				_settings.SubtitleUppercase = _chkSubtitleUppercase.Checked;
				_settings.Save();
				UpdatePreview();
			};
			subFlow.Controls.Add(_chkSubtitleUppercase);
			_chkSubtitleScrollPanel = new CheckBox
			{
				Text = "上滚字幕显示半透明底板",
				Checked = _settings.SubtitleScrollPanelEnabled,
				ForeColor = TextPrimary,
				AutoSize = true,
				Visible = _settings.SubtitleDisplayMode == 4 || _settings.SubtitleDisplayMode == 7,
				Margin = new Padding(0, 2, 0, 4)
			};
			_chkSubtitleScrollPanel.CheckedChanged += (_, _) => { SaveSettings(); UpdatePreview(); };
			subFlow.Controls.Add(_chkSubtitleScrollPanel);

			flow.Controls.Add(CreateCollapsibleCard("🎨 字幕视觉模板与排版", subFlow, true));
			flow.Controls.Add(CreateCollapsibleCard("🏷️ 独立视频标题 (样式 / 位置 / 时长)", BuildTitleSection(), false));

			// 3. 背景素材池 (智能增剪与对齐) (默认折叠)
			var footageFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			var footageRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_txtFootageFolder = new TextBox { Width = 225, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle };
			_txtFootageFolder.TextChanged += (_, _) => { ScanFootageFolder(); SaveSettings(); UpdatePreview(); };
			footageRow.Controls.Add(_txtFootageFolder);

			var btnBrowseFootage = CreateButton("浏览...", AccentBlue, Color.White, 70);
			btnBrowseFootage.Click += (_, _) => BrowseFootageFolder();
			footageRow.Controls.Add(btnBrowseFootage);
			footageFlow.Controls.Add(footageRow);

			_lblFootageCount = new Label { Text = "素材目录未设置", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
			footageFlow.Controls.Add(_lblFootageCount);

			var stratRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			stratRow.Controls.Add(new Label { Text = "抽取策略: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
			_cboFootageStrategy = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 205, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			_cboFootageStrategy.Items.AddRange(new object[] { "🎲 智能去重随机抽选 (推荐)", "📁 按素材文件名顺序拼接", "🔁 单素材循环（批次不重复）" });
			_cboFootageStrategy.SelectedIndexChanged += (_, _) => SaveSettings();
			stratRow.Controls.Add(_cboFootageStrategy);
			footageFlow.Controls.Add(stratRow);

			var ratioRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			ratioRow.Controls.Add(new Label { Text = "画布比例: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
			_cboCanvasRatio = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 205, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			_cboCanvasRatio.Items.AddRange(new object[] { "📱 9:16 竖屏 (1080x1920) TikTok/Reels", "🖥️ 16:9 横屏 (1920x1080) YouTube" });
			_cboCanvasRatio.SelectedIndexChanged += (_, _) => { SaveSettings(); UpdatePreview(); };
			ratioRow.Controls.Add(_cboCanvasRatio);
			footageFlow.Controls.Add(ratioRow);

			flow.Controls.Add(CreateCollapsibleCard("🎬 背景素材池 (智能增剪与对齐)", footageFlow, false));

			// 4. 背景音乐 (BGM 自动闪避人声) (默认折叠)
			var bgmFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			_chkBgmEnabled = new CheckBox
			{
				Text = "启用背景音乐",
				ForeColor = AccentGreen,
				AutoSize = true,
				Checked = _settings.BgmEnabled,
				Margin = new Padding(0, 2, 0, 4)
			};
			_chkBgmEnabled.CheckedChanged += (_, _) => SaveSettings();
			bgmFlow.Controls.Add(_chkBgmEnabled);

			var bgmRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_txtBgmPath = new TextBox { Width = 195, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle };
			_txtBgmPath.TextChanged += (_, _) => SaveSettings();
			bgmRow.Controls.Add(_txtBgmPath);

			var btnBrowseBgm = CreateButton("选择文件夹...", CardBorder, TextPrimary, 100);
			btnBrowseBgm.Click += (_, _) => BrowseBgmFolder();
			bgmRow.Controls.Add(btnBrowseBgm);
			bgmFlow.Controls.Add(bgmRow);

			var bgmVolRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			bgmVolRow.Controls.Add(new Label { Text = "BGM音量: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 6, 2, 0) });
			_trkBgmVol = new TrackBar { Minimum = 5, Maximum = 40, Value = 12, TickFrequency = 5, Width = 130, Height = 28 };
			_lblBgmVol = new Label { Text = "12%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(2, 6, 0, 0) };
			WireLiveTrackBar(_trkBgmVol, val => { _lblBgmVol.Text = $"{val}%"; }, () => SaveSettings());
			bgmVolRow.Controls.Add(_trkBgmVol);
			bgmVolRow.Controls.Add(_lblBgmVol);
			bgmFlow.Controls.Add(bgmVolRow);

			flow.Controls.Add(CreateCollapsibleCard("🎵 背景音乐 (BGM 自动闪避人声)", bgmFlow, false));

			// 5. 视频水印 (防搬运 / 署名) (默认折叠)
			var wmFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			_chkWatermarkEnabled = new CheckBox
			{
				Text = "开启成片水印叠加 (调试时中间屏幕全时显示)",
				ForeColor = AccentGreen,
				Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
				AutoSize = true,
				Checked = _settings.WatermarkEnabled,
				Margin = new Padding(0, 2, 0, 4)
			};
			_chkWatermarkEnabled.CheckedChanged += (_, _) =>
			{
				_settings.WatermarkEnabled = _chkWatermarkEnabled.Checked;
				_settings.Save();
				UpdatePreview();
			};
			wmFlow.Controls.Add(_chkWatermarkEnabled);

			var wmTypeRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			wmTypeRow.Controls.Add(new Label { Text = "类型: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
			_cboWatermarkType = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 230,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				FlatStyle = FlatStyle.Flat
			};
			_cboWatermarkType.Items.AddRange(new object[]
			{
				"🔤 文字水印 (如 Voice: ElevenLabs)",
				"🖼️ 图片水印 (LOGO / 图章)"
			});
			_cboWatermarkType.SelectedIndexChanged += (_, _) =>
			{
				_settings.WatermarkType = _cboWatermarkType.SelectedIndex;
				_pnlTextWatermark.Visible = _settings.WatermarkType == 0;
				_pnlImageWatermark.Visible = _settings.WatermarkType == 1;
				_settings.Save();
				UpdatePreview();
			};
			wmTypeRow.Controls.Add(_cboWatermarkType);
			wmFlow.Controls.Add(wmTypeRow);

			// 文字水印控制面板
			_pnlTextWatermark = new Panel { AutoSize = true, Width = 300, Margin = new Padding(0, 4, 0, 4) };
			var textWmFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };

			var txtWmRow1 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(0, 0, 0, 2) };
			txtWmRow1.Controls.Add(new Label { Text = "水印文字 (支持回车换行 / 超长自动折行):", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 2, 0, 2) });
			_txtWatermarkText = new TextBox
			{
				Width = 285,
				Height = 52,
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				AcceptsReturn = true,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.FixedSingle,
				Text = _settings.WatermarkText
			};
			_txtWatermarkText.TextChanged += (_, _) =>
			{
				_settings.WatermarkText = _txtWatermarkText.Text;
				_chkWatermarkEnabled.Checked = true;
				_settings.Save();
				UpdatePreview();
			};
			txtWmRow1.Controls.Add(_txtWatermarkText);
			textWmFlow.Controls.Add(txtWmRow1);

			var txtWmRow2 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 0) };
			txtWmRow2.Controls.Add(new Label { Text = "字号: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_cboWatermarkFontSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 115, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			_cboWatermarkFontSize.Items.AddRange(new object[] { "22 px (极简小标)", "28 px (标准标配)", "36 px (清晰中号)", "46 px (显眼大号)", "60 px (主视觉标)" });
			_cboWatermarkFontSize.SelectedIndexChanged += (_, _) =>
			{
				_settings.WatermarkFontSize = _cboWatermarkFontSize.SelectedIndex switch
				{
					0 => 22,
					2 => 36,
					3 => 46,
					4 => 60,
					_ => 28
				};
				_chkWatermarkEnabled.Checked = true;
				_settings.Save();
				UpdatePreview();
			};
			txtWmRow2.Controls.Add(_cboWatermarkFontSize);

			txtWmRow2.Controls.Add(new Label { Text = " 颜色: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(6, 4, 2, 0) });
			_btnWatermarkColor = CreateButton("■ 纯白", CardBorder, Color.White, 75);
			_btnWatermarkColor.Click += (_, _) =>
			{
				using var cd = new ColorDialog();
				if (cd.ShowDialog(this) == DialogResult.OK)
				{
					_settings.WatermarkTextColorHex = $"#{cd.Color.R:X2}{cd.Color.G:X2}{cd.Color.B:X2}";
					_btnWatermarkColor.ForeColor = cd.Color;
					_chkWatermarkEnabled.Checked = true;
					_settings.Save();
					UpdatePreview();
				}
			};
			txtWmRow2.Controls.Add(_btnWatermarkColor);
			textWmFlow.Controls.Add(txtWmRow2);

			var txtWmRow3 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 0) };
			txtWmRow3.Controls.Add(new Label { Text = "透明度: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_trkWatermarkOpacity = new TrackBar { Minimum = 20, Maximum = 100, Value = Math.Max(20, Math.Min(100, _settings.WatermarkTextOpacity)), Width = 150, Height = 28, TickFrequency = 10 };
			_lblWatermarkOpacity = new Label { Text = $"{_trkWatermarkOpacity.Value}%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(2, 4, 0, 0) };
			WireLiveTrackBar(_trkWatermarkOpacity, val =>
			{
				_settings.WatermarkTextOpacity = val;
				_lblWatermarkOpacity.Text = $"{val}%";
				_chkWatermarkEnabled.Checked = true;
			});
			txtWmRow3.Controls.Add(_trkWatermarkOpacity);
			txtWmRow3.Controls.Add(_lblWatermarkOpacity);
			textWmFlow.Controls.Add(txtWmRow3);

			_pnlTextWatermark.Controls.Add(textWmFlow);
			wmFlow.Controls.Add(_pnlTextWatermark);

			// 图片水印控制面板
			_pnlImageWatermark = new Panel { AutoSize = true, Width = 300, Visible = false, Margin = new Padding(0, 4, 0, 4) };
			var imgWmFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };

			var imgWmRow1 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_txtWatermarkImgPath = new TextBox { Width = 205, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle, Text = _settings.WatermarkImagePath };
			_txtWatermarkImgPath.TextChanged += (_, _) => { _settings.WatermarkImagePath = _txtWatermarkImgPath.Text; _chkWatermarkEnabled.Checked = true; _settings.Save(); UpdatePreview(); };
			imgWmRow1.Controls.Add(_txtWatermarkImgPath);
			var btnBrowseWmImg = CreateButton("浏览...", AccentBlue, Color.White, 70);
			btnBrowseWmImg.Click += (_, _) =>
			{
				using var ofd = new OpenFileDialog { Title = "选择水印图片", Filter = "图片文件 (*.png;*.jpg;*.webp)|*.png;*.jpg;*.webp|所有文件 (*.*)|*.*" };
				if (ofd.ShowDialog(this) == DialogResult.OK)
				{
					_txtWatermarkImgPath.Text = ofd.FileName;
				}
			};
			imgWmRow1.Controls.Add(btnBrowseWmImg);
			imgWmFlow.Controls.Add(imgWmRow1);

			var imgWmRow2 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 0) };
			imgWmRow2.Controls.Add(new Label { Text = "尺寸比例: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_trkWatermarkScale = new TrackBar { Minimum = 5, Maximum = 45, Value = Math.Max(5, Math.Min(45, _settings.WatermarkImageScalePercent)), Width = 140, Height = 28, TickFrequency = 5 };
			_lblWatermarkScale = new Label { Text = $"{_trkWatermarkScale.Value}%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(2, 4, 0, 0) };
			WireLiveTrackBar(_trkWatermarkScale, val =>
			{
				_settings.WatermarkImageScalePercent = val;
				_lblWatermarkScale.Text = $"{val}%";
				_chkWatermarkEnabled.Checked = true;
			});
			imgWmRow2.Controls.Add(_trkWatermarkScale);
			imgWmRow2.Controls.Add(_lblWatermarkScale);
			imgWmFlow.Controls.Add(imgWmRow2);

			var imgWmRow3 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 0) };
			imgWmRow3.Controls.Add(new Label { Text = "图片透明: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_trkWatermarkImgOpacity = new TrackBar { Minimum = 10, Maximum = 100, Value = Math.Max(10, Math.Min(100, _settings.WatermarkImageOpacity)), Width = 140, Height = 28, TickFrequency = 10 };
			_lblWatermarkImgOpacity = new Label { Text = $"{_trkWatermarkImgOpacity.Value}%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(2, 4, 0, 0) };
			WireLiveTrackBar(_trkWatermarkImgOpacity, val =>
			{
				_settings.WatermarkImageOpacity = val;
				_lblWatermarkImgOpacity.Text = $"{val}%";
				_chkWatermarkEnabled.Checked = true;
			});
			imgWmRow3.Controls.Add(_trkWatermarkImgOpacity);
			imgWmRow3.Controls.Add(_lblWatermarkImgOpacity);
			imgWmFlow.Controls.Add(imgWmRow3);

			_pnlImageWatermark.Controls.Add(imgWmFlow);
			wmFlow.Controls.Add(_pnlImageWatermark);

			// 水印位置预设与自由绝对模式
			var wmPosRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 4) };
			wmPosRow.Controls.Add(new Label { Text = "基准方位: ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_cboWatermarkPos = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 205,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				FlatStyle = FlatStyle.Flat
			};
			_cboWatermarkPos.Items.AddRange(new object[]
			{
				"↘️ 右下角 (默认标配)",
				"↗️ 右上角",
				"↙️ 左下角",
				"↖️ 左上角",
				"⬇️ 底部居中",
				"⬆️ 顶部居中",
				"🎯 自由绝对 XY 坐标"
			});
			_cboWatermarkPos.SelectedIndexChanged += (_, _) =>
			{
				_settings.WatermarkPosition = _cboWatermarkPos.SelectedIndex;
				_chkWatermarkEnabled.Checked = true;
				_settings.Save();
				UpdatePreview();
			};
			wmPosRow.Controls.Add(_cboWatermarkPos);
			wmFlow.Controls.Add(wmPosRow);

			// 水印 X 轴调节
			_lblWatermarkX = new Label
			{
				Text = $"↔️ 水印 X 轴偏移/坐标: {_settings.WatermarkOffsetX} px",
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
				AutoSize = true,
				Margin = new Padding(0, 4, 0, 0)
			};
			wmFlow.Controls.Add(_lblWatermarkX);

			_trkWatermarkX = new TrackBar
			{
				Minimum = 0,
				Maximum = 1000,
				Value = Math.Max(0, Math.Min(1000, _settings.WatermarkOffsetX)),
				Width = 300,
				Height = 28,
				TickFrequency = 50
			};
			WireLiveTrackBar(_trkWatermarkX, val =>
			{
				_settings.WatermarkOffsetX = val;
				_lblWatermarkX.Text = $"↔️ 水印 X 轴偏移/坐标: {val} px";
				_chkWatermarkEnabled.Checked = true;
			});
			wmFlow.Controls.Add(_trkWatermarkX);

			// 水印 Y 轴调节
			_lblWatermarkY = new Label
			{
				Text = $"↕️ 水印 Y 轴偏移/坐标: {_settings.WatermarkOffsetY} px",
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
				AutoSize = true,
				Margin = new Padding(0, 2, 0, 0)
			};
			wmFlow.Controls.Add(_lblWatermarkY);

			_trkWatermarkY = new TrackBar
			{
				Minimum = 0,
				Maximum = 1800,
				Value = Math.Max(0, Math.Min(1800, _settings.WatermarkOffsetY)),
				Width = 300,
				Height = 28,
				TickFrequency = 100
			};
			WireLiveTrackBar(_trkWatermarkY, val =>
			{
				_settings.WatermarkOffsetY = val;
				_lblWatermarkY.Text = $"↕️ 水印 Y 轴偏移/坐标: {val} px";
				_chkWatermarkEnabled.Checked = true;
			});
			wmFlow.Controls.Add(_trkWatermarkY);

			flow.Controls.Add(CreateCollapsibleCard("🏷️ 视频水印 (防搬运 / 署名)", wmFlow, false));

			// 5.5 云端特效实时微调（紧邻 GIF 贴纸，选完云端特效直接在此边看 9:16 预览边拖滑杆调位置/大小/透明度）
			_cloudFxInspector = new CloudStyle.CloudFxInspectorControl(
				() => _settings,
				() => { RefreshCloudStyleSummary(); UpdatePreview(); },
				() => SaveSettings(),
				() =>
				{
					using var dlg = new SubtitlePresetDialog(_settings, () =>
					{
						ApplyLoadedSettings();
						UpdatePreview();
					}, null, openCloudTab: true);
					dlg.ShowDialog(this);
				});
			bool expandCloudFx = _settings?.CloudStyle != null && _settings.CloudStyle.HasAnyCloudEffect;
			flow.Controls.Add(CreateCollapsibleCard("✨ 云端特效微调 (动画元素 · 粒子 · 边框 · 蒙版)", _cloudFxInspector, expandCloudFx));

			// 6. GIF 动图贴纸 (默认折叠)
			flow.Controls.Add(CreateCollapsibleCard("👾 GIF 动图贴纸 (支持多贴纸 · 旋转 · 缩放)", BuildGifStickerSection(), false));

			// 7. 团队人员与命名规范 (默认折叠)
			var teamFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 310 };
			var prodRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			prodRow.Controls.Add(new Label { Text = "制作人 / 团队标识: ", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
			_txtProducerName = new TextBox
			{
				Width = 160,
				BackColor = InputBg,
				ForeColor = Color.White,
				BorderStyle = BorderStyle.FixedSingle,
				Text = _settings.ProducerName
			};
			_txtProducerName.TextChanged += (_, _) =>
			{
				_settings.ProducerName = _txtProducerName.Text.Trim();
				_settings.Save();
				UpdateFileNamePreview();
			};
			prodRow.Controls.Add(_txtProducerName);
			teamFlow.Controls.Add(prodRow);

			_chkNamingRule = new CheckBox
			{
				Text = "启用标准命名: ZB-制作人-代码-中文第一句-日期-FF-PT-",
				ForeColor = TextMuted,
				AutoSize = true,
				Checked = _settings.NamingRuleEnabled,
				Margin = new Padding(0, 4, 0, 4)
			};
			_chkNamingRule.CheckedChanged += (_, _) =>
			{
				_settings.NamingRuleEnabled = _chkNamingRule.Checked;
				_settings.Save();
				UpdateFileNamePreview();
			};
			teamFlow.Controls.Add(_chkNamingRule);

			flow.Controls.Add(CreateCollapsibleCard("👤 团队人员与命名规范", teamFlow, false));

			scrollContainer.Controls.Add(flow);
			outer.Controls.Add(scrollContainer);

			// 随右栏拖拽调整卡片和输入区。只在有效宽度真正变化时更新。
			var designWidths = new Dictionary<Control, int>();
			void Collect(Control parent)
			{
				foreach (Control control in parent.Controls)
				{
					if (control is Panel && control.Parent == flow)
					{
						// 卡片容器由 flow 统一设置宽度。
					}
					else if (control.Dock == DockStyle.None && control.Width >= 160 && !designWidths.ContainsKey(control))
					{
						designWidths[control] = Math.Min(control.Width, 330);
					}
					Collect(control);
				}
			}
			Collect(flow);

			bool isScaling = false;
			int lastScaledWidth = -1;
			void ScaleRightContent()
			{
				if (isScaling) return;
				int available = scrollContainer.ClientSize.Width - scrollContainer.Padding.Horizontal - 6;
				if (available < 120 || available == lastScaledWidth) return;
				lastScaledWidth = available;
				isScaling = true;
				try
				{
					float ratio = Math.Max(0.75f, available / 310f);
					flow.SuspendLayout();
					flow.Width = available;
					pnlTopExec.Width = available;
					topFlow.Width = Math.Max(available - 16, 280);
					foreach (Control card in flow.Controls)
						if (card.Width != available) card.Width = available;
					foreach (var entry in designWidths)
					{
						if (entry.Key.IsDisposed) continue;
						int target = (int)Math.Round(entry.Value * ratio);
						if (entry.Key.Width != target) entry.Key.Width = target;
					}
				}
				finally
				{
					flow.ResumeLayout(true);
					isScaling = false;
				}
			}
			scrollContainer.Resize += (_, _) => ScaleRightContent();
			scrollContainer.HandleCreated += (_, _) => ScaleRightContent();

			return outer;
		}

		/// <summary>
		/// 支持拖拽滚动条时内容实时跟随滚动的面板。
		/// 默认 Panel(AutoScroll) 在拖动滑块时只有松开鼠标才刷新内容，这里拦截 SB_THUMBTRACK 实时滚动。
		/// </summary>
		private sealed class SmoothScrollPanel : Panel
		{
			private const int WM_VSCROLL = 0x0115;
			private const int SB_THUMBTRACK = 5;
			private const int SB_THUMBPOSITION = 4;
			private const int SB_VERT = 1;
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

			protected override void WndProc(ref Message m)
			{
				if (m.Msg == WM_VSCROLL)
				{
					int code = (int)m.WParam & 0xFFFF;
					if (code == SB_THUMBTRACK || code == SB_THUMBPOSITION)
					{
						var si = new SCROLLINFO
						{
							cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(SCROLLINFO)),
							fMask = SIF_TRACKPOS
						};
						if (GetScrollInfo(Handle, SB_VERT, ref si))
						{
							int pos = Math.Max(VerticalScroll.Minimum, Math.Min(VerticalScroll.Maximum, si.nTrackPos));
							AutoScrollPosition = new Point(-AutoScrollPosition.X, pos);
							Invalidate();
							return;
						}
					}
				}
				base.WndProc(ref m);
			}

			// 鼠标滚轮滚动更顺滑、更快
			protected override void OnMouseWheel(MouseEventArgs e)
			{
				base.OnMouseWheel(e);
				Invalidate();
			}
		}

		private void UpdateVoiceDropdownItems()
		{
			bool wasLoading = _isLoadingSettings;
			_isLoadingSettings = true;
			try
			{
			_cboDefaultVoice.Items.Clear();
			int engineIdx = _cboTtsEngine.SelectedIndex;
			bool isEleven = engineIdx == 1;
			bool isChatterbox = engineIdx == 2;

			_btnElevenKeys.Visible = isEleven;
			_btnFetchCloudVoices.Visible = isEleven;
			_btnChatterboxSettings.Visible = isChatterbox;
			_lblVoiceHint.Visible = isEleven || isChatterbox;
			if (isChatterbox)
			{
				_lblVoiceHint.Text = ChatterboxEngine.IsInstalled
					? "本地模型已就绪。首次加载较慢；试听、预览、批量均使用同一套声音参数。"
					: "首次使用请点击【Chatterbox 设置 / 安装】下载本地模型。";
				foreach (var voice in ChatterboxEngine.AvailableVoices) _cboDefaultVoice.Items.Add(voice);
				_cboDefaultVoice.SelectedItem = ChatterboxEngine.AvailableVoices.FirstOrDefault(v => v.Key == "chatterbox:" + _settings.ChatterboxLanguage)
					?? ChatterboxEngine.AvailableVoices[0];
			}
			else if (isEleven)
			{
				_lblVoiceHint.Text = "💡 ElevenLabs 采用多密钥池智能轮询；试听使用官方云端 CDN 零额度直连播放，绝不消耗任何字符配额！";

				if (_settings.ClonedVoices != null && _settings.ClonedVoices.Count > 0)
				{
					foreach (var cv in _settings.ClonedVoices.Where(v => v.EngineType != "local_xtts"))
					{
						_cboDefaultVoice.Items.Add(new VoiceOption(cv.VoiceId, $"⭐ [克隆专属] {cv.Name}", "Cloned"));
					}
				}

				foreach (var v in ElevenLabsEngine.DefaultElevenVoices)
				{
					_cboDefaultVoice.Items.Add(v);
				}

				VoiceOption match = null;
				if (_settings.ClonedVoices != null)
				{
					var cvMatch = _settings.ClonedVoices.FirstOrDefault(v => v.VoiceId == _settings.ElevenLabsVoice);
					if (cvMatch != null)
					{
						match = _cboDefaultVoice.Items.OfType<VoiceOption>().FirstOrDefault(vo => vo.Key == cvMatch.VoiceId);
					}
				}
				if (match == null)
				{
					match = ElevenLabsEngine.DefaultElevenVoices.FirstOrDefault(v => v.Key == _settings.ElevenLabsVoice);
				}

				if (match != null) _cboDefaultVoice.SelectedItem = match;
				else if (_cboDefaultVoice.Items.Count > 0) _cboDefaultVoice.SelectedIndex = 0;
			}
			else
			{
				foreach (var v in ScriptBatchTtsEngine.AvailableVoices)
				{
					_cboDefaultVoice.Items.Add(v);
				}

				var match = ScriptBatchTtsEngine.AvailableVoices.FirstOrDefault(v => v.Key == _settings.DefaultVoice);
				if (match != null) _cboDefaultVoice.SelectedItem = match;
				else if (_cboDefaultVoice.Items.Count > 0) _cboDefaultVoice.SelectedIndex = 0;
			}

			CheckCustomVoicePanelVisibility();
			}
			finally { _isLoadingSettings = wasLoading; }
		}

		private void CheckCustomVoicePanelVisibility()
		{
			if (_cboDefaultVoice.SelectedItem is VoiceOption vo)
			{
				_pnlCustomVoiceId.Visible = vo.Key == "CustomVoice";
			}
			else
			{
				_pnlCustomVoiceId.Visible = false;
			}
		}

		private void UpdateKeyButtonText()
		{
			var pool = ElevenLabsKeyPool.Instance;
			int total = pool.Keys.Count;
			int usable = pool.Keys.Count(k => k.IsUsable);
			long remain = pool.Keys.Where(k => k.IsUsable).Sum(k => (long)k.RemainingCharacters);

			if (usable > 0)
			{
				_btnElevenKeys.Text = $"🔑 ElevenLabs 密钥 ({usable}个有效/{remain / 1000:0.0}k字)";
			}
			else if (total > 0)
			{
				_btnElevenKeys.Text = $"🔑 ElevenLabs 密钥 ({total}个密钥待检测)";
			}
			else
			{
				_btnElevenKeys.Text = "🔑 ElevenLabs 密钥 (点击添加)";
			}
		}

		private async Task FetchCloudVoicesAsync()
		{
			var pool = ElevenLabsKeyPool.Instance;
			var key = pool.GetNextUsableKey();
			if (key == null || string.IsNullOrWhiteSpace(key.ApiKey))
			{
				MessageBox.Show("请先在【🔑 ElevenLabs 密钥管理】中添加至少一个可用的 API 密钥！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			_btnFetchCloudVoices.Enabled = false;
			_btnFetchCloudVoices.Text = "同步中...";

			try
			{
				var cloudVoices = await ElevenLabsEngine.FetchAccountVoicesAsync(key.ApiKey);
				if (cloudVoices.Count > 0)
				{
					_cboDefaultVoice.Items.Clear();
					foreach (var cv in cloudVoices)
					{
						_cboDefaultVoice.Items.Add(cv);
					}
					foreach (var dv in ElevenLabsEngine.DefaultElevenVoices)
					{
						_cboDefaultVoice.Items.Add(dv);
					}

					_cboDefaultVoice.SelectedIndex = 0;
					MessageBox.Show($"成功从您的 ElevenLabs 账号拉取 {cloudVoices.Count} 个专属克隆/云端声音！", "同步成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
				}
				else
				{
					MessageBox.Show("未能拉取到声音列表，请检查网络或密钥权限。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
				}
			}
			catch (Exception ex)
			{
				MessageBox.Show($"拉取失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			finally
			{
				_btnFetchCloudVoices.Text = "☁️ 同步声音";
				_btnFetchCloudVoices.Enabled = true;
			}
		}

		private void RefreshCloudStyleSummary()
		{
			if (_lblCloudStyleSummary == null) return;
			var cfg = _settings?.CloudStyle ?? new CloudStyle.CloudStyleConfig();
			_lblCloudStyleSummary.Text = "☁️ 云端：" + cfg.BuildSummaryText();
			_lblCloudStyleSummary.ForeColor = cfg.HasAnyCloudEffect
				? Color.FromArgb(52, 211, 153)
				: Color.FromArgb(148, 163, 184);
			_cloudFxInspector?.RefreshFromSettings();
		}

		private void ApplyLoadedSettings()
		{
			_isLoadingSettings = true;
			try
			{
				_cboTtsEngine.SelectedIndex = _settings.TtsEngine == "chatterbox" ? 2 : (string.Equals(_settings.TtsEngine, "elevenlabs", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
				UpdateVoiceDropdownItems();

				_txtProducerName.Text = string.IsNullOrWhiteSpace(_settings.ProducerName) ? "陆恒" : _settings.ProducerName;
				_chkNamingRule.Checked = _settings.NamingRuleEnabled;
				RefreshCloudStyleSummary();

				_cboRate.SelectedIndex = _settings.SpeechRate switch
				{
					"+5%" => 1,
					"+10%" => 2,
					"-5%" => 3,
					"-10%" => 4,
					"-15%" => 5,
					"-20%" => 6,
					_ => 0
				};

				_cboCanvasRatio.SelectedIndex = (_settings.CanvasWidth == 1920 && _settings.CanvasHeight == 1080) ? 1 : 0;
				_cboFootageStrategy.SelectedIndex = Math.Min(2, Math.Max(0, _settings.FootageStrategy));

				_txtFootageFolder.Text = _settings.FootageFolderPath ?? "";
				_chkBgmEnabled.Checked = _settings.BgmEnabled;
				_txtBgmPath.Text = _settings.BgmPath ?? "";
				_trkBgmVol.Value = Math.Max(5, Math.Min(40, _settings.BgmVolumePercent));
				_lblBgmVol.Text = $"{_trkBgmVol.Value}%";

				// 字幕预设索引匹配
				int matchedStyleIdx = SubtitlePresetCatalog.Presets.FindIndex(p => string.Equals(p.Id, _settings.SubtitleStyleId, StringComparison.OrdinalIgnoreCase));
				if (matchedStyleIdx >= 0 && matchedStyleIdx < _cboSubtitleStyle.Items.Count)
				{
					_cboSubtitleStyle.SelectedIndex = matchedStyleIdx;
				}
				else
				{
					_cboSubtitleStyle.SelectedIndex = 0;
				}

				_numSubtitleSize.Value = Math.Max(_numSubtitleSize.Minimum, Math.Min(_numSubtitleSize.Maximum, _settings.SubtitleFontSize));
				_cboSubtitleMode.SelectedIndex = Math.Min(8, Math.Max(0, _settings.SubtitleDisplayMode));
				_chkSubtitleUppercase.Checked = _settings.SubtitleUppercase;
				_cboPreviewDuration.SelectedIndex = _settings.PreviewDurationSeconds == 8 ? 1 : _settings.PreviewDurationSeconds == 10 ? 2 : _settings.PreviewDurationSeconds == 0 ? 3 : 0;
				_chkSubtitleScrollPanel.Checked = _settings.SubtitleScrollPanelEnabled;
				_chkSubtitleScrollPanel.Visible = _settings.SubtitleDisplayMode == 4 || _settings.SubtitleDisplayMode == 7;
				_trkSubtitlePos.Value = Math.Max(15, Math.Min(88, _settings.SubtitleVerticalPercent));
				_trkSubtitleX.Value = Math.Max(-350, Math.Min(350, _settings.SubtitleOffsetX));

				// 水印设置回填
				_chkWatermarkEnabled.Checked = _settings.WatermarkEnabled;
				_cboWatermarkType.SelectedIndex = Math.Min(1, Math.Max(0, _settings.WatermarkType));
				_pnlTextWatermark.Visible = _settings.WatermarkType == 0;
				_pnlImageWatermark.Visible = _settings.WatermarkType == 1;

				_txtWatermarkText.Text = string.IsNullOrWhiteSpace(_settings.WatermarkText) ? "Voice: ElevenLabs" : _settings.WatermarkText;
				_cboWatermarkFontSize.SelectedIndex = _settings.WatermarkFontSize switch
				{
					22 => 0,
					36 => 2,
					46 => 3,
					60 => 4,
					_ => 1
				};
				_trkWatermarkOpacity.Value = Math.Max(20, Math.Min(100, _settings.WatermarkTextOpacity));
				_lblWatermarkOpacity.Text = $"{_trkWatermarkOpacity.Value}%";

				_txtWatermarkImgPath.Text = _settings.WatermarkImagePath ?? "";
				_trkWatermarkScale.Value = Math.Max(5, Math.Min(45, _settings.WatermarkImageScalePercent));
				_lblWatermarkScale.Text = $"{_trkWatermarkScale.Value}%";
				_trkWatermarkImgOpacity.Value = Math.Max(10, Math.Min(100, _settings.WatermarkImageOpacity));
				_lblWatermarkImgOpacity.Text = $"{_trkWatermarkImgOpacity.Value}%";

				_cboWatermarkPos.SelectedIndex = Math.Min(6, Math.Max(0, _settings.WatermarkPosition));
				_trkWatermarkX.Value = Math.Max(0, Math.Min(1000, _settings.WatermarkOffsetX));
				_lblWatermarkX.Text = $"↔️ 水印 X 轴偏移/坐标: {_trkWatermarkX.Value} px";
				_trkWatermarkY.Value = Math.Max(0, Math.Min(1800, _settings.WatermarkOffsetY));
				_lblWatermarkY.Text = $"↕️ 水印 Y 轴偏移/坐标: {_trkWatermarkY.Value} px";

				if (string.IsNullOrWhiteSpace(_settings.OutputFolderPath))
				{
					_settings.OutputFolderPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "批量视频成品");
				}
				_txtOutputDir.Text = _settings.OutputFolderPath;
			}
			finally
			{
				_isLoadingSettings = false;
			}
		}

		private void SaveSettings()
		{
			if (_isLoadingSettings) return;

			int engineIdx = _cboTtsEngine.SelectedIndex;
			_settings.TtsEngine = engineIdx == 2 ? "chatterbox" : (engineIdx == 1 ? "elevenlabs" : "edge_tts");

			if (_cboDefaultVoice.SelectedItem is VoiceOption vo)
			{
				if (engineIdx == 2) _settings.ChatterboxLanguage = vo.Language;
				else if (engineIdx == 1) _settings.ElevenLabsVoice = vo.Key;
				else _settings.DefaultVoice = vo.Key;
			}
			_settings.ElevenLabsCustomVoiceId = _txtCustomVoiceId.Text.Trim();
			CheckCustomVoicePanelVisibility();

			_settings.SpeechRate = _cboRate.SelectedIndex switch
			{
				1 => "+5%",
				2 => "+10%",
				3 => "-5%",
				4 => "-10%",
				5 => "-15%",
				6 => "-20%",
				_ => "+0%"
			};

			if (_cboCanvasRatio.SelectedIndex == 1)
			{
				_settings.CanvasWidth = 1920;
				_settings.CanvasHeight = 1080;
			}
			else
			{
				_settings.CanvasWidth = 1080;
				_settings.CanvasHeight = 1920;
			}

			_settings.ProducerName = _txtProducerName.Text.Trim();
			_settings.NamingRuleEnabled = _chkNamingRule.Checked;

			_settings.FootageStrategy = _cboFootageStrategy.SelectedIndex;
			_settings.FootageFolderPath = _txtFootageFolder.Text.Trim();
			_settings.BgmEnabled = _chkBgmEnabled.Checked;
			_settings.BgmPath = _txtBgmPath.Text.Trim();
			_settings.BgmVolumePercent = _trkBgmVol.Value;

			// 保存当前字幕预设
			if (_cboSubtitleStyle.SelectedIndex >= 0 && _cboSubtitleStyle.SelectedIndex < SubtitlePresetCatalog.Presets.Count)
			{
				var p = SubtitlePresetCatalog.Presets[_cboSubtitleStyle.SelectedIndex];
				_settings.SubtitleStyleId = p.Id;
			}

			// 字号由数值控件或样式编辑器实时更新，保存其他参数时不覆盖。
			_settings.SubtitleDisplayMode = _cboSubtitleMode.SelectedIndex;
			_settings.PreviewDurationSeconds = _cboPreviewDuration.SelectedIndex == 1 ? 8 : _cboPreviewDuration.SelectedIndex == 2 ? 10 : _cboPreviewDuration.SelectedIndex == 3 ? 0 : 5;
			_settings.SubtitleScrollPanelEnabled = _chkSubtitleScrollPanel.Checked;
			_settings.SubtitleVerticalPercent = _trkSubtitlePos.Value;
			_settings.SubtitleOffsetX = _trkSubtitleX.Value;

			// 水印保存
			_settings.WatermarkEnabled = _chkWatermarkEnabled.Checked;
			_settings.WatermarkType = _cboWatermarkType.SelectedIndex;
			_settings.WatermarkText = _txtWatermarkText.Text;
			_settings.WatermarkFontSize = _cboWatermarkFontSize.SelectedIndex switch
			{
				0 => 22,
				2 => 36,
				3 => 46,
				4 => 60,
				_ => 28
			};
			_settings.WatermarkTextOpacity = _trkWatermarkOpacity.Value;
			_settings.WatermarkImagePath = _txtWatermarkImgPath.Text.Trim();
			_settings.WatermarkImageScalePercent = _trkWatermarkScale.Value;
			_settings.WatermarkImageOpacity = _trkWatermarkImgOpacity.Value;
			_settings.WatermarkPosition = _cboWatermarkPos.SelectedIndex;
			_settings.WatermarkOffsetX = _trkWatermarkX.Value;
			_settings.WatermarkOffsetY = _trkWatermarkY.Value;

			_settings.OutputFolderPath = _txtOutputDir.Text.Trim();
			_settings.Save();
		}

		private void UpdateFileNamePreview()
		{
			if (_lblFileNamePreview == null) return;

			string producer = string.IsNullOrWhiteSpace(_txtProducerName.Text) ? "陆恒" : _txtProducerName.Text.Trim();
			ScriptBatchItem targetItem = null;

			if (_grid != null && _grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is ScriptBatchItem item)
			{
				targetItem = item;
			}
			else if (_items.Count > 0)
			{
				targetItem = _items[0];
			}

			if (targetItem != null)
			{
				string fileName = targetItem.GenerateStandardFileName(producer) + ".mp4";
				_lblFileNamePreview.Text = $"📌 导出命名预览: {fileName}";
			}
			else
			{
				var dummy = new ScriptBatchItem
				{
					Id = 1,
					ScriptCode = "43u0cm",
					ChineseTitle = "主耶稣即将再来。这 3 个警示直接关系到你灵魂的归宿1。"
				};
				string demo = dummy.GenerateStandardFileName(producer) + ".mp4";
				_lblFileNamePreview.Text = $"📌 导出命名预览: {demo}";
			}
		}

		private void ScanFootageFolder()
		{
			int requestId = ++_thumbnailRequestId;
			_cachedFootageThumbnail?.Dispose();
			_cachedFootageThumbnail = null;
			_cachedFootageThumbnailBase64 = null;
			_cachedFootageThumbnailUrl = null;
			_cachedFootageVideoPath = null;
			_footageFiles.Clear();
			string path = _txtFootageFolder.Text.Trim();
			var videoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".ts", ".webm", ".m4v", ".avi", ".flv" };
			var imageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

			if (!string.IsNullOrEmpty(path))
			{
				try
				{
					if (File.Exists(path))
					{
						string ext = Path.GetExtension(path);
						if (videoExts.Contains(ext) || imageExts.Contains(ext))
						{
							_footageFiles.Add(path);
							_lblFootageCount.Text = "已选择 1 个单文件素材";
							_lblFootageCount.ForeColor = AccentGreen;
							ExtractThumbnailFromFootage(_footageFiles.ToList(), requestId);
							return;
						}
					}
					else if (Directory.Exists(path))
					{
						var files = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories)
											 .Where(f => videoExts.Contains(Path.GetExtension(f)) || imageExts.Contains(Path.GetExtension(f)))
											 .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
											 .ToList();
						_footageFiles.AddRange(files);
						_lblFootageCount.Text = $"已扫描 {_footageFiles.Count} 个素材 (渲染时自动跳过损坏文件)";
						_lblFootageCount.ForeColor = _footageFiles.Count > 0 ? AccentGreen : AccentYellow;
						if (_footageFiles.Count > 0)
						{
							// 优先跳过明显损坏或不足 16KB 的假视频文件（如网盘限流 HTML 页），确保预览背景立即可见
							var previewCandidates = _footageFiles
								.Where(f =>
								{
									try
									{
										if (imageExts.Contains(Path.GetExtension(f))) return new FileInfo(f).Length > 100;
										return new FileInfo(f).Length >= 16 * 1024;
									}
									catch { return false; }
								})
								.Take(10)
								.ToList();
							if (previewCandidates.Count == 0) previewCandidates = _footageFiles.Take(10).ToList();
							ExtractThumbnailFromFootage(previewCandidates, requestId);
						}
						return;
					}
				}
				catch { }
			}
			_lblFootageCount.Text = "素材目录未设置 (将自动生成深邃暗色粒子背景)";
			_lblFootageCount.ForeColor = TextMuted;
		}

		private async void ExtractThumbnailFromFootage(List<string> candidates, int requestId)
		{
			try
			{
				var result = await Task.Run(() =>
				{
					var imageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };
					string ffmpeg = ScriptBatchComposer.FindFfmpegExe();
					foreach (string file in candidates)
					{
						if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;

						// 若是静态图片素材，直接读取用于背景预览
						if (imageExts.Contains(Path.GetExtension(file)))
						{
							try
							{
								byte[] imgBytes = File.ReadAllBytes(file);
								if (imgBytes.Length > 0) return Tuple.Create(imgBytes, file, false);
							}
							catch { }
							continue;
						}

						// 视频素材：先尝试 1 秒处截帧，失败则退回 0 秒首帧（兼容短视频/HEVC/大体积 MOV）
						foreach (string seekArg in new[] { "-ss 00:00:01", "-ss 00:00:00" })
						{
							string tempThumb = Path.Combine(Path.GetTempPath(), "script_preview_" + Guid.NewGuid().ToString("N") + ".jpg");
							try
							{
								var psi = new ProcessStartInfo
								{
									FileName = ffmpeg,
									Arguments = $"-y -loglevel error {seekArg} -i {ScriptBatchComposer.QuoteArg(file)} -vframes 1 -vf \"scale='min(720,iw)':-2\" -q:v 3 {ScriptBatchComposer.QuoteArg(tempThumb)}",
									CreateNoWindow = true,
									UseShellExecute = false
								};
								using var process = Process.Start(psi);
								if (process == null) continue;
								if (!process.WaitForExit(8000))
								{
									try { process.Kill(); } catch { }
									continue;
								}
								if (process.ExitCode == 0 && File.Exists(tempThumb))
								{
									byte[] bytes = File.ReadAllBytes(tempThumb);
									if (bytes.Length > 256) return Tuple.Create(bytes, file, true);
								}
							}
							catch { }
							finally { try { File.Delete(tempThumb); } catch { } }
						}
					}
					return (Tuple<byte[], string, bool>)null;
				});

				if (result == null || IsDisposed || requestId != _thumbnailRequestId) return;
				byte[] thumbBytes = result.Item1;
				string matchedFile = result.Item2;
				bool isVideo = result.Item3;

				using (var stream = new MemoryStream(thumbBytes))
				using (var img = Image.FromStream(stream))
				{
					_cachedFootageThumbnail?.Dispose();
					_cachedFootageThumbnail = new Bitmap(img);
				}

				string thumbUrl = null;
				try
				{
					Directory.CreateDirectory(_previewMediaCacheDir);
					foreach (string old in Directory.GetFiles(_previewMediaCacheDir, "thumb_*.jpg"))
					{
						try { File.Delete(old); } catch { }
					}
					string thumbName = $"thumb_{requestId}_{DateTime.UtcNow.Ticks}.jpg";
					File.WriteAllBytes(Path.Combine(_previewMediaCacheDir, thumbName), thumbBytes);
					thumbUrl = $"https://app-script-media.local/{thumbName}";
				}
				catch { }

				_cachedFootageThumbnailUrl = thumbUrl;
				_cachedFootageThumbnailBase64 = "data:image/jpeg;base64," + Convert.ToBase64String(thumbBytes);
				string extLow = Path.GetExtension(matchedFile)?.ToLowerInvariant() ?? string.Empty;
				_cachedFootageVideoPath = (isVideo && (extLow == ".mp4" || extLow == ".webm")) ? matchedFile : null;

				if (IsHandleCreated && !_isPreviewRendering && !_isPreviewPlaying)
				{
					BeginInvoke(new Action(UpdatePreview));
				}
			}
			catch { }
		}

		private void UpdatePreview()
		{
			if (_isPreviewRendering) _previewCts?.Cancel();
			if (_isPreviewPlaying) CloseVideoPreview();
			bool hasCloudPreview = _settings?.CloudStyle != null && _settings.CloudStyle.HasAnyCloudEffect;
			if (hasCloudPreview && _webViewPreview != null)
			{
				if (_previewCanvas != null) _previewCanvas.Visible = false;
				_webViewPreview.Visible = true;
				_webViewPreview.BringToFront();
				if (!_isWebViewReady && !_isWebViewInitializing)
				{
					InitializeWebViewAsync();
				}
				else
				{
					SendStateToWebView();
				}
				return;
			}

			// 本机内置字幕预设模式：沿用原有 GDI 实时画布
			if (_previewCanvas != null) _previewCanvas.Visible = true;
			if (_webViewPreview != null) _webViewPreview.Visible = false;
			_previewCanvas?.Invalidate();

		}

		private void WireLiveTrackBar(TrackBar trk, Action<int> onUpdate, Action onCommit = null)
		{
			void HandleLiveUpdate()
			{
				onUpdate(trk.Value);
				UpdatePreview();
			}

			trk.ValueChanged += (_, _) => HandleLiveUpdate();
			trk.MouseUp += (_, _) =>
			{
				onCommit?.Invoke();
				_settings.Save();
			};
		}

		protected override void OnHandleCreated(EventArgs e)
		{
			base.OnHandleCreated(e);
			InitializeWebViewAsync();
		}

		protected override void OnVisibleChanged(EventArgs e)
		{
			base.OnVisibleChanged(e);
			if (Visible && !_isWebViewReady && IsHandleCreated)
			{
				InitializeWebViewAsync();
			}
		}

		private static bool s_webViewLoaderConfigured;
		private Task<CoreWebView2Environment> _sharedWebViewEnvTask;
		private bool _isWebViewInitializing;

		private static void EnsureWebView2LoaderArchitecture()
		{
			if (s_webViewLoaderConfigured) return;
			try
			{
				string baseDir = AppDomain.CurrentDomain.BaseDirectory;
				string archFolder = Environment.Is64BitProcess ? "win-x64" : "win-x86";
				string candidateDir = Path.Combine(baseDir, "runtimes", archFolder, "native");
				if (File.Exists(Path.Combine(candidateDir, "WebView2Loader.dll")))
				{
					CoreWebView2Environment.SetLoaderDllFolderPath(candidateDir);
					s_webViewLoaderConfigured = true;
					return;
				}
				string nugetDir = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
					@".nuget\packages\microsoft.web.webview2\1.0.4258.31\runtimes",
					archFolder,
					"native");
				if (File.Exists(Path.Combine(nugetDir, "WebView2Loader.dll")))
				{
					CoreWebView2Environment.SetLoaderDllFolderPath(nugetDir);
					s_webViewLoaderConfigured = true;
				}
			}
			catch { }
		}

		private Task<CoreWebView2Environment> GetOrCreateWebViewEnvironmentAsync()
		{
			if (_sharedWebViewEnvTask != null && !_sharedWebViewEnvTask.IsFaulted && !_sharedWebViewEnvTask.IsCanceled)
			{
				return _sharedWebViewEnvTask;
			}
			EnsureWebView2LoaderArchitecture();
			string userDataFolder = Path.Combine(Path.GetTempPath(), "VideoBatchStudio_WebView2");
			var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
			_sharedWebViewEnvTask = CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
			return _sharedWebViewEnvTask;
		}

		private async void InitializeWebViewAsync()
		{
			if (_webViewPreview == null || _isWebViewReady || _isWebViewInitializing) return;
			if (!IsHandleCreated) return;
			_isWebViewInitializing = true;

			try
			{
				var env = await GetOrCreateWebViewEnvironmentAsync();
				if (_webViewPreview.CoreWebView2 == null)
				{
					await _webViewPreview.EnsureCoreWebView2Async(env);
				}

				_webViewPreview.CoreWebView2.Settings.IsStatusBarEnabled = false;
				_webViewPreview.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
				_webViewPreview.CoreWebView2.Settings.AreDevToolsEnabled = false;
				_webViewPreview.CoreWebView2.Settings.AreHostObjectsAllowed = false;
				_webViewPreview.CoreWebView2.NavigationStarting += (_, e) =>
				{
					if (string.IsNullOrWhiteSpace(e.Uri) ||
						!Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri navUri) ||
						navUri.Scheme != Uri.UriSchemeHttps ||
						!string.Equals(navUri.Host, "app-preview.local", StringComparison.OrdinalIgnoreCase))
					{
						e.Cancel = true;
					}
				};
				_webViewPreview.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; };

				_webViewPreview.WebMessageReceived -= OnWebViewMessageReceived;
				_webViewPreview.WebMessageReceived += OnWebViewMessageReceived;

				_webViewPreview.NavigationCompleted -= OnWebViewNavigationCompleted;
				_webViewPreview.NavigationCompleted += OnWebViewNavigationCompleted;

				string webPreviewDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web_preview");
				string htmlPath = Path.Combine(webPreviewDir, "preview.html");
				if (File.Exists(htmlPath))
				{
					_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"app-preview.local", webPreviewDir, CoreWebView2HostResourceAccessKind.DenyCors);
					var activeKernel = CloudStyle.CloudStyleClient.GetActiveKernelState();
					string cloudKernelDir = activeKernel.KernelDir;
					if (Directory.Exists(cloudKernelDir))
					{
						_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
							"app-cloud-kernel.local", cloudKernelDir, CoreWebView2HostResourceAccessKind.Allow);
					}
					CloudStyle.CloudStyleClient.KernelChanged -= OnCloudKernelChanged;
					CloudStyle.CloudStyleClient.KernelChanged += OnCloudKernelChanged;
					Disposed -= OnPanelDisposedDetachKernel;
					Disposed += OnPanelDisposedDetachKernel;
					Directory.CreateDirectory(CloudStyle.CloudStyleClient.CacheRootDir);
					_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"app-cloud-cache.local", CloudStyle.CloudStyleClient.CacheRootDir, CoreWebView2HostResourceAccessKind.Allow);
					Directory.CreateDirectory(_previewMediaCacheDir);
					_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"app-script-media.local", _previewMediaCacheDir, CoreWebView2HostResourceAccessKind.Allow);
					_webViewPreview.CoreWebView2.Navigate($"https://app-preview.local/preview.html?kseq={activeKernel.EngineSeq}");
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine("WebView2 init failed: " + ex);
			}
			finally
			{
				_isWebViewInitializing = false;
			}
		}

		private void OnPanelDisposedDetachKernel(object sender, EventArgs e)
		{
			CloudStyle.CloudStyleClient.KernelChanged -= OnCloudKernelChanged;
		}

		private void OnCloudKernelChanged()
		{
			if (IsDisposed) return;
			if (InvokeRequired) { try { BeginInvoke(new Action(OnCloudKernelChanged)); } catch { } return; }
			try
			{
				if (_webViewPreview?.CoreWebView2 == null) return;
				var activeKernel = CloudStyle.CloudStyleClient.GetActiveKernelState();
				string cloudKernelDir = activeKernel.KernelDir;
				if (Directory.Exists(cloudKernelDir))
				{
					try { _webViewPreview.CoreWebView2.ClearVirtualHostNameToFolderMapping("app-cloud-kernel.local"); } catch { }
					_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"app-cloud-kernel.local", cloudKernelDir, CoreWebView2HostResourceAccessKind.Allow);
				}
				_isWebViewReady = false;
				_webViewPreview.CoreWebView2.Navigate($"https://app-preview.local/preview.html?kseq={activeKernel.EngineSeq}&_r={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
			}
			catch { }
		}

		private void OnWebViewNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
		{
			if (e.IsSuccess)
			{
				_isWebViewReady = true;
				if (IsHandleCreated)
				{
					BeginInvoke(new Action(() =>
					{
						UpdatePreview();
					}));
				}
				else
				{
					UpdatePreview();
				}
			}
		}

		private void OnWebViewMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
		{
			try
			{
				if (string.IsNullOrEmpty(e.Source) ||
				    !e.Source.StartsWith("https://app-preview.local/", StringComparison.OrdinalIgnoreCase))
				{
					return;
				}

				string json = e.WebMessageAsJson;
				if (string.IsNullOrEmpty(json)) return;

				var serializer = new JavaScriptSerializer();
				var msg = serializer.Deserialize<Dictionary<string, object>>(json);
				if (msg == null) return;

				string action = msg.ContainsKey("action") ? msg["action"]?.ToString() : null;
				if (_isProcessing) return;
				if (action == "watermark_drag" && msg.ContainsKey("payload") && msg["payload"] is Dictionary<string, object> payload)
				{
					int x = Convert.ToInt32(payload["x"]);
					int y = Convert.ToInt32(payload["y"]);

					if (IsHandleCreated)
					{
						BeginInvoke(new Action(() =>
						{
							_isWebViewUpdating = true;
							try
							{
								if (_trkWatermarkX != null)
								{
									_trkWatermarkX.Value = Math.Max(_trkWatermarkX.Minimum, Math.Min(_trkWatermarkX.Maximum, x));
									_lblWatermarkX.Text = $"↔️ 水印水平 X 轴: {_trkWatermarkX.Value} px";
								}
								if (_trkWatermarkY != null)
								{
									_trkWatermarkY.Value = Math.Max(_trkWatermarkY.Minimum, Math.Min(_trkWatermarkY.Maximum, y));
									_lblWatermarkY.Text = $"↕️ 水印垂直 Y 轴: {_trkWatermarkY.Value} px";
								}
								_settings.WatermarkOffsetX = x;
								_settings.WatermarkOffsetY = y;
								_settings.Save();
							}
							finally
							{
								_isWebViewUpdating = false;
							}
						}));
					}
				}
				else if (action == "subtitle_drag" && msg.ContainsKey("payload") && msg["payload"] is Dictionary<string, object> subPayload)
				{
					int subX = Convert.ToInt32(subPayload["x"]);
					int subPercent = Convert.ToInt32(subPayload["percent"]);

					if (IsHandleCreated)
					{
						BeginInvoke(new Action(() =>
						{
							_isWebViewUpdating = true;
							try
							{
								if (_trkSubtitleX != null)
								{
									_trkSubtitleX.Value = Math.Max(_trkSubtitleX.Minimum, Math.Min(_trkSubtitleX.Maximum, subX));
									_lblSubtitleX.Text = $"↔️ 字幕水平 X 轴: {_trkSubtitleX.Value} px ({( _trkSubtitleX.Value == 0 ? "水平居中" : (_trkSubtitleX.Value < 0 ? "偏左" : "偏右") )})";
								}
								if (_trkSubtitlePos != null)
								{
									_trkSubtitlePos.Value = Math.Max(_trkSubtitlePos.Minimum, Math.Min(_trkSubtitlePos.Maximum, subPercent));
									string desc = _trkSubtitlePos.Value >= 78 ? "居下标配" : (_trkSubtitlePos.Value <= 35 ? "靠上顶部" : "居中视野");
									_lblSubtitlePos.Text = $"↕️ 字幕垂直 Y 轴: {_trkSubtitlePos.Value}% ({desc})";
								}
								_settings.SubtitleOffsetX = subX;
								_settings.SubtitleVerticalPercent = subPercent;
								_settings.Save();
							}
							finally
							{
								_isWebViewUpdating = false;
							}
						}));
					}
				}
				else if ((action == "cloud_fx_drag" || action == "cloud_fx_scale")
					&& msg.ContainsKey("payload") && msg["payload"] is Dictionary<string, object> fxPayload)
				{
					string slot = fxPayload.ContainsKey("slot") ? fxPayload["slot"]?.ToString() : null;
					if (string.IsNullOrEmpty(slot) || !IsHandleCreated) return;
					BeginInvoke(new Action(() =>
					{
						var cfg = _settings.CloudStyle ?? (_settings.CloudStyle = new CloudStyle.CloudStyleConfig());
						if (action == "cloud_fx_drag")
						{
							float xPct = Math.Max(0f, Math.Min(100f, Convert.ToSingle(fxPayload["xPercent"])));
							float yPct = Math.Max(0f, Math.Min(100f, Convert.ToSingle(fxPayload["yPercent"])));
							if (string.Equals(slot, "particle", StringComparison.OrdinalIgnoreCase))
							{
								cfg.ParticleXPercent = xPct;
								cfg.ParticleYPercent = yPct;
							}
							else if (string.Equals(slot, "element", StringComparison.OrdinalIgnoreCase))
							{
								cfg.ElementXPercent = xPct;
								cfg.ElementYPercent = yPct;
							}
						}
						else if (action == "cloud_fx_scale")
						{
							int sc = Convert.ToInt32(fxPayload["scalePct"]);
							if (string.Equals(slot, "particle", StringComparison.OrdinalIgnoreCase))
								cfg.ParticleScalePercent = Math.Max(40, Math.Min(140, sc));
							else if (string.Equals(slot, "element", StringComparison.OrdinalIgnoreCase))
								cfg.ElementScalePercent = Math.Max(10, Math.Min(100, sc));
						}
						_cloudFxInspector?.RefreshFromSettings();
						SaveSettings();
					}));
				}
				else if ((action == "sticker_select" || action == "sticker_drag" || action == "sticker_rotate" || action == "sticker_motion_end" || action == "sticker_scale")
					&& msg.ContainsKey("payload") && msg["payload"] is Dictionary<string, object> stkPayload)
				{
					string stkId = stkPayload.ContainsKey("id") ? stkPayload["id"]?.ToString() : null;
					if (string.IsNullOrEmpty(stkId) || !IsHandleCreated) return;
					BeginInvoke(new Action(() =>
					{
						var target = _settings.GifStickers?.FirstOrDefault(s => string.Equals(s.Id, stkId, StringComparison.OrdinalIgnoreCase));
						if (target == null) return;
						_isWebViewUpdating = true;
						try
						{
							_selectedSticker = target;
							if (action == "sticker_drag")
							{
								target.XPercent = Math.Max(-30f, Math.Min(130f, Convert.ToSingle(stkPayload["xPercent"])));
								target.YPercent = Math.Max(-30f, Math.Min(130f, Convert.ToSingle(stkPayload["yPercent"])));
							}
							else if (action == "sticker_rotate")
							{
								target.RotationAngle = Math.Max(-180f, Math.Min(180f, Convert.ToSingle(stkPayload["rotationAngle"])));
							}
							else if (action == "sticker_motion_end")
							{
								target.EndXPercent = Math.Max(-30f, Math.Min(130f, Convert.ToSingle(stkPayload["endXPercent"])));
								target.EndYPercent = Math.Max(-30f, Math.Min(130f, Convert.ToSingle(stkPayload["endYPercent"])));
							}
							else if (action == "sticker_scale")
							{
								target.ScalePercent = Math.Max(5f, Math.Min(90f, Convert.ToSingle(stkPayload["scalePercent"])));
							}
							SyncStickerDetailsFromModel();
							if (_lstGifStickers != null)
							{
								int idx = _lstGifStickers.Items.IndexOf(target);
								if (idx >= 0 && _lstGifStickers.SelectedIndex != idx) _lstGifStickers.SelectedIndex = idx;
								RefreshStickerList();
							}
							if (action != "sticker_select") SaveSettings();
						}
						finally
						{
							_isWebViewUpdating = false;
						}
					}));
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine("OnWebViewMessageReceived error: " + ex);
			}
		}

		private void SendStateToWebView()
		{
			if (!_isWebViewReady || _webViewPreview == null || _webViewPreview.IsDisposed || _isWebViewUpdating) return;

			try
			{
				string sampleText = "Senhora que está segurando um telefone, talvez eu não saiba o seu nome, mas você é abençoada.";
				if (_grid != null && _grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is ScriptBatchItem item)
				{
					if (!string.IsNullOrWhiteSpace(item.ScriptText))
					{
						var lines = item.ScriptText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
						if (lines.Length > 0 && !string.IsNullOrWhiteSpace(lines[0]))
						{
							sampleText = lines[0].Trim();
						}
					}
				}

				string wmImgDataUrl = "";
				if (_settings.SubtitleUppercase) sampleText = sampleText.ToUpperInvariant();
				if (!string.IsNullOrWhiteSpace(_settings.WatermarkImagePath) && File.Exists(_settings.WatermarkImagePath))
				{
					try
					{
						byte[] bytes = File.ReadAllBytes(_settings.WatermarkImagePath);
						string ext = Path.GetExtension(_settings.WatermarkImagePath).ToLowerInvariant().TrimStart('.');
						string mime = (ext == "jpg" || ext == "jpeg") ? "image/jpeg" : (ext == "webp" ? "image/webp" : "image/png");
						wmImgDataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
					}
					catch { }
				}

				Dictionary<string, object> cloudPreview = null;
				var cloudCfg = _settings.CloudStyle;
				if (cloudCfg != null && cloudCfg.HasAnyCloudEffect)
				{
					if (!CloudStyle.CloudStyleClient.TryGetCachedPreviewPayload(cloudCfg, out cloudPreview))
					{
						var cfgCopy = cloudCfg.Clone();
						_ = Task.Run(async () =>
						{
							try
							{
								await CloudStyle.CloudStyleClient.PreparePreviewPayloadAsync(cfgCopy, null, CancellationToken.None).ConfigureAwait(false);
								if (IsHandleCreated) BeginInvoke(new Action(SendStateToWebView));
							}
							catch { }
						});
					}
					else if (cloudPreview != null)
					{
						cloudPreview = CloudStyle.CloudStyleClient.AttachLiveFxConfig(cloudPreview, cloudCfg);
						cloudPreview["overrides"] = CloudStyle.CloudStyleClient.BuildUserOverridesDict(_settings);
					}
				}

				var dto = new Dictionary<string, object>
				{
					["subtitleText"] = sampleText,
					["subtitleStyleId"] = _settings.SubtitleStyleId,
					["subtitleDisplayMode"] = _settings.SubtitleDisplayMode,
					["subtitleScrollPanelEnabled"] = _settings.SubtitleScrollPanelEnabled,
					["subtitleHighlightBgColor"] = _settings.SubtitleHighlightBoxColorHex,
					["subtitleHighlightTextColor"] = _settings.SubtitleHighlightTextColorHex,
					["subtitleHighlightBoxEnabled"] = _settings.SubtitleHighlightBoxEnabled,
					["subtitleHighlightBoxOpacity"] = _settings.SubtitleHighlightBoxOpacity,
					["subtitleTextColor"] = _settings.SubtitleColorHex,
					["subtitleTextOpacity"] = _settings.SubtitleTextOpacity,
					["subtitleStrokeColor"] = _settings.SubtitleStrokeColorHex,
					["subtitleStrokeWidth"] = _settings.SubtitleStrokeWidth,
					["subtitleShadowColor"] = _settings.SubtitleShadowColorHex,
					["subtitleShadowDepth"] = _settings.SubtitleShadowDepth,
					["subtitleGlowBlur"] = _settings.SubtitleGlowBlur,
					["subtitleBorderStyle"] = _settings.SubtitleBorderStyle,
					["subtitlePanelColor"] = _settings.SubtitleScrollPanelColorHex,
					["subtitlePanelOpacity"] = _settings.SubtitleScrollPanelOpacity,
					["subtitleFontSize"] = _settings.SubtitleFontSize,
					["subtitleVerticalPercent"] = _settings.SubtitleVerticalPercent,
					["subtitleOffsetX"] = _settings.SubtitleOffsetX,
					["subtitleFontFamily"] = _settings.SubtitleFontFamily,
					["subtitleBold"] = _settings.SubtitleBold,
					["subtitleItalic"] = _settings.SubtitleItalic,
					["subtitleCursorStyle"] = _settings.SubtitleCursorStyle,
					["subtitleVisibleLines"] = Math.Max(1, Math.Min(3, _settings.SubtitleVisibleLines)),

					["watermarkEnabled"] = _settings.WatermarkEnabled,
					["watermarkType"] = _settings.WatermarkType,
					["watermarkText"] = _settings.WatermarkText,
						["watermarkFontSize"] = _settings.WatermarkFontSize,
						["watermarkFontFamily"] = _settings.WatermarkFontFamily,
					["watermarkTextColorHex"] = _settings.WatermarkTextColorHex,
					["watermarkTextOpacity"] = _settings.WatermarkTextOpacity,
					["watermarkImagePath"] = _settings.WatermarkImagePath,
					["watermarkImageDataUrl"] = wmImgDataUrl,
					["watermarkImageScalePercent"] = _settings.WatermarkImageScalePercent,
					["watermarkImageOpacity"] = _settings.WatermarkImageOpacity,
					["watermarkPosition"] = _settings.WatermarkPosition,
					["watermarkOffsetX"] = _settings.WatermarkOffsetX,
					["watermarkOffsetY"] = _settings.WatermarkOffsetY,

					["bgThumbnailDataUrl"] = !string.IsNullOrEmpty(_cachedFootageThumbnailUrl) ? _cachedFootageThumbnailUrl : (_cachedFootageThumbnailBase64 ?? ""),
					["bgVideoUrl"] = ResolveFootageVideoPreviewUrl(),
					["canvasWidth"] = _settings.CanvasWidth > 0 ? _settings.CanvasWidth : 1080,
					["canvasHeight"] = _settings.CanvasHeight > 0 ? _settings.CanvasHeight : 1920,
					["gifStickers"] = BuildGifStickersPreviewList(),
					["cloudPreview"] = cloudPreview,
					["locked"] = _isProcessing
				};

				var serializer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
				string json = serializer.Serialize(dto);
				_webViewPreview.CoreWebView2.ExecuteScriptAsync($"window.updateFromHost({json});");
			}
			catch (Exception ex)
			{
				Debug.WriteLine("SendStateToWebView error: " + ex);
			}
		}

		private string ResolveFootageVideoPreviewUrl()
		{
			try
			{
				if (string.IsNullOrWhiteSpace(_cachedFootageVideoPath) || !File.Exists(_cachedFootageVideoPath)) return string.Empty;
				if (_webViewPreview?.CoreWebView2 == null) return string.Empty;
				string dir = Path.GetDirectoryName(_cachedFootageVideoPath);
				if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return string.Empty;
				if (!string.Equals(_mappedFootageDir, dir, StringComparison.OrdinalIgnoreCase))
				{
					_webViewPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"app-script-footage.local", dir, CoreWebView2HostResourceAccessKind.Allow);
					_mappedFootageDir = dir;
				}
				string fileName = Uri.EscapeDataString(Path.GetFileName(_cachedFootageVideoPath));
				return $"https://app-script-footage.local/{fileName}?v={_thumbnailRequestId}";
			}
			catch
			{
				return string.Empty;
			}
		}

		private List<Dictionary<string, object>> BuildGifStickersPreviewList()
		{
			var list = new List<Dictionary<string, object>>();
			if (_settings?.GifStickers == null || _settings.GifStickers.Count == 0) return list;

			try { Directory.CreateDirectory(_previewMediaCacheDir); } catch { }

			foreach (var stk in _settings.GifStickers)
			{
				if (stk == null || !stk.Enabled || string.IsNullOrWhiteSpace(stk.FilePath) || !File.Exists(stk.FilePath))
					continue;

				string url = StageStickerForWebPreview(stk.FilePath);
				if (string.IsNullOrEmpty(url)) continue;

				list.Add(new Dictionary<string, object>
				{
					["id"] = stk.Id,
					["name"] = stk.Name ?? Path.GetFileName(stk.FilePath),
					["url"] = url,
					["enabled"] = stk.Enabled,
					["xPercent"] = stk.XPercent,
					["yPercent"] = stk.YPercent,
					["scalePercent"] = stk.ScalePercent,
					["rotationAngle"] = stk.RotationAngle,
					["opacityPercent"] = stk.OpacityPercent,
					["startTimeSec"] = stk.StartTimeSec,
					["durationSec"] = stk.DurationSec,
					["motionStyle"] = stk.MotionStyle,
					["endXPercent"] = stk.EndXPercent,
					["endYPercent"] = stk.EndYPercent,
					["motionDurationSec"] = stk.MotionDurationSec,
					["selected"] = ReferenceEquals(stk, _selectedSticker)
				});
			}
			return list;
		}

		private string StageStickerForWebPreview(string filePath)
		{
			try
			{
				var fi = new FileInfo(filePath);
				string cacheKey = $"{filePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
				if (_stagedStickerUrlMap.TryGetValue(cacheKey, out string existingUrl))
				{
					return existingUrl;
				}

				string ext = Path.GetExtension(filePath)?.ToLowerInvariant();
				if (string.IsNullOrWhiteSpace(ext)) ext = ".gif";
				string hash;
				using (var sha = System.Security.Cryptography.SHA256.Create())
				{
					byte[] hashBytes = sha.ComputeHash(Encoding.UTF8.GetBytes(cacheKey));
					hash = BitConverter.ToString(hashBytes, 0, 8).Replace("-", "").ToLowerInvariant();
				}
				string stagedName = $"stk_{hash}{ext}";
				string stagedPath = Path.Combine(_previewMediaCacheDir, stagedName);
				if (!File.Exists(stagedPath))
				{
					File.Copy(filePath, stagedPath, true);
				}
				string url = $"https://app-script-media.local/{stagedName}";
				_stagedStickerUrlMap[cacheKey] = url;
				return url;
			}
			catch
			{
				return string.Empty;
			}
		}

		private void ResetAuditionButton()
		{
			_isAuditioning = false;
			if (_btnAudition != null)
			{
				_btnAudition.Text = "🔊 极速试听";
				_btnAudition.BackColor = AccentBlue;
			}
		}

		// 剪贴板即时解析 (RFC-4180 / Google Sheets 多行兼容)
		private static List<List<string>> ParseClipboardRows(string text)
		{
			var rows = new List<List<string>>();
			if (string.IsNullOrWhiteSpace(text)) return rows;

			var currentRow = new List<string>();
			var currentField = new StringBuilder();
			bool inQuotes = false;
			int i = 0;

			while (i < text.Length)
			{
				char c = text[i];

				if (c == '"')
				{
					if (inQuotes && i + 1 < text.Length && text[i + 1] == '"')
					{
						currentField.Append('"');
						i += 2;
						continue;
					}
					inQuotes = !inQuotes;
					i++;
					continue;
				}

				if (!inQuotes)
				{
					if (c == '\t')
					{
						currentRow.Add(currentField.ToString().Trim());
						currentField.Clear();
						i++;
						continue;
					}
					if (c == '\r')
					{
						if (i + 1 < text.Length && text[i + 1] == '\n') i++;
						currentRow.Add(currentField.ToString().Trim());
						currentField.Clear();
						if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
						{
							rows.Add(currentRow);
						}
						currentRow = new List<string>();
						i++;
						continue;
					}
					if (c == '\n')
					{
						currentRow.Add(currentField.ToString().Trim());
						currentField.Clear();
						if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
						{
							rows.Add(currentRow);
						}
						currentRow = new List<string>();
						i++;
						continue;
					}
				}

				currentField.Append(c);
				i++;
			}

			if (currentField.Length > 0 || currentRow.Count > 0)
			{
				currentRow.Add(currentField.ToString().Trim());
				if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
				{
					rows.Add(currentRow);
				}
			}

			return rows;
		}

		private void PasteClipboardData()
		{
			try
			{
				if (!Clipboard.ContainsText()) return;
				string clipText = Clipboard.GetText();
				if (string.IsNullOrWhiteSpace(clipText)) return;

				var parsedRows = ParseClipboardRows(clipText);
				int addedCount = 0;

				for (int r = 0; r < parsedRows.Count; r++)
				{
					var cols = parsedRows[r];
					if (cols.Count == 0) continue;

					// 智能跳过表头行 (仅当首列明确包含代码/序号等表头词且非正文时跳过)
					if (r == 0 && cols.Count >= 2)
					{
						string c0 = cols[0].Trim().ToLowerInvariant();
						if (c0 == "文案代码" || c0 == "代码" || c0 == "code" || c0 == "序号" || c0 == "id")
						{
							continue;
						}
					}

					string code = "";
					string title = "";
					string script = "";
					string voice = "";

					if (cols.Count == 1)
					{
						script = cols[0];
					}
					else if (cols.Count == 2)
					{
						// 智能适配：复制两列时，从【中文文案】开始 (第1列为中文文案/标题，第2列为外文文案)
						title = cols[0];
						script = cols[1];
					}
					else if (cols.Count >= 3)
					{
						// 智能适配：复制三列时，从【文案代码】开始 (第1列为文案代码，第2列为中文文案/标题，第3列为外文文案)
						code = cols[0];
						title = cols[1];
						script = cols[2];
						if (cols.Count >= 4)
						{
							voice = cols[3];
						}
					}

					script = script.Trim();
					if (script.StartsWith("\"") && script.EndsWith("\"") && script.Length >= 2)
					{
						script = script.Substring(1, script.Length - 2).Trim();
					}
					script = script.Replace("\"\"", "\"");
					if (string.IsNullOrWhiteSpace(script)) continue;

					int nextId = _items.Count + 1;
					if (string.IsNullOrEmpty(title))
					{
						title = string.IsNullOrEmpty(code) ? $"文案_{nextId:D3}" : code;
					}

					var item = new ScriptBatchItem
					{
						Id = nextId,
						ScriptCode = code.Trim(),
						ChineseTitle = title.Trim(),
						Title = title.Trim(),
						ScriptText = script.Trim(),
						VoiceKey = string.IsNullOrEmpty(voice) ? (_cboDefaultVoice.SelectedItem is VoiceOption vo ? vo.Key : _settings.DefaultVoice) : voice.Trim()
					};

					_items.Add(item);
					int rowIndex = _grid.Rows.Add(item.Id, item.ScriptCode, item.ChineseTitle, item.ScriptText, _cboDefaultVoice.Text, "等待中", "⚪ 未检测");
					_grid.Rows[rowIndex].Tag = item;
					addedCount++;
				}

				_lblStatusText.Text = $"成功从剪贴板解析粘贴 {addedCount} 篇文案任务！";
				_lblStatusText.ForeColor = AccentGreen;
				UpdatePreview();
				UpdateFileNamePreview();
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, $"粘贴失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private static bool IsLikelyCode(string val)
		{
			if (string.IsNullOrWhiteSpace(val)) return false;
			val = val.Trim();
			return val.Length >= 3 && val.Length <= 18 && !val.Any(c => c > 127) && !val.Contains(" ");
		}

		private void AddEmptyRow()
		{
			int nextId = _items.Count + 1;
			var item = new ScriptBatchItem
			{
				Id = nextId,
				ScriptCode = "",
				ChineseTitle = $"文案_{nextId:D3}",
				Title = $"文案_{nextId:D3}",
				ScriptText = "在这里输入或粘贴文案内容...",
				VoiceKey = _cboDefaultVoice.SelectedItem is VoiceOption vo ? vo.Key : _settings.DefaultVoice
			};
			_items.Add(item);
			int rowIndex = _grid.Rows.Add(item.Id, item.ScriptCode, item.ChineseTitle, item.ScriptText, _cboDefaultVoice.Text, "等待中", "⚪ 未检测");
			_grid.Rows[rowIndex].Tag = item;
			UpdatePreview();
			UpdateFileNamePreview();
		}

		private void DeleteSelectedRows()
		{
			if (_grid.SelectedRows.Count == 0) return;
			var toRemove = new List<DataGridViewRow>();
			foreach (DataGridViewRow r in _grid.SelectedRows)
			{
				toRemove.Add(r);
			}
			foreach (var r in toRemove)
			{
				if (r.Tag is ScriptBatchItem item)
				{
					_items.Remove(item);
				}
				_grid.Rows.Remove(r);
			}
			for (int i = 0; i < _grid.Rows.Count; i++)
			{
				_grid.Rows[i].Cells[0].Value = i + 1;
				if (_grid.Rows[i].Tag is ScriptBatchItem item) item.Id = i + 1;
			}
			UpdatePreview();
			UpdateFileNamePreview();
		}

		private void ClearAllRows()
		{
			if (_items.Count == 0) return;
			if (MessageBox.Show(this, "确定要清空表格中全部文案吗？", "清空确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
			{
				_items.Clear();
				_grid.Rows.Clear();
				_lblStatusText.Text = "表格已清空";
				UpdatePreview();
				UpdateFileNamePreview();
			}
		}

		private void ImportTextOrCsvFile()
		{
			using var ofd = new OpenFileDialog
			{
				Title = "选择文案表格或文本文件",
				Filter = "文本/表格文件 (*.txt;*.csv)|*.txt;*.csv|所有文件 (*.*)|*.*",
				Multiselect = true
			};
			if (ofd.ShowDialog(this) == DialogResult.OK)
			{
				int added = 0;
				foreach (string file in ofd.FileNames)
				{
					try
					{
						string ext = Path.GetExtension(file).ToLowerInvariant();
						if (ext == ".csv")
						{
							string csvContent = File.ReadAllText(file, Encoding.UTF8);
							var csvRows = ParseClipboardRows(csvContent);
							for (int r = 1; r < csvRows.Count; r++)
							{
								var parts = csvRows[r];
								if (parts.Count == 0) continue;

								string code = "";
								string title = "";
								string script = "";

								if (parts.Count == 1) script = parts[0];
								else if (parts.Count == 2)
								{
									title = parts[0];
									script = parts[1];
								}
								else if (parts.Count >= 3)
								{
									code = parts[0];
									title = parts[1];
									script = parts[2];
								}

								script = script.Trim().Trim('"', '\'');
								if (string.IsNullOrWhiteSpace(script)) continue;

								int nextId = _items.Count + 1;
								var item = new ScriptBatchItem
								{
									Id = nextId,
									ScriptCode = code,
									ChineseTitle = string.IsNullOrEmpty(title) ? $"文案_{nextId:D3}" : title,
									Title = string.IsNullOrEmpty(title) ? $"文案_{nextId:D3}" : title,
									ScriptText = script,
									VoiceKey = _cboDefaultVoice.SelectedItem is VoiceOption vo ? vo.Key : _settings.DefaultVoice
								};
								_items.Add(item);
								int rIdx = _grid.Rows.Add(item.Id, item.ScriptCode, item.ChineseTitle, item.ScriptText, _cboDefaultVoice.Text, "等待中", "⚪ 未检测");
								_grid.Rows[rIdx].Tag = item;
								added++;
							}
						}
						else
						{
							string content = File.ReadAllText(file, Encoding.UTF8).Trim();
							if (!string.IsNullOrEmpty(content))
							{
								int nextId = _items.Count + 1;
								var item = new ScriptBatchItem
								{
									Id = nextId,
									ChineseTitle = Path.GetFileNameWithoutExtension(file),
									Title = Path.GetFileNameWithoutExtension(file),
									ScriptText = content,
									VoiceKey = _cboDefaultVoice.SelectedItem is VoiceOption vo ? vo.Key : _settings.DefaultVoice
								};
								_items.Add(item);
								int rIdx = _grid.Rows.Add(item.Id, item.ScriptCode, item.ChineseTitle, item.ScriptText, _cboDefaultVoice.Text, "等待中", "⚪ 未检测");
								_grid.Rows[rIdx].Tag = item;
								added++;
							}
						}
					}
					catch { }
				}
				_lblStatusText.Text = $"成功导入 {added} 篇文案！";
				UpdatePreview();
				UpdateFileNamePreview();
			}
		}

		private async Task AuditionVoiceAsync()
		{
			if (_isAuditioning)
			{
				if (_auditionCts != null)
				{
					_auditionCts.Cancel();
					_btnAudition.Enabled = false;
				}
				ScriptBatchTtsEngine.StopAudio();
				ResetAuditionButton();
				_lblStatusText.Text = "已停止音频试听";
				return;
			}

			string voiceKey = _settings.DefaultVoice;
			int engineIdx = _cboTtsEngine.SelectedIndex;
			bool isEleven = engineIdx == 1;

			if (_cboDefaultVoice.SelectedItem is VoiceOption vo)
			{
				voiceKey = vo.Key;
			}

			_isAuditioning = true;
			if (_btnAudition != null)
			{
				_btnAudition.Text = "⏹️ 停止试听";
				_btnAudition.BackColor = Color.FromArgb(220, 38, 38);
			}

			string auditionDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "auditions");
			try { Directory.CreateDirectory(auditionDir); } catch { }
			CancellationTokenSource localAuditionCts = null;

			try
			{
				if (engineIdx == 2)
				{
					SaveSettings();
					localAuditionCts = new CancellationTokenSource();
					_auditionCts = localAuditionCts;
					string sample = _settings.ChatterboxLanguage switch
					{
						"en" => "May God give you strength and hope.",
						"es" => "Que Dios bendiga a tu familia.",
						"fr" => "Que Dieu bénisse votre famille.",
						"de" => "Möge Gott deine Familie segnen.",
						"it" => "Che Dio benedica la tua famiglia.",
						_ => "Que Deus abençoe a sua família."
					};
					var res = await ChatterboxEngine.SynthesizeAsync(sample, voiceKey, _settings, auditionDir, 998, localAuditionCts.Token,
						message => { if (IsHandleCreated && !IsDisposed) BeginInvoke((MethodInvoker)(() => _lblStatusText.Text = message)); }, audioOnly: true);
					localAuditionCts.Token.ThrowIfCancellationRequested();
					if (res.Success)
					{
						_lblStatusText.Text = "正在播放 Chatterbox 本地配音试听。";
						if (!ScriptBatchTtsEngine.PlayAudioFile(res.AudioPath, () => { if (IsHandleCreated) BeginInvoke((MethodInvoker)ResetAuditionButton); })) ResetAuditionButton();
					}
					else { ResetAuditionButton(); MessageBox.Show(this, res.ErrorMessage, "本地配音试听"); }
				}
				else if (isEleven)
				{
					// 参考 VideoKit 核心机制：试听优先直连官方 CDN 预录音频，100%零额度消耗，绝不消耗任何 API 字符配额
					string cachedAudio = Path.Combine(auditionDir, $"eleven_{voiceKey}.mp3");
					if (!File.Exists(cachedAudio))
					{
						string previewUrl = null;
						if (ElevenLabsEngine.VoicePreviewUrls.TryGetValue(voiceKey, out var url) && !string.IsNullOrEmpty(url))
						{
							previewUrl = url;
						}
						else
						{
							previewUrl = $"https://storage.googleapis.com/eleven-public-prod/previews/models/{voiceKey}.mp3";
						}

						_lblStatusText.Text = "正在直连 ElevenLabs 官方 CDN 获取零配额试听音频...";
						using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
						try
						{
							using var resp = await http.GetAsync(previewUrl);
							if (resp.IsSuccessStatusCode)
							{
								var bytes = await resp.Content.ReadAsByteArrayAsync();
								if (bytes != null && bytes.Length > 1024)
								{
									File.WriteAllBytes(cachedAudio, bytes);
								}
							}
						}
						catch { }
					}

					if (File.Exists(cachedAudio))
					{
						_lblStatusText.Text = "🔊 [0额度试听] 正在软件内播放 ElevenLabs 官方原音...";
						bool played = ScriptBatchTtsEngine.PlayAudioFile(cachedAudio, () =>
						{
							if (IsHandleCreated) BeginInvoke((MethodInvoker)ResetAuditionButton);
						});
						if (!played) ResetAuditionButton();
						return;
					}

					// 若官方 CDN 未命中该 voiceKey（例如自定义克隆 ID），则生成极短 3 词 sample，绝不浪费 100 字符
					_lblStatusText.Text = "正在生成专属音色短样音 (极简 2 词，极低额度消耗)...";
					string miniSample = "Deus te abençoe.";
					var res = await ElevenLabsEngine.SynthesizeWithFailoverAsync(miniSample, voiceKey, auditionDir, 999, CancellationToken.None);
					if (res.Success && File.Exists(res.AudioPath))
					{
						try { File.Copy(res.AudioPath, cachedAudio, true); } catch { }
						_lblStatusText.Text = "🔊 试听已就绪，正在软件内播放...";
						bool played = ScriptBatchTtsEngine.PlayAudioFile(res.AudioPath, () =>
						{
							if (IsHandleCreated) BeginInvoke((MethodInvoker)ResetAuditionButton);
						});
						if (!played) ResetAuditionButton();
					}
					else
					{
						ResetAuditionButton();
						_lblStatusText.Text = $"试听提示: {res.ErrorMessage}";
						MessageBox.Show(this, $"试听合成未成功:\n{res.ErrorMessage}\n\n建议在【密钥管理】中检查可用 Key 或切换到完全免费的微软 Edge-TTS 模型。", "试听提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
					}
				}
				else
				{
					// 微软 Edge-TTS (全免费)
					if (ScriptBatchTtsEngine.PlayInstantAudition(voiceKey, () =>
					{
						if (IsHandleCreated) BeginInvoke((MethodInvoker)ResetAuditionButton);
					}))
					{
						_lblStatusText.Text = $"🔊 [完全免费] 正在播放微软预置音色: [{voiceKey}]";
						return;
					}

					string sampleText = "Senhora que está segurando um telefone, talvez eu não saiba o seu nome, mas você é abençoada.";
					_lblStatusText.Text = "正在在线合成微软音色试听 (完全免费)...";
					var res = await ScriptBatchTtsEngine.SynthesizeAsync(sampleText, voiceKey, _settings.SpeechRate, _settings.SpeechPitch, "SentenceBoundary", auditionDir, 999, CancellationToken.None);
					if (res.Success && File.Exists(res.AudioPath))
					{
						_lblStatusText.Text = "🔊 正在软件内播放微软试听...";
						bool played = ScriptBatchTtsEngine.PlayAudioFile(res.AudioPath, () =>
						{
							if (IsHandleCreated) BeginInvoke((MethodInvoker)ResetAuditionButton);
						});
						if (!played) ResetAuditionButton();
					}
					else
					{
						ResetAuditionButton();
						_lblStatusText.Text = $"试听失败: {res.ErrorMessage}";
					}
				}
			}
			catch (OperationCanceledException)
			{
				ResetAuditionButton();
				_lblStatusText.Text = "已取消本地配音试听。";
			}
			catch (Exception ex)
			{
				ResetAuditionButton();
				_lblStatusText.Text = $"试听异常: {ex.Message}";
			}
			finally
			{
				if (localAuditionCts != null)
				{
					if (ReferenceEquals(_auditionCts, localAuditionCts)) _auditionCts = null;
					localAuditionCts.Dispose();
					if (!IsDisposed) _btnAudition.Enabled = true;
				}
			}
		}

		private async Task StartBatchProcessingAsync()
		{
			if (_isProcessing) return;

			SyncGridEditsToItems();

			if (_items.Count == 0)
			{
				MessageBox.Show(this, "表格中尚无文案任务！请先通过剪贴板粘贴 (Ctrl+V) 或导入文案。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			SaveSettings();
			List<string> singleFootageAssignments = null;
			if (_settings.FootageStrategy == 2)
			{
				var candidates = (_footageFiles ?? new List<string>())
					.Where(File.Exists)
					.Select(Path.GetFullPath)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.OrderBy(_ => Guid.NewGuid())
					.ToList();
				singleFootageAssignments = await Task.Run(() => candidates.Where(ScriptBatchComposer.IsUsableFootage).ToList());
				if (singleFootageAssignments.Count < _items.Count)
				{
					MessageBox.Show(this, $"单素材循环需要每条文案使用不同的视频。目前有 {_items.Count} 条文案，但只有 {singleFootageAssignments.Count} 个可用素材。请添加素材后重试。", "素材不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					return;
				}
			}
			if (_settings.BgmEnabled && !string.IsNullOrWhiteSpace(_settings.BgmPath)
				&& !ScriptBatchComposer.HasUsableBgmSource(_settings.BgmPath))
			{
				MessageBox.Show(this,
					"已启用背景音乐，但所选路径不存在，或文件夹中没有受支持的音频文件。请检查路径并放入 MP3、WAV、M4A、AAC、FLAC、OGG、OPUS、WMA 或 AIFF 文件。",
					"背景音乐不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			string outDir = _txtOutputDir.Text.Trim();
			if (string.IsNullOrEmpty(outDir))
			{
				outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "批量视频成品");
				_txtOutputDir.Text = outDir;
			}
			Directory.CreateDirectory(outDir);

			_isProcessing = true;
			_cts = new CancellationTokenSource();
			_btnStartBatch.Enabled = false;
			_btnStopBatch.Enabled = true;
			SetSynthesisLockState(true);

			// 启动瞬间冻结整套参数快照，确保整批成片与锁定前确认的预览效果 100% 一致
			var snapSer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
			var frozenSettings = snapSer.Deserialize<ScriptBatchSettings>(snapSer.Serialize(_settings)) ?? _settings;

			int total = _items.Count;
			int successCount = 0;
			int failCount = 0;

			_progressBar.Value = 0;
			_lblStatusText.Text = $"批量流水线启动: 共 {total} 个视频任务待交付（参数已锁定）...";

			try
			{
				for (int i = 0; i < total; i++)
				{
					if (_cts.IsCancellationRequested) break;

					var item = _items[i];
					var row = FindRowByItem(item);

					if (row != null)
					{
						row.Cells[5].Value = "处理中 ⏳";
						_grid.ClearSelection();
						row.Selected = true;
					}

					int taskIdx = i + 1;
					void UpdateProgress(int pct, string msg)
					{
						if (IsHandleCreated)
						{
							BeginInvoke((MethodInvoker)delegate
							{
								_progressBar.Value = Math.Max(0, Math.Min(100, pct));
								_lblStatusText.Text = $"[{taskIdx}/{total}] {item.DisplayTitle}: {msg}";
								if (row != null) row.Cells[5].Value = $"{pct}% {msg}";
							});
						}
					}

					bool ok = await ScriptBatchComposer.ProcessItemAsync(
						item,
						frozenSettings,
						singleFootageAssignments == null ? _footageFiles : new List<string> { singleFootageAssignments[i] },
						outDir,
						UpdateProgress,
						_cts.Token
					);

					if (ok)
					{
						successCount++;
						if (row != null)
						{
							row.Cells[5].Value = "✅ 完成";
							row.Cells[6].Value = item.QcBadge;
							row.Cells[6].ToolTipText = item.QcDetails;
						}
					}
					else
					{
						failCount++;
						if (row != null)
						{
							row.Cells[5].Value = "❌ 失败";
							row.Cells[6].Value = item.QcBadge;
							row.Cells[6].ToolTipText = item.QcDetails;
						}
					}

					await Task.Delay(150);
				}
			}
			finally
			{
				_isProcessing = false;
				SetSynthesisLockState(false);
				_btnStartBatch.Enabled = true;
				_btnStopBatch.Enabled = false;
			}

			_progressBar.Value = 100;

			string summary = $"批量生产完成！成功: {successCount} 条，失败: {failCount} 条。";
			_lblStatusText.Text = summary;
			_lblStatusText.ForeColor = successCount > 0 ? AccentGreen : AccentYellow;

			MessageBox.Show(this, $"{summary}\n\n成品已全部安全存入:\n{outDir}", "批量成片完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		private void SetSynthesisLockState(bool locked)
		{
			if (_rightSettingsFlow != null)
			{
				foreach (Control ctrl in _rightSettingsFlow.Controls)
				{
					if (ctrl == _pnlTopExec || ctrl == _pnlSettingsLockedBanner) continue;
					ctrl.Enabled = !locked;
				}
			}
			if (_pnlSettingsLockedBanner != null) _pnlSettingsLockedBanner.Visible = locked;
			if (_txtOutputDir != null) _txtOutputDir.Enabled = !locked;
			if (_btnBrowseOutput != null) _btnBrowseOutput.Enabled = !locked;
			if (_btnPreviewSelected != null) _btnPreviewSelected.Enabled = !locked;
			if (_btnPresetLibrary != null) _btnPresetLibrary.Enabled = !locked;
			if (_previewBottomContainer != null) _previewBottomContainer.Enabled = !locked;
			if (_leftTopBar != null) _leftTopBar.Enabled = !locked;
			if (_grid != null) _grid.ReadOnly = locked;
			UpdatePreview();
			SendStateToWebView();
		}

		private void StopBatchProcessing()
		{
			if (_cts != null && !_cts.IsCancellationRequested)
			{
				_cts.Cancel();
				_lblStatusText.Text = "正在安全中断批量流水线...";
			}
		}

		private void SyncGridEditsToItems()
		{
			for (int i = 0; i < _grid.Rows.Count; i++)
			{
				if (_grid.Rows[i].Tag is ScriptBatchItem item)
				{
					item.ScriptCode = _grid.Rows[i].Cells[1].Value?.ToString()?.Trim() ?? item.ScriptCode;
					item.ChineseTitle = _grid.Rows[i].Cells[2].Value?.ToString()?.Trim() ?? item.ChineseTitle;
					item.Title = item.ChineseTitle;
					item.ScriptText = _grid.Rows[i].Cells[3].Value?.ToString()?.Trim() ?? item.ScriptText;
				}
			}
		}

		private DataGridViewRow FindRowByItem(ScriptBatchItem item)
		{
			foreach (DataGridViewRow r in _grid.Rows)
			{
				if (r.Tag == item) return r;
			}
			return null;
		}

		private void CloseVideoPreview()
		{
			_isPreviewPlaying = false;
			if (_videoPreviewView != null && !_videoPreviewView.IsDisposed)
			{
				_videoPreviewView.Visible = false;
				try { _videoPreviewView.CoreWebView2?.Navigate("about:blank"); } catch { }
			}
			if (_btnPlayPreview != null)
			{
				_btnPlayPreview.Text = "▶ 实机播放";
				_btnPlayPreview.BackColor = AccentGreen;
			}
		}

		private async Task StartOrStopVideoPreviewAsync()
		{
			if (_isPreviewRendering)
			{
				_previewCts?.Cancel();
				_lblStatusText.Text = "正在取消手机预览生成...";
				return;
			}
			if (_isPreviewPlaying)
			{
				CloseVideoPreview();
				UpdatePreview();
				return;
			}
			if (_isProcessing)
			{
				MessageBox.Show(this, "批量生产期间请等待当前任务完成后再播放预览。", "提示");
				return;
			}
			SyncGridEditsToItems();
			ScriptBatchItem sourceItem = null;
			if (_grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is ScriptBatchItem selItem && !string.IsNullOrWhiteSpace(selItem.ScriptText))
			{
				sourceItem = selItem;
			}
			else if (_grid.CurrentRow?.Tag is ScriptBatchItem curItem && !string.IsNullOrWhiteSpace(curItem.ScriptText))
			{
				sourceItem = curItem;
			}
			else
			{
				sourceItem = _items.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.ScriptText));
			}

			if (sourceItem == null)
			{
				sourceItem = new ScriptBatchItem
				{
					Id = 999,
					ScriptCode = "DEMO",
					ChineseTitle = "示例预览",
					Title = "示例预览",
					ScriptText = "Amém! Deus abençoe sua família hoje e sempre. Digite Amém nos comentários!"
				};
			}

			SaveSettings();
			if (_settings.BgmEnabled && !string.IsNullOrWhiteSpace(_settings.BgmPath) && !ScriptBatchComposer.HasUsableBgmSource(_settings.BgmPath))
			{
				MessageBox.Show(this, "背景音乐路径无可用音频，请先修正或关闭背景音乐。", "预览无法开始");
				return;
			}

			string effectiveVoice = string.IsNullOrWhiteSpace(sourceItem.VoiceKey)
				? (_settings.TtsEngine == "chatterbox" ? "chatterbox:" + _settings.ChatterboxLanguage : (string.Equals(_settings.TtsEngine, "elevenlabs", StringComparison.OrdinalIgnoreCase) ? _settings.ElevenLabsVoice : _settings.DefaultVoice))
				: sourceItem.VoiceKey;
			string currentScriptKey = ScriptBatchTtsEngine.GetSynthesisCacheKey(_settings, sourceItem.ScriptText, effectiveVoice);

			var item = new ScriptBatchItem
			{
				Id = sourceItem.Id,
				ScriptCode = sourceItem.ScriptCode,
				ChineseTitle = sourceItem.ChineseTitle,
				Title = sourceItem.Title,
				ScriptText = sourceItem.ScriptText,
				VoiceKey = effectiveVoice,
				TtsCacheKey = sourceItem.TtsCacheKey
			};

			if (sourceItem.TtsCacheKey == currentScriptKey && !string.IsNullOrEmpty(sourceItem.AudioPath) && File.Exists(sourceItem.AudioPath) &&
			    !string.IsNullOrEmpty(sourceItem.SrtPath) && File.Exists(sourceItem.SrtPath))
			{
				item.AudioPath = sourceItem.AudioPath;
				item.SrtPath = sourceItem.SrtPath;
			}
			else if (string.Equals(_cachedPreviewScriptKey, currentScriptKey, StringComparison.Ordinal) &&
			         !string.IsNullOrEmpty(_cachedPreviewAudioPath) && File.Exists(_cachedPreviewAudioPath) &&
			         !string.IsNullOrEmpty(_cachedPreviewSrtPath) && File.Exists(_cachedPreviewSrtPath))
			{
				item.AudioPath = _cachedPreviewAudioPath;
				item.SrtPath = _cachedPreviewSrtPath;
				item.TtsCacheKey = currentScriptKey;
			}

			string previewDir = Path.Combine(Path.GetTempPath(), "VideoBatchStudio_Previews");
			Directory.CreateDirectory(previewDir);
			foreach (string oldFile in Directory.EnumerateFiles(previewDir, "preview_*"))
			{
				try
				{
					if (File.GetLastWriteTimeUtc(oldFile) < DateTime.UtcNow.AddDays(-1) ||
						string.Equals(oldFile, _lastPreviewVideoPath, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(oldFile, _lastPreviewHtmlPath, StringComparison.OrdinalIgnoreCase))
						File.Delete(oldFile);
				}
				catch { }
			}
			string previewId = Guid.NewGuid().ToString("N");
			string videoPath = Path.Combine(previewDir, $"preview_{previewId}.mp4");
			_previewCts = new CancellationTokenSource();
			_isPreviewRendering = true;
			_btnPlayPreview.Text = "⏹ 取消生成";
			_btnPlayPreview.BackColor = AccentOrange;
			_lblStatusText.Text = "正在合成手机预览片段...";
			try
			{
				void ShowProgress(int percent, string message)
				{
					if (IsHandleCreated && !IsDisposed)
						BeginInvoke((MethodInvoker)(() => _lblStatusText.Text = $"手机预览 {percent}%：{message}"));
				}
				bool ready = await ScriptBatchComposer.ProcessItemAsync(
					item, _settings, _footageFiles, previewDir, ShowProgress,
					_previewCts.Token, _settings.PreviewDurationSeconds, videoPath);
				if (_previewCts.IsCancellationRequested || !ready || !File.Exists(videoPath))
				{
					if (_previewCts.IsCancellationRequested) _lblStatusText.Text = "已取消手机预览生成。";
					if (!_previewCts.IsCancellationRequested)
						MessageBox.Show(this, string.IsNullOrWhiteSpace(item.ErrorMessage) ? "预览视频合成失败，请检查配音、素材和 FFmpeg 设置。" : item.ErrorMessage, "预览失败");
					return;
				}
				if (!string.IsNullOrEmpty(item.AudioPath) && File.Exists(item.AudioPath) &&
				    !string.IsNullOrEmpty(item.SrtPath) && File.Exists(item.SrtPath))
				{
					_cachedPreviewScriptKey = currentScriptKey;
					_cachedPreviewAudioPath = item.AudioPath;
					_cachedPreviewSrtPath = item.SrtPath;
				}
				if (_videoPreviewView == null || _videoPreviewView.IsDisposed)
					throw new InvalidOperationException("手机视频播放控件不可用。");
				try
				{
					string htmlFileName = $"preview_{previewId}.html";
					string videoFileName = Path.GetFileName(videoPath);
					string htmlPath = Path.Combine(previewDir, htmlFileName);
					string html = "<!doctype html><html><head><meta charset=\"utf-8\">"
						+ "<style>html,body{margin:0;padding:6px;width:100%;height:100%;box-sizing:border-box;background:#070a12;overflow:hidden;display:flex;align-items:center;justify-content:center}"
						+ ".phone-shell{height:100%;aspect-ratio:9/16;max-width:100%;background:#000;border-radius:24px;border:3px solid #334155;box-shadow:0 12px 32px rgba(0,0,0,0.65);overflow:hidden;display:flex;align-items:center;justify-content:center}"
						+ "video{width:100%;height:100%;object-fit:contain;background:#000}</style></head><body>"
						+ "<div class=\"phone-shell\"><video src=\"https://preview.local/" + videoFileName + "\" autoplay controls playsinline></video></div></body></html>";
					File.WriteAllText(htmlPath, html, Encoding.UTF8);
					_lastPreviewVideoPath = videoPath;
					_lastPreviewHtmlPath = htmlPath;

					_videoPreviewView.Visible = true;
					_videoPreviewView.BringToFront();
					_previewHeaderPanel?.SendToBack();
					_previewBottomContainer?.SendToBack();
					if (!_videoPreviewView.IsHandleCreated)
					{
						_videoPreviewView.CreateControl();
					}

					var playbackEnvironment = await GetOrCreateWebViewEnvironmentAsync();
					if (_videoPreviewView.CoreWebView2 == null)
					{
						await _videoPreviewView.EnsureCoreWebView2Async(playbackEnvironment);
						_videoPreviewView.CoreWebView2.Settings.IsStatusBarEnabled = false;
						_videoPreviewView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
						_videoPreviewView.CoreWebView2.Settings.AreDevToolsEnabled = false;
						_videoPreviewView.CoreWebView2.Settings.AreHostObjectsAllowed = false;
						_videoPreviewView.CoreWebView2.Settings.IsWebMessageEnabled = false;
					}
					_videoPreviewView.CoreWebView2.SetVirtualHostNameToFolderMapping(
						"preview.local", previewDir, CoreWebView2HostResourceAccessKind.Allow);
					_videoPreviewView.CoreWebView2.Navigate("https://preview.local/" + htmlFileName);

					_isPreviewPlaying = true;
					_btnPlayPreview.Text = "■ 关闭预览";
					_btnPlayPreview.BackColor = Color.FromArgb(220, 38, 38);
					_lblStatusText.Text = "正在手机面板内直接播放合成视频；点击顶部【■ 关闭预览】可返回画布编辑。";
				}
				catch (Exception wvEx)
				{
					Debug.WriteLine("In-panel WebView2 video playback error: " + wvEx);
					_videoPreviewView.Visible = false;
					_lastPreviewVideoPath = videoPath;
					Process.Start(new ProcessStartInfo(videoPath) { UseShellExecute = true });
					_lblStatusText.Text = "预览视频已合成并调用系统播放器打开。";
				}
			}
			catch (OperationCanceledException)
			{
				_lblStatusText.Text = "已取消手机预览生成。";
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, ex.Message, "手机预览失败");
			}
			finally
			{
				_isPreviewRendering = false;
				if (!_isPreviewPlaying)
				{
					_btnPlayPreview.Text = "▶ 实机播放";
					_btnPlayPreview.BackColor = AccentGreen;
				}
				_previewCts?.Dispose();
				_previewCts = null;
			}
		}

		private void PreviewSelectedVideo()
		{
			if (_grid.SelectedRows.Count == 0) return;
			if (_grid.SelectedRows[0].Tag is ScriptBatchItem item)
			{
				if (File.Exists(item.VideoOutputPath))
				{
					Process.Start(new ProcessStartInfo(item.VideoOutputPath) { UseShellExecute = true });
				}
				else if (File.Exists(item.AudioPath))
				{
					Process.Start(new ProcessStartInfo(item.AudioPath) { UseShellExecute = true });
				}
				else
				{
					MessageBox.Show(this, "该文案尚未生成视频或音频！请先点击【开始批量生产】。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
				}
			}
		}

		private void OpenOutputFolder()
		{
			string dir = _txtOutputDir.Text.Trim();
			if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
			{
				Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
			}
		}

		private void BrowseFootageFolder()
		{
			using var fbd = new FolderBrowserDialog { Description = "选择背景空镜/视频素材文件夹" };
			if (fbd.ShowDialog(this) == DialogResult.OK)
			{
				_txtFootageFolder.Text = fbd.SelectedPath;
			}
		}

		private void BrowseBgmFolder()
		{
			using var fbd = new FolderBrowserDialog
			{
				Description = "选择背景音乐文件夹（每条成片会随机选择其中一首）"
			};
			if (fbd.ShowDialog(this) == DialogResult.OK)
			{
				_txtBgmPath.Text = fbd.SelectedPath;
			}
		}

		private void BrowseOutputFolder()
		{
			using var fbd = new FolderBrowserDialog { Description = "选择成品视频输出保存目录" };
			if (fbd.ShowDialog(this) == DialogResult.OK)
			{
				_txtOutputDir.Text = fbd.SelectedPath;
			}
		}

		public Image GetOrLoadStickerImage(string path)
		{
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
			if (_stickerImageCache.TryGetValue(path, out var img)) return img;
			if (string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase)
				&& !_stickerPreviewFailed.Contains(path) && new FileInfo(path).Length > 3_000_000)
			{
				if (_stickerPreviewPending.Add(path)) _ = PrepareStickerPreviewAsync(path);
				return null;
			}
			try
			{
				var loaded = Image.FromFile(path);
				StartStickerAnimation(path, loaded);
				_stickerImageCache[path] = loaded;
				return loaded;
			}
			catch
			{
				return null;
			}
		}

		private void StartStickerAnimation(string path, Image image)
		{
			if (!ImageAnimator.CanAnimate(image)) return;
			EventHandler handler = (_, _) =>
			{
				if (IsHandleCreated && !IsDisposed && _previewCanvas != null && _previewCanvas.Visible)
					_previewCanvas.Invalidate();
			};
			_stickerAnimationHandlers[path] = handler;
			ImageAnimator.Animate(image, handler);
		}

		private async Task PrepareStickerPreviewAsync(string path)
		{
			byte[] bytes = await Task.Run(() =>
			{
				string proxyPath = Path.Combine(Path.GetTempPath(), "vbs_gif_preview_" + Guid.NewGuid().ToString("N") + ".gif");
				try
				{
					const string filter = "[0:v]fps=10,scale=360:-1:flags=fast_bilinear,split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse=alpha_threshold=128";
					var psi = new ProcessStartInfo
					{
						FileName = ScriptBatchComposer.FindFfmpegExe(),
						Arguments = $"-hide_banner -loglevel error -y -i {ScriptBatchComposer.QuoteArg(path)} -filter_complex {ScriptBatchComposer.QuoteArg(filter)} -loop 0 {ScriptBatchComposer.QuoteArg(proxyPath)}",
						UseShellExecute = false,
						CreateNoWindow = true
					};
					using var process = Process.Start(psi);
					if (process == null) return null;
					if (!process.WaitForExit(12000))
					{
						try { process.Kill(); } catch { }
						return null;
					}
					return process.ExitCode == 0 && File.Exists(proxyPath) ? File.ReadAllBytes(proxyPath) : null;
				}
				catch { return null; }
				finally { try { File.Delete(proxyPath); } catch { } }
			});

			if (IsDisposed) return;
			_stickerPreviewPending.Remove(path);
			if (bytes == null)
			{
				_stickerPreviewFailed.Add(path);
				_previewCanvas?.Invalidate();
				return;
			}
			try
			{
				var stream = new MemoryStream(bytes, writable: false);
				var image = Image.FromStream(stream);
				_stickerPreviewStreams[path] = stream;
				_stickerImageCache[path] = image;
				StartStickerAnimation(path, image);
				_previewCanvas?.Invalidate();
			}
			catch
			{
				_stickerPreviewFailed.Add(path);
			}
		}

		private Control BuildTitleSection()
		{
			var plan = _settings.ScriptTitlePlan ?? (_settings.ScriptTitlePlan = new MergeTitlePlan());
			var panel = new Panel { AutoSize = true, Width = 310, Margin = new Padding(0, 4, 0, 4) };
			var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
			var enabled = new CheckBox { Text = "启用独立视频标题", Checked = plan.Enabled, ForeColor = TextPrimary, AutoSize = true };
			enabled.CheckedChanged += (_, _) => { plan.Enabled = enabled.Checked; SaveSettings(); UpdatePreview(); };
			flow.Controls.Add(enabled);
			flow.Controls.Add(new Label { Text = "标题文字（可用 {文案标题}、{文案代码}）", ForeColor = TextMuted, AutoSize = true });
			var titleText = new TextBox { Width = 295, Height = 46, Multiline = true, BackColor = InputBg, ForeColor = TextPrimary, Text = plan.MainTitleTemplate ?? string.Empty };
			titleText.TextChanged += (_, _) => { plan.MainTitleTemplate = titleText.Text; SaveSettings(); UpdatePreview(); };
			flow.Controls.Add(titleText);
			flow.Controls.Add(new Label { Text = "副标题（可选）", ForeColor = TextMuted, AutoSize = true });
			var subText = new TextBox { Width = 295, BackColor = InputBg, ForeColor = TextPrimary, Text = plan.SubTitleTemplate ?? string.Empty };
			subText.TextChanged += (_, _) => { plan.SubTitleTemplate = subText.Text; SaveSettings(); UpdatePreview(); };
			flow.Controls.Add(subText);
			flow.Controls.Add(new Label { Text = "标题预设样式", ForeColor = TextMuted, AutoSize = true });
			var lightIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"cinematic_white", "youtube_bold_pop", "variety_cartoon", "mint_glass",
				"tech_glass", "red_alert", "traditional_chinese", "blockbuster_sans"
			};
			var styles = MergeTitleStyleCatalog.Styles.Where(style => lightIds.Contains(style.Id)).ToList();
			var styleBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 295, DropDownWidth = 540, BackColor = InputBg, ForeColor = TextPrimary };
			styleBox.Items.AddRange(styles.Select(style => (object)style.Name).ToArray());
			int styleIndex = styles.FindIndex(style => style.Id == plan.StyleId);
			styleBox.SelectedIndex = styleIndex >= 0 ? styleIndex : 0;
			styleBox.SelectedIndexChanged += (_, _) => { if (styleBox.SelectedIndex < 0) return; plan.StyleId = styles[styleBox.SelectedIndex].Id; SaveSettings(); UpdatePreview(); };
			flow.Controls.Add(styleBox);
			var positionRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			positionRow.Controls.Add(new Label { Text = "位置", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 5, 5, 0) });
			var positionBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, BackColor = InputBg, ForeColor = TextPrimary };
			positionBox.Items.AddRange(new object[] { "顶部", "居中偏上", "居中", "居中偏下", "底部" });
			positionBox.SelectedItem = positionBox.Items.Cast<string>().FirstOrDefault(value => value == plan.Position) ?? "居中偏上";
			positionBox.SelectedIndexChanged += (_, _) => { plan.Position = positionBox.SelectedItem?.ToString(); SaveSettings(); UpdatePreview(); };
			positionRow.Controls.Add(positionBox);
			flow.Controls.Add(positionRow);
			var sizeRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			sizeRow.Controls.Add(new Label { Text = "字号倍数", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 5, 5, 0) });
			var sizeInput = new NumericUpDown { DecimalPlaces = 2, Increment = 0.05m, Minimum = 0.20m, Maximum = 2.50m, Value = Math.Max(0.20m, Math.Min(2.50m, (decimal)plan.FontSizeScale)), Width = 70, BackColor = InputBg, ForeColor = TextPrimary };
			sizeInput.ValueChanged += (_, _) => { plan.FontSizeScale = (float)sizeInput.Value; SaveSettings(); UpdatePreview(); };
			sizeRow.Controls.Add(sizeInput);
			flow.Controls.Add(sizeRow);
			var durationRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			durationRow.Controls.Add(new Label { Text = "显示秒数 (0=全程)", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 5, 5, 0) });
			var durationInput = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5m, Minimum = 0, Maximum = 120, Value = Math.Max(0, Math.Min(120, (decimal)plan.DurationSeconds)), Width = 70, BackColor = InputBg, ForeColor = TextPrimary };
			durationInput.ValueChanged += (_, _) => { plan.DurationSeconds = (double)durationInput.Value; SaveSettings(); UpdatePreview(); };
			durationRow.Controls.Add(durationInput);
			flow.Controls.Add(durationRow);
			var offsetRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			offsetRow.Controls.Add(new Label { Text = "上下微调 px", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 5, 5, 0) });
			var offsetInput = new NumericUpDown { Minimum = -500, Maximum = 500, Value = Math.Max(-500, Math.Min(500, plan.CustomOffsetY)), Width = 70, BackColor = InputBg, ForeColor = TextPrimary };
			offsetInput.ValueChanged += (_, _) => { plan.CustomOffsetY = (int)offsetInput.Value; SaveSettings(); UpdatePreview(); };
			offsetRow.Controls.Add(offsetInput);
			flow.Controls.Add(offsetRow);
			flow.Controls.Add(new Label { Text = "标题仅使用本栏参数；字幕和水印设置互不影响。", ForeColor = TextMuted, AutoSize = true });
			panel.Controls.Add(flow);
			return panel;
		}

		private Control BuildGifStickerSection()
		{
			var pnl = new Panel { AutoSize = true, Width = 310, Margin = new Padding(0, 4, 0, 4) };
			var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };

			flow.Controls.Add(CreateSectionHeader("🎞️ GIF 动图贴纸 (多图叠加 · 可旋转 · 时间轴)"));

			// 操作按钮栏
			var btnRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 4) };
			var btnAdd = CreateButton("➕ 添加GIF", AccentBlue, Color.White, 90);
			btnAdd.Click += (_, _) =>
			{
				using var ofd = new OpenFileDialog
				{
					Title = "选择 GIF 动图贴纸",
					Filter = "GIF 动图与贴纸 (*.gif;*.webp;*.png)|*.gif;*.webp;*.png|所有文件 (*.*)|*.*",
					Multiselect = true
				};
				if (ofd.ShowDialog(this) == DialogResult.OK)
				{
					if (_settings.GifStickers == null) _settings.GifStickers = new List<GifStickerItem>();
					foreach (var file in ofd.FileNames)
					{
						var item = new GifStickerItem
						{
							Name = Path.GetFileName(file),
							FilePath = file,
							Enabled = true,
							XPercent = 50f,
							YPercent = 50f,
							ScalePercent = 25f,
							RotationAngle = 0f,
							OpacityPercent = 100,
							Loop = true,
							StartTimeSec = 0.0,
							DurationSec = 0.0
						};
						_settings.GifStickers.Add(item);
						_selectedSticker = item;
					}
					SaveSettings();
					RefreshStickerList();
					UpdatePreview();
				}
			};
			btnRow.Controls.Add(btnAdd);

			var btnDel = CreateButton("❌ 删除", CardBorder, TextPrimary, 70);
			btnDel.Click += (_, _) =>
			{
				if (_selectedSticker != null && _settings.GifStickers != null)
				{
					_settings.GifStickers.Remove(_selectedSticker);
					_selectedSticker = _settings.GifStickers.FirstOrDefault();
					SaveSettings();
					RefreshStickerList();
					UpdatePreview();
				}
			};
			btnRow.Controls.Add(btnDel);

			var btnToggle = CreateButton("👁️ 启用/停用", CardBorder, TextPrimary, 90);
			btnToggle.Click += (_, _) =>
			{
				if (_selectedSticker != null)
				{
					_selectedSticker.Enabled = !_selectedSticker.Enabled;
					SaveSettings();
					RefreshStickerList();
					UpdatePreview();
				}
			};
			btnRow.Controls.Add(btnToggle);
			flow.Controls.Add(btnRow);

			// 贴纸列表 ListBox
			_lstGifStickers = new ListBox
			{
				Width = 310,
				Height = 75,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.FixedSingle,
				Font = new Font("Microsoft YaHei UI", 8f)
			};
			_lstGifStickers.SelectedIndexChanged += (_, _) =>
			{
				if (_lstGifStickers.SelectedItem is GifStickerItem item)
				{
					_selectedSticker = item;
					SyncStickerDetailsFromModel();
					UpdatePreview();
				}
			};
			flow.Controls.Add(_lstGifStickers);

			// 贴纸细节属性面板
			_pnlStickerDetails = new Panel { AutoSize = true, Width = 310, Visible = false, Margin = new Padding(0, 4, 0, 0) };
			var dFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };

			// 1. 文件路径
			var pathRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_txtStickerPath = new TextBox { Width = 210, BackColor = InputBg, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle, ReadOnly = true };
			pathRow.Controls.Add(_txtStickerPath);
			var btnChangePath = CreateButton("更换...", AccentBlue, Color.White, 70);
			btnChangePath.Click += (_, _) =>
			{
				if (_selectedSticker == null) return;
				using var ofd = new OpenFileDialog { Title = "更换 GIF 文件", Filter = "GIF/贴纸 (*.gif;*.webp;*.png)|*.gif;*.webp;*.png|所有文件 (*.*)|*.*" };
				if (ofd.ShowDialog(this) == DialogResult.OK)
				{
					_selectedSticker.FilePath = ofd.FileName;
					_selectedSticker.Name = Path.GetFileName(ofd.FileName);
					_txtStickerPath.Text = ofd.FileName;
					SaveSettings();
					RefreshStickerList();
					UpdatePreview();
				}
			};
			pathRow.Controls.Add(btnChangePath);
			dFlow.Controls.Add(pathRow);

			// 2. 位置 X / Y
			_lblStickerX = new Label { Text = "↔️ 水平位置 (X): 50%", ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
			dFlow.Controls.Add(_lblStickerX);
			_trkStickerX = new TrackBar { Minimum = -30, Maximum = 130, Value = 50, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerX, val =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.XPercent = val;
				_lblStickerX.Text = $"↔️ 水平位置 (X): {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
			}, () => { SaveSettings(); RefreshStickerList(); });
			dFlow.Controls.Add(_trkStickerX);

			_lblStickerY = new Label { Text = "↕️ 垂直位置 (Y): 50%", ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
			dFlow.Controls.Add(_lblStickerY);
			_trkStickerY = new TrackBar { Minimum = -30, Maximum = 130, Value = 50, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerY, val =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.YPercent = val;
				_lblStickerY.Text = $"↕️ 垂直位置 (Y): {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
			}, () => { SaveSettings(); RefreshStickerList(); });
			dFlow.Controls.Add(_trkStickerY);

			// 快捷位置胶囊按钮
			var posShortcuts = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 4) };
			void AddPosBtn(string title, int px, int py, int w = 56)
			{
				var b = CreateButton(title, CardBorder, TextPrimary, w);
				b.Height = 22;
				b.Font = new Font("Microsoft YaHei UI", 7.8f);
				b.Click += (_, _) =>
				{
					if (_selectedSticker == null) return;
					_selectedSticker.XPercent = px;
					_selectedSticker.YPercent = py;
					_trkStickerX.Value = px;
					_trkStickerY.Value = py;
					_lblStickerX.Text = $"↔️ 水平位置 (X): {px}%";
					_lblStickerY.Text = $"↕️ 垂直位置 (Y): {py}%";
					SaveSettings();
					RefreshStickerList();
					UpdatePreview();
				};
				posShortcuts.Controls.Add(b);
			}
			AddPosBtn("🎯 居中", 50, 50, 58);
			AddPosBtn("↖ 左上", 18, 15);
			AddPosBtn("↗ 右上", 82, 15);
			AddPosBtn("↙ 左下", 18, 85);
			AddPosBtn("↘ 右下", 82, 85);
			dFlow.Controls.Add(posShortcuts);

			// 3. 缩放大小 (Scale)
			_lblStickerScale = new Label { Text = "🔍 缩放大小: 25%", ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
			dFlow.Controls.Add(_lblStickerScale);
			_trkStickerScale = new TrackBar { Minimum = 5, Maximum = 90, Value = 25, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerScale, val =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.ScalePercent = val;
				_lblStickerScale.Text = $"🔍 缩放大小: {val}%";
			}, () => { SaveSettings(); RefreshStickerList(); });
			dFlow.Controls.Add(_trkStickerScale);

			// 4. 旋转角度 (Rotation)
			var rotTitleRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			_lblStickerRotate = new Label { Text = "🔄 旋转角度: 0°", ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 6, 0) };
			rotTitleRow.Controls.Add(_lblStickerRotate);
			var btnResetRot = CreateButton("重置 0°", CardBorder, TextPrimary, 58);
			btnResetRot.Height = 20;
			btnResetRot.Font = new Font("Microsoft YaHei UI", 7.5f);
			btnResetRot.Click += (_, _) =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.RotationAngle = 0f;
				_trkStickerRotate.Value = 0;
				_lblStickerRotate.Text = "🔄 旋转角度: 0°";
				SaveSettings();
				RefreshStickerList();
				UpdatePreview();
			};
			rotTitleRow.Controls.Add(btnResetRot);
			dFlow.Controls.Add(rotTitleRow);

			_trkStickerRotate = new TrackBar { Minimum = -180, Maximum = 180, Value = 0, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerRotate, val =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.RotationAngle = val;
				_lblStickerRotate.Text = $"🔄 旋转角度: {val}°";
			}, () => { SaveSettings(); RefreshStickerList(); });
			dFlow.Controls.Add(_trkStickerRotate);

			// 5. 出现时间与持续时长 (Timing)
			var timeRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 4, 0, 4) };
			timeRow.Controls.Add(new Label { Text = "⏱️ 起始(秒): ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 4, 2, 0) });
			_numStickerStart = new NumericUpDown
			{
				DecimalPlaces = 1,
				Increment = 0.5m,
				Minimum = 0,
				Maximum = 999,
				Value = 0,
				Width = 60,
				BackColor = InputBg,
				ForeColor = TextPrimary
			};
			_numStickerStart.ValueChanged += (_, _) =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.StartTimeSec = (double)_numStickerStart.Value;
				SaveSettings();
				RefreshStickerList();
			};
			timeRow.Controls.Add(_numStickerStart);

			timeRow.Controls.Add(new Label { Text = " ⏳ 时长(秒): ", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(4, 4, 2, 0) });
			_numStickerDuration = new NumericUpDown
			{
				DecimalPlaces = 1,
				Increment = 0.5m,
				Minimum = 0,
				Maximum = 999,
				Value = 0,
				Width = 60,
				BackColor = InputBg,
				ForeColor = TextPrimary
			};
			_numStickerDuration.ValueChanged += (_, _) =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.DurationSec = (double)_numStickerDuration.Value;
				SaveSettings();
				RefreshStickerList();
			};
			timeRow.Controls.Add(_numStickerDuration);
			dFlow.Controls.Add(timeRow);

			dFlow.Controls.Add(new Label { Text = "💡 持续时长设为 0 表示全程显示直到视频结束。", ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 7.5f), AutoSize = true, Margin = new Padding(0, 0, 0, 4) });

			// 贴纸帧动画和整张贴纸的运动轨迹分开控制。
			var motionRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 6, 0, 3) };
			motionRow.Controls.Add(new Label { Text = "飞行轨迹:", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 5, 3, 0) });
			_cboStickerMotion = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = InputBg, ForeColor = TextPrimary, FlatStyle = FlatStyle.Flat };
			_cboStickerMotion.Items.AddRange(new object[] { "固定位置", "从下向上飞", "从左向右飞", "从右向左飞", "自定义起终点" });
			_cboStickerMotion.SelectedIndexChanged += (_, _) =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				int style = _cboStickerMotion.SelectedIndex;
				_selectedSticker.MotionStyle = style;
				if (style == 1) { _selectedSticker.XPercent = 50; _selectedSticker.YPercent = 108; _selectedSticker.EndXPercent = 50; _selectedSticker.EndYPercent = 20; _selectedSticker.MotionDurationSec = 3; }
				if (style == 2) { _selectedSticker.XPercent = -20; _selectedSticker.YPercent = 45; _selectedSticker.EndXPercent = 120; _selectedSticker.EndYPercent = 35; _selectedSticker.MotionDurationSec = 4; }
				if (style == 3) { _selectedSticker.XPercent = 120; _selectedSticker.YPercent = 45; _selectedSticker.EndXPercent = -20; _selectedSticker.EndYPercent = 35; _selectedSticker.MotionDurationSec = 4; }
				SyncStickerDetailsFromModel();
				SaveSettings();
				RefreshStickerList();
				_previewCanvas?.PlaySelectedStickerMotion();
			};
			motionRow.Controls.Add(_cboStickerMotion);
			dFlow.Controls.Add(motionRow);

			_pnlStickerMotionParams = new Panel { AutoSize = true, Width = 310, Margin = new Padding(0, 0, 0, 6) };
			var motionFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
			_lblStickerStartX = new Label { Text = "起点 X: 50%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
			motionFlow.Controls.Add(_lblStickerStartX);
			_trkStickerStartX = new TrackBar { Minimum = -30, Maximum = 130, Value = 50, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerStartX, val =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				_selectedSticker.XPercent = val;
				_lblStickerStartX.Text = $"起点 X: {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
				SyncStickerDetailsFromModel();
			}, () => { SaveSettings(); RefreshStickerList(); });
			motionFlow.Controls.Add(_trkStickerStartX);
			_lblStickerStartY = new Label { Text = "起点 Y: 50%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
			motionFlow.Controls.Add(_lblStickerStartY);
			_trkStickerStartY = new TrackBar { Minimum = -30, Maximum = 130, Value = 50, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerStartY, val =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				_selectedSticker.YPercent = val;
				_lblStickerStartY.Text = $"起点 Y: {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
				SyncStickerDetailsFromModel();
			}, () => { SaveSettings(); RefreshStickerList(); });
			motionFlow.Controls.Add(_trkStickerStartY);
			_lblStickerEndX = new Label { Text = "终点 X: 50%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
			motionFlow.Controls.Add(_lblStickerEndX);
			_trkStickerEndX = new TrackBar { Minimum = -30, Maximum = 130, Value = 50, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerEndX, val =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				_selectedSticker.EndXPercent = val;
				_lblStickerEndX.Text = $"终点 X: {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
			}, () => { SaveSettings(); RefreshStickerList(); });
			motionFlow.Controls.Add(_trkStickerEndX);
			_lblStickerEndY = new Label { Text = "终点 Y: 20%", ForeColor = TextPrimary, AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
			motionFlow.Controls.Add(_lblStickerEndY);
			_trkStickerEndY = new TrackBar { Minimum = -30, Maximum = 130, Value = 20, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerEndY, val =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				_selectedSticker.EndYPercent = val;
				_lblStickerEndY.Text = $"终点 Y: {val}%";
				_previewCanvas?.StopSelectedStickerMotion();
			}, () => { SaveSettings(); RefreshStickerList(); });
			motionFlow.Controls.Add(_trkStickerEndY);
			var moveTimeRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
			moveTimeRow.Controls.Add(new Label { Text = "飞行用时(秒):", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 5, 2, 0) });
			_numStickerMoveDuration = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5m, Minimum = 0.1m, Maximum = 999, Value = 3, Width = 65, BackColor = InputBg, ForeColor = TextPrimary };
			_numStickerMoveDuration.ValueChanged += (_, _) =>
			{
				if (_isSyncingStickerDetails || _selectedSticker == null) return;
				_selectedSticker.MotionDurationSec = (double)_numStickerMoveDuration.Value;
				SaveSettings();
				RefreshStickerList();
			};
			moveTimeRow.Controls.Add(_numStickerMoveDuration);
			var btnReplayMotion = CreateButton("▶ 重播飞行", AccentBlue, Color.White, 96);
			btnReplayMotion.Click += (_, _) => _previewCanvas?.PlaySelectedStickerMotion();
			moveTimeRow.Controls.Add(btnReplayMotion);
			motionFlow.Controls.Add(moveTimeRow);
			motionFlow.Controls.Add(new Label { Text = "拖动预览中的贴纸设起点，拖动橙色圆点设终点；滑块可微调画面外坐标。", ForeColor = TextMuted, AutoSize = true, Margin = new Padding(0, 2, 0, 0) });
			_pnlStickerMotionParams.Controls.Add(motionFlow);
			dFlow.Controls.Add(_pnlStickerMotionParams);

			// 6. 不透明度与循环播放
			var opRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 0) };
			_lblStickerOpacity = new Label { Text = "🌓 不透明度: 100%", ForeColor = TextPrimary, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 6, 0) };
			opRow.Controls.Add(_lblStickerOpacity);
			_chkStickerLoop = new CheckBox { Text = "🔁 循环播放", ForeColor = TextPrimary, AutoSize = true, Checked = true, Margin = new Padding(10, 2, 0, 0) };
			_chkStickerLoop.CheckedChanged += (_, _) =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.Loop = _chkStickerLoop.Checked;
				SaveSettings();
			};
			opRow.Controls.Add(_chkStickerLoop);
			dFlow.Controls.Add(opRow);

			_trkStickerOpacity = new TrackBar { Minimum = 10, Maximum = 100, Value = 100, Width = 310, Height = 26, TickStyle = TickStyle.None };
			WireLiveTrackBar(_trkStickerOpacity, val =>
			{
				if (_selectedSticker == null) return;
				_selectedSticker.OpacityPercent = val;
				_lblStickerOpacity.Text = $"🌓 不透明度: {val}%";
			}, () => { SaveSettings(); });
			dFlow.Controls.Add(_trkStickerOpacity);

			_pnlStickerDetails.Controls.Add(dFlow);
			flow.Controls.Add(_pnlStickerDetails);

			pnl.Controls.Add(flow);
			RefreshStickerList();
			return pnl;
		}

		private void RefreshStickerList()
		{
			if (_lstGifStickers == null) return;
			_lstGifStickers.BeginUpdate();
			_lstGifStickers.Items.Clear();
			if (_settings.GifStickers != null)
			{
				foreach (var stk in _settings.GifStickers)
				{
					_lstGifStickers.Items.Add(stk);
				}
			}
			if (_selectedSticker != null && _settings.GifStickers != null && _settings.GifStickers.Contains(_selectedSticker))
			{
				_lstGifStickers.SelectedItem = _selectedSticker;
			}
			else if (_settings.GifStickers != null && _settings.GifStickers.Count > 0)
			{
				_selectedSticker = _settings.GifStickers[0];
				_lstGifStickers.SelectedItem = _selectedSticker;
			}
			else
			{
				_selectedSticker = null;
			}
			_lstGifStickers.EndUpdate();
			SyncStickerDetailsFromModel();
		}

		private void SyncStickerDetailsFromModel()
		{
			if (_pnlStickerDetails == null) return;
			if (_selectedSticker == null)
			{
				_pnlStickerDetails.Visible = false;
				return;
			}
			_pnlStickerDetails.Visible = true;
			_isSyncingStickerDetails = true;
			try
			{
				_txtStickerPath.Text = _selectedSticker.FilePath;
				_trkStickerX.Value = Math.Max(-30, Math.Min(130, (int)Math.Round(_selectedSticker.XPercent)));
				_lblStickerX.Text = $"↔️ 起点 X: {_trkStickerX.Value}%";
				_trkStickerY.Value = Math.Max(-30, Math.Min(130, (int)Math.Round(_selectedSticker.YPercent)));
				_lblStickerY.Text = $"↕️ 起点 Y: {_trkStickerY.Value}%";
				_trkStickerStartX.Value = _trkStickerX.Value;
				_lblStickerStartX.Text = $"起点 X: {_trkStickerStartX.Value}%";
				_trkStickerStartY.Value = _trkStickerY.Value;
				_lblStickerStartY.Text = $"起点 Y: {_trkStickerStartY.Value}%";
				_trkStickerScale.Value = Math.Max(5, Math.Min(90, (int)Math.Round(_selectedSticker.ScalePercent)));
				_lblStickerScale.Text = $"🔍 缩放大小: {_trkStickerScale.Value}%";
				_trkStickerRotate.Value = Math.Max(-180, Math.Min(180, (int)Math.Round(_selectedSticker.RotationAngle)));
				_lblStickerRotate.Text = $"🔄 旋转角度: {_trkStickerRotate.Value}°";
				_numStickerStart.Value = Math.Max(_numStickerStart.Minimum, Math.Min(_numStickerStart.Maximum, (decimal)Math.Max(0, _selectedSticker.StartTimeSec)));
				_numStickerDuration.Value = Math.Max(_numStickerDuration.Minimum, Math.Min(_numStickerDuration.Maximum, (decimal)Math.Max(0, _selectedSticker.DurationSec)));
				_trkStickerOpacity.Value = Math.Max(10, Math.Min(100, _selectedSticker.OpacityPercent));
				_lblStickerOpacity.Text = $"🌓 不透明度: {_trkStickerOpacity.Value}%";
				_chkStickerLoop.Checked = _selectedSticker.Loop;
				_cboStickerMotion.SelectedIndex = Math.Max(0, Math.Min(4, _selectedSticker.MotionStyle));
				_pnlStickerMotionParams.Visible = _selectedSticker.MotionStyle != 0;
				_trkStickerEndX.Value = Math.Max(-30, Math.Min(130, (int)Math.Round(_selectedSticker.EndXPercent)));
				_lblStickerEndX.Text = $"终点 X: {_trkStickerEndX.Value}%";
				_trkStickerEndY.Value = Math.Max(-30, Math.Min(130, (int)Math.Round(_selectedSticker.EndYPercent)));
				_lblStickerEndY.Text = $"终点 Y: {_trkStickerEndY.Value}%";
				_numStickerMoveDuration.Value = Math.Max(_numStickerMoveDuration.Minimum, Math.Min(_numStickerMoveDuration.Maximum, (decimal)Math.Max(0.1, _selectedSticker.MotionDurationSec)));
			}
			finally
			{
				_isSyncingStickerDetails = false;
			}
		}

		private static Label CreateSectionHeader(string text)
		{
			return new Label
			{
				Text = text,
				Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
				ForeColor = AccentYellow,
				AutoSize = true,
				Margin = new Padding(0, 8, 0, 4)
			};
		}

		private static Panel CreateCollapsibleCard(string title, Control contentControl, bool defaultExpanded = true)
		{
			var card = new Panel
			{
				Width = 310,
				Margin = new Padding(0, 0, 0, 8),
				BackColor = Color.FromArgb(20, 27, 40)
			};

			var header = new Panel
			{
				Dock = DockStyle.Top,
				Height = 36,
				BackColor = defaultExpanded ? Color.FromArgb(30, 42, 64) : Color.FromArgb(24, 34, 52),
				Cursor = Cursors.Hand,
				Padding = new Padding(8, 0, 8, 0)
			};

			var lblToggle = new Label
			{
				Text = defaultExpanded ? "▲ 收起" : "▼ 展开",
				ForeColor = defaultExpanded ? AccentBlue : TextMuted,
				Font = new Font("Microsoft YaHei UI", 8.5f),
				AutoSize = false,
				Dock = DockStyle.Right,
				Width = 65,
				Height = 36,
				TextAlign = ContentAlignment.MiddleRight,
				Cursor = Cursors.Hand
			};

			var lblTitle = new Label
			{
				Text = title,
				ForeColor = Color.White,
				Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
				AutoSize = false,
				Dock = DockStyle.Fill,
				Height = 36,
				TextAlign = ContentAlignment.MiddleLeft,
				Cursor = Cursors.Hand
			};

			header.Controls.Add(lblTitle);
			header.Controls.Add(lblToggle);

			contentControl.Dock = DockStyle.Top;
			contentControl.Visible = defaultExpanded;
			contentControl.Padding = new Padding(4, 4, 4, 6);

			void UpdateCardHeight()
			{
				if (contentControl.Visible)
				{
					contentControl.PerformLayout();
					int ch = contentControl.PreferredSize.Height;
					contentControl.Height = ch;
					card.Height = header.Height + ch + 8;
				}
				else
				{
					card.Height = header.Height;
				}
			}

			void Toggle()
			{
				contentControl.Visible = !contentControl.Visible;
				lblToggle.Text = contentControl.Visible ? "▲ 收起" : "▼ 展开";
				lblToggle.ForeColor = contentControl.Visible ? AccentBlue : TextMuted;
				header.BackColor = contentControl.Visible ? Color.FromArgb(30, 42, 64) : Color.FromArgb(24, 34, 52);
				UpdateCardHeight();
			}

			header.Click += (_, _) => Toggle();
			lblTitle.Click += (_, _) => Toggle();
			lblToggle.Click += (_, _) => Toggle();

			header.MouseEnter += (_, _) => header.BackColor = Color.FromArgb(42, 58, 86);
			lblTitle.MouseEnter += (_, _) => header.BackColor = Color.FromArgb(42, 58, 86);
			lblToggle.MouseEnter += (_, _) => header.BackColor = Color.FromArgb(42, 58, 86);

			header.MouseLeave += (_, _) => header.BackColor = contentControl.Visible ? Color.FromArgb(30, 42, 64) : Color.FromArgb(24, 34, 52);
			lblTitle.MouseLeave += (_, _) => header.BackColor = contentControl.Visible ? Color.FromArgb(30, 42, 64) : Color.FromArgb(24, 34, 52);
			lblToggle.MouseLeave += (_, _) => header.BackColor = contentControl.Visible ? Color.FromArgb(30, 42, 64) : Color.FromArgb(24, 34, 52);

			contentControl.SizeChanged += (_, _) => UpdateCardHeight();

			card.Controls.Add(contentControl);
			card.Controls.Add(header);

			UpdateCardHeight();
			return card;
		}

		private static Label CreateLabel(string text)
		{
			return new Label
			{
				Text = text,
				ForeColor = TextMuted,
				AutoSize = true,
				Margin = new Padding(0, 3, 0, 2)
			};
		}

		private static Panel CreateSpacer()
		{
			return new Panel
			{
				Height = 1,
				Width = 310,
				BackColor = CardBorder,
				Margin = new Padding(0, 6, 0, 6)
			};
		}

		private static Button CreateButton(string text, Color bg, Color fg, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 30,
				BackColor = bg,
				ForeColor = fg,
				FlatStyle = FlatStyle.Flat,
				Cursor = Cursors.Hand,
				Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular),
				Margin = new Padding(0, 0, 5, 0)
			};
			btn.FlatAppearance.BorderSize = 0;
			return btn;
		}

		// 实时预览视窗自定义控件
		private sealed class PreviewCanvasBox : Control
		{
			private readonly ScriptBatchStudioPanel _panel;
			private Image _scaledBackgroundSource;
			private Bitmap _scaledBackground;
			private Size _scaledBackgroundSize;
			private Bitmap _watermarkLayer;
			private Bitmap _scaledWatermark;
			private Size _scaledWatermarkSize;
			private Point _scaledWatermarkOffset;
			private string _watermarkCacheKey;
			private Bitmap _titleLayer;
			private Bitmap _scaledTitle;
			private Size _scaledTitleSize;
			private Point _scaledTitleOffset;
			private string _titleCacheKey;
			private readonly System.Windows.Forms.Timer _subtitlePreviewTimer;
			private readonly Stopwatch _subtitlePreviewClock = Stopwatch.StartNew();
			private readonly Stopwatch _motionPreviewClock = new Stopwatch();
			private bool _isMotionPreviewPlaying;
			private bool _isDraggingSticker = false;
			private bool _isDraggingMotionEnd = false;
			private bool _isRotatingSticker = false;
			private GifStickerItem _activeSticker = null;
			private Rectangle _lastScreenRect;

			public PreviewCanvasBox(ScriptBatchStudioPanel panel)
			{
				_panel = panel;
				SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
				_subtitlePreviewTimer = new System.Windows.Forms.Timer { Interval = 100 };
				_subtitlePreviewTimer.Tick += (_, _) =>
				{
					if (_isMotionPreviewPlaying && _panel._selectedSticker != null
						&& _motionPreviewClock.Elapsed.TotalSeconds > _panel._selectedSticker.MotionDurationSec + 1.0)
						_isMotionPreviewPlaying = false;
					if (Visible) Invalidate();
				};
				_subtitlePreviewTimer.Start();
			}

			protected override void OnVisibleChanged(EventArgs e)
			{
				base.OnVisibleChanged(e);
				if (_subtitlePreviewTimer != null) _subtitlePreviewTimer.Enabled = Visible;
			}

			public void PlaySelectedStickerMotion()
			{
				if (_panel._selectedSticker == null || _panel._selectedSticker.MotionStyle == 0) return;
				_isMotionPreviewPlaying = true;
				_motionPreviewClock.Restart();
				Invalidate();
			}

			public void StopSelectedStickerMotion()
			{
				_isMotionPreviewPlaying = false;
				Invalidate();
			}

			private void GetPreviewStickerPosition(GifStickerItem sticker, out float xPercent, out float yPercent)
			{
				if (_isMotionPreviewPlaying && sticker == _panel._selectedSticker)
					GifStickerMotion.Evaluate(sticker, sticker.StartTimeSec + _motionPreviewClock.Elapsed.TotalSeconds, out xPercent, out yPercent);
				else
				{
					xPercent = sticker.XPercent;
					yPercent = sticker.YPercent;
				}
			}

			private void DrawBrightPhrasePreview(Graphics g, string text, Font font,
				int screenX, int screenW, float centerY, float shiftX)
			{
				var phrases = ScriptBatchComposer.SplitBrightPhrases(text);
				if (phrases.Count == 0) return;
				string phrase = phrases[(int)(_subtitlePreviewClock.Elapsed.TotalSeconds / 1.5) % phrases.Count];
				string wrapped = ScriptBatchComposer.WrapToShortLines(phrase, 18);
				string[] lines = wrapped.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
				float scale = screenW / 1080f;
				float lineHeight = font.GetHeight(g) * 1.12f;
				float y = centerY - lines.Length * lineHeight / 2f;
				var settings = _panel._settings;
				Color main = ScriptBatchSettings.ParseToColor(settings.SubtitleColorHex, Color.White);
				Color accent = ScriptBatchSettings.ParseToColor(settings.SubtitleHighlightTextColorHex, Color.Gold);
				Color edge = ScriptBatchSettings.ParseToColor(settings.SubtitleStrokeColorHex, Color.FromArgb(146, 115, 75));
				Color shadow = ScriptBatchSettings.ParseToColor(settings.SubtitleShadowColorHex, Color.FromArgb(198, 165, 120));
				int opacity = Math.Max(0, Math.Min(255, (int)Math.Round(settings.SubtitleTextOpacity * 2.55)));
				bool firstWord = true;
				using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
				if (settings.SubtitleBorderStyle == 3)
				{
					float padding = Math.Max(10f * scale, font.Size * 0.18f);
					Color panel = ScriptBatchSettings.ParseToColor(settings.SubtitleScrollPanelColorHex, Color.FromArgb(248, 243, 230));
					int panelOpacity = Math.Max(0, Math.Min(255, (int)Math.Round(settings.SubtitleScrollPanelOpacity * 2.55)));
					using var brush = new SolidBrush(Color.FromArgb(panelOpacity, panel));
					for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
					{
						float lineWidth = g.MeasureString(lines[lineIndex], font, PointF.Empty, format).Width;
						var box = new RectangleF(screenX + (screenW - lineWidth) / 2f + shiftX - padding,
							y + lineIndex * lineHeight - padding, lineWidth + padding * 2f, lineHeight + padding * 2f);
						g.FillRectangle(brush, box);
					}
				}
				foreach (string line in lines)
				{
					string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
					float space = g.MeasureString(" ", font, PointF.Empty, format).Width;
					float rowWidth = words.Sum(word => g.MeasureString(word, font, PointF.Empty, format).Width) + Math.Max(0, words.Length - 1) * space;
					float x = screenX + (screenW - rowWidth) / 2f + shiftX;
					foreach (string word in words)
					{
						using var path = new GraphicsPath();
						path.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(x, y), format);
						if (settings.SubtitleGlowBlur > 0)
						{
							using var glowPen = new Pen(Color.FromArgb(38, shadow), Math.Max(2f, settings.SubtitleGlowBlur * scale * 2.2f)) { LineJoin = LineJoin.Round };
							g.DrawPath(glowPen, path);
						}
						if (settings.SubtitleShadowDepth > 0)
						{
							using var shadowPath = (GraphicsPath)path.Clone();
							using var matrix = new Matrix();
							matrix.Translate(settings.SubtitleShadowDepth * scale, settings.SubtitleShadowDepth * scale);
							shadowPath.Transform(matrix);
							using var shadowBrush = new SolidBrush(shadow);
							g.FillPath(shadowBrush, shadowPath);
						}
						if (settings.SubtitleStrokeWidth > 0)
						{
							using var pen = new Pen(edge, Math.Max(0.5f, settings.SubtitleStrokeWidth * scale * 2f)) { LineJoin = LineJoin.Round };
							g.DrawPath(pen, path);
						}
						using var fill = new SolidBrush(Color.FromArgb(opacity, firstWord ? accent : main));
						g.FillPath(fill, path);
						x += g.MeasureString(word, font, PointF.Empty, format).Width + space;
						firstWord = false;
					}
					y += lineHeight;
				}
			}

			private void DrawScrollingSubtitlePreview(Graphics g, string text, SubtitlePreset preset, Font font,
				int screenX, int screenY, int screenW, int screenH, float baseline, float shiftX)
			{
				var lines = ScriptBatchComposer.SplitScrollText(text, 22).Take(40).ToList();
				if (lines.Count == 0) return;
				float lineHeight = font.GetHeight(g) * 1.24f;
				if (_panel._settings.SubtitleScrollPanelEnabled)
				{
					int visibleSlots = Math.Min(7, lines.Count);
					var panel = new RectangleF(screenX + screenW * 0.045f + shiftX,
						baseline - (visibleSlots - 0.5f) * lineHeight, screenW * 0.91f, (visibleSlots + 0.5f) * lineHeight);
					Color panelColor = ScriptBatchSettings.ParseToColor(_panel._settings.SubtitleScrollPanelColorHex, Color.FromArgb(234, 230, 223));
					int panelAlpha = Math.Max(0, Math.Min(255, (int)Math.Round(_panel._settings.SubtitleScrollPanelOpacity * 2.55)));
					using var panelBrush = new SolidBrush(Color.FromArgb(panelAlpha, panelColor));
					g.FillRectangle(panelBrush, panel);
				}
				double cycleSeconds = lines.Count * 0.85 + 1.0;
				double previewSeconds = _subtitlePreviewClock.Elapsed.TotalSeconds % cycleSeconds;
				int current = Math.Min(lines.Count - 1, (int)(previewSeconds / 0.85));
				float progress = (float)Math.Min(1.0, Math.Max(0.0, (previewSeconds - current * 0.85) / 0.36));
				using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
				for (int i = Math.Max(0, current - 6); i <= current; i++)
				{
					float y = baseline - (current - i) * lineHeight - progress * lineHeight + (i == current ? lineHeight : 0);
					int alpha = i == current - 6 ? 140 : 255;
					var rect = new RectangleF(screenX + screenW * 0.045f + shiftX,
							y - lineHeight / 2f, screenW * 0.91f, lineHeight);
					if (preset.PreviewShadowColor != Color.Transparent)
					{
						using var shadowPath = new GraphicsPath();
						shadowPath.AddString(lines[i], font.FontFamily, (int)font.Style, font.Size, rect, format);
						using var translation = new Matrix();
						translation.Translate(preset.ShadowDepth * screenW / 1080f, preset.ShadowDepth * screenW / 1080f);
						shadowPath.Transform(translation);
						using var shadowBrush = new SolidBrush(Color.FromArgb(Math.Min(alpha, preset.PreviewShadowColor.A), preset.PreviewShadowColor));
						g.FillPath(shadowBrush, shadowPath);
					}
					using var textPath = new GraphicsPath();
					textPath.AddString(lines[i], font.FontFamily, (int)font.Style, font.Size, rect, format);
					if (preset.OutlineWidth > 0 && preset.PreviewStrokeColor != Color.Transparent)
					{
						using var strokePen = new Pen(preset.PreviewStrokeColor, preset.OutlineWidth * screenW / 1080f * 2f) { LineJoin = LineJoin.Round };
						g.DrawPath(strokePen, textPath);
					}
					using var brush = new SolidBrush(Color.FromArgb(alpha, preset.PreviewTextColor));
					g.FillPath(brush, textPath);
				}
			}

			protected override void Dispose(bool disposing)
			{
				if (disposing)
				{
					_subtitlePreviewTimer?.Dispose();
					_scaledBackground?.Dispose();
					_scaledWatermark?.Dispose();
					_watermarkLayer?.Dispose();
					_scaledTitle?.Dispose();
					_titleLayer?.Dispose();
				}
				base.Dispose(disposing);
			}

			private void DrawCachedWatermark(Graphics graphics, Rectangle screenRect)
			{
				var settings = _panel._settings;
				if (!settings.WatermarkEnabled) return;

				string imagePath = settings.WatermarkImagePath ?? string.Empty;
				string imageVersion = File.Exists(imagePath)
					? File.GetLastWriteTimeUtc(imagePath).Ticks.ToString() : string.Empty;
				string key = string.Join("\u001f", new[]
				{
					settings.CanvasWidth.ToString(), settings.CanvasHeight.ToString(),
					settings.WatermarkType.ToString(), settings.WatermarkText ?? string.Empty,
					settings.WatermarkFontFamily ?? string.Empty, settings.WatermarkTextColorHex ?? string.Empty,
					settings.WatermarkTextOpacity.ToString(), settings.WatermarkFontSize.ToString(),
					imagePath, imageVersion, settings.WatermarkImageScalePercent.ToString(),
					settings.WatermarkImageOpacity.ToString(), settings.WatermarkPosition.ToString(),
					settings.WatermarkOffsetX.ToString(), settings.WatermarkOffsetY.ToString()
				});
				if (key != _watermarkCacheKey)
				{
					var layer = ScriptBatchComposer.CreateWatermarkLayer(settings, settings.CanvasWidth, settings.CanvasHeight);
					_watermarkLayer?.Dispose();
					_watermarkLayer = layer;
					_scaledWatermark?.Dispose();
					_scaledWatermark = null;
					_scaledWatermarkSize = Size.Empty;
					_watermarkCacheKey = key;
				}
				if (_watermarkLayer == null) return;
				if (_scaledWatermarkSize != screenRect.Size)
				{
					using var scaled = new Bitmap(screenRect.Width, screenRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
					using (var scaleGraphics = Graphics.FromImage(scaled))
					{
						scaleGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
						scaleGraphics.DrawImage(_watermarkLayer, new Rectangle(Point.Empty, scaled.Size));
					}
					var bounds = FindAlphaBounds(scaled);
					_scaledWatermark?.Dispose();
					_scaledWatermark = bounds.IsEmpty ? null : scaled.Clone(bounds, scaled.PixelFormat);
					_scaledWatermarkOffset = bounds.Location;
					_scaledWatermarkSize = screenRect.Size;
				}
				if (_scaledWatermark != null)
					graphics.DrawImageUnscaled(_scaledWatermark, screenRect.X + _scaledWatermarkOffset.X, screenRect.Y + _scaledWatermarkOffset.Y);
			}

			private static Rectangle FindAlphaBounds(Bitmap image)
			{
				var full = new Rectangle(Point.Empty, image.Size);
				var data = image.LockBits(full, System.Drawing.Imaging.ImageLockMode.ReadOnly, image.PixelFormat);
				try
				{
					int stride = Math.Abs(data.Stride);
					var pixels = new byte[stride * image.Height];
					System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
					int left = image.Width, top = image.Height, right = -1, bottom = -1;
					for (int y = 0; y < image.Height; y++)
					{
						for (int x = 0; x < image.Width; x++)
						{
							if (pixels[y * stride + x * 4 + 3] == 0) continue;
							left = Math.Min(left, x);
							top = Math.Min(top, y);
							right = Math.Max(right, x);
							bottom = Math.Max(bottom, y);
						}
					}
					return right < left ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
				}
				finally { image.UnlockBits(data); }
			}

			private void DrawCachedTitle(Graphics graphics, Rectangle screenRect)
			{
				var plan = _panel._settings.ScriptTitlePlan;
				if (plan?.Enabled != true) return;
				var item = _panel._grid?.SelectedRows.Count > 0 ? _panel._grid.SelectedRows[0].Tag as ScriptBatchItem : null;
				string titleText = ScriptBatchComposer.ResolveScriptTitleText(plan.MainTitleTemplate, item);
				if (string.IsNullOrWhiteSpace(titleText)) return;
				string key = string.Join("\u001f", new[]
				{
				_panel._settings.CanvasWidth.ToString(), _panel._settings.CanvasHeight.ToString(),
					titleText, plan.SubTitleTemplate ?? string.Empty, plan.StyleId ?? string.Empty,
					plan.Position ?? string.Empty, plan.FontSizeScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
					plan.CustomOffsetY.ToString()
				});
				if (key != _titleCacheKey)
				{
					var layer = MergeTitleStyleCatalog.RenderTitleBitmap(plan,
						_panel._settings.CanvasWidth, _panel._settings.CanvasHeight, titleText, plan.SubTitleTemplate ?? string.Empty);
					_titleLayer?.Dispose();
					_titleLayer = layer;
					_scaledTitle?.Dispose();
					_scaledTitle = null;
					_scaledTitleSize = Size.Empty;
					_titleCacheKey = key;
				}
				if (_titleLayer == null) return;
				if (_scaledTitleSize != screenRect.Size)
				{
					using var scaled = new Bitmap(screenRect.Width, screenRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
					using (var scaleGraphics = Graphics.FromImage(scaled))
					{
						scaleGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
						scaleGraphics.DrawImage(_titleLayer, new Rectangle(Point.Empty, scaled.Size));
					}
					var bounds = FindAlphaBounds(scaled);
					_scaledTitle?.Dispose();
					_scaledTitle = bounds.IsEmpty ? null : scaled.Clone(bounds, scaled.PixelFormat);
					_scaledTitleOffset = bounds.Location;
					_scaledTitleSize = screenRect.Size;
				}
				if (_scaledTitle != null)
					graphics.DrawImageUnscaled(_scaledTitle, screenRect.X + _scaledTitleOffset.X, screenRect.Y + _scaledTitleOffset.Y);
			}

			protected override void OnPaint(PaintEventArgs e)
			{
				base.OnPaint(e);
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.InterpolationMode = InterpolationMode.HighQualityBicubic;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

				int clientW = ClientSize.Width;
				int clientH = ClientSize.Height;
				if (clientW <= 30 || clientH <= 30) return;

				bool isVertical = _panel._settings.CanvasHeight >= _panel._settings.CanvasWidth;
				float targetAspect = isVertical ? (9f / 16f) : (16f / 9f);

				// 外围预留舒适呼吸留白 (上下 20px / 左右 16px，彻底消除贴边和被遮挡感)
				int padH = 16;
				int padV = 20;
				int availW = Math.Max(20, clientW - padH * 2);
				int availH = Math.Max(20, clientH - padV * 2);

				// 手机外壳边框厚度 (左右各 8px，上 12px，下 15px)
				int bezelSide = isVertical ? Math.Max(7, (int)(availW * 0.024f)) : 10;
				int bezelTop = isVertical ? Math.Max(12, (int)(availH * 0.024f)) : 8;
				int bezelBottom = isVertical ? Math.Max(15, (int)(availH * 0.026f)) : 8;

				int maxScreenW = availW - bezelSide * 2;
				int maxScreenH = availH - bezelTop - bezelBottom;

				int screenW, screenH;
				if ((float)maxScreenW / maxScreenH > targetAspect)
				{
					// 容器更宽：高度撑满，宽度严格按 9:16 计算
					screenH = maxScreenH;
					screenW = (int)Math.Round(screenH * targetAspect);
				}
				else
				{
					// 容器更高：宽度撑满，高度严格按 9:16 计算
					screenW = maxScreenW;
					screenH = (int)Math.Round(screenW / targetAspect);
				}

				// 安全兜底防护：严禁超出可用视窗
				if (screenH > maxScreenH)
				{
					screenH = maxScreenH;
					screenW = (int)Math.Round(screenH * targetAspect);
				}
				if (screenW > maxScreenW)
				{
					screenW = maxScreenW;
					screenH = (int)Math.Round(screenW / targetAspect);
				}

				int phoneW = screenW + bezelSide * 2;
				int phoneH = screenH + bezelTop + bezelBottom;
				int phoneX = (clientW - phoneW) / 2;
				int phoneY = (clientH - phoneH) / 2;
				var phoneRect = new Rectangle(phoneX, phoneY, phoneW, phoneH);

				int screenX = phoneX + bezelSide;
				int screenY = phoneY + bezelTop;
				var screenRect = new Rectangle(screenX, screenY, screenW, screenH);
				_lastScreenRect = screenRect;

				float phoneRadius = Math.Max(12f, Math.Min(24f, phoneW * 0.065f));
				float screenRadius = Math.Max(8f, phoneRadius - 4f);

				// 1. 绘制手机立体微阴影与暗金属精致机身
				using (var shadowBrush = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
				using (var shadowPath = GetRoundedRectPath(new RectangleF(phoneX + 3, phoneY + 5, phoneW, phoneH), phoneRadius))
				{
					g.FillPath(shadowBrush, shadowPath);
				}

				using (var phonePath = GetRoundedRectPath(new RectangleF(phoneX, phoneY, phoneW, phoneH), phoneRadius))
				using (var phoneBrush = new LinearGradientBrush(phoneRect, Color.FromArgb(34, 45, 63), Color.FromArgb(15, 23, 42), 65f))
				using (var phoneBorderPen = new Pen(Color.FromArgb(71, 85, 105), 1.8f))
				{
					g.FillPath(phoneBrush, phonePath);
					g.DrawPath(phoneBorderPen, phonePath);
				}

				// 2. 屏幕区域裁切绘制 (圆角全屏裁切，原汁原味还原成片)
				using var screenPath = GetRoundedRectPath(screenRect, screenRadius);
				var prevClip = g.Clip;
				g.SetClip(screenPath);

				// 2.1 绘制模拟屏幕背景 (等比居中裁切 Cover 模式，杜绝拉伸畸变)
				if (_panel._cachedFootageThumbnail != null)
				{
					var thumb = _panel._cachedFootageThumbnail;
					if (!ReferenceEquals(_scaledBackgroundSource, thumb) || _scaledBackgroundSize != screenRect.Size)
					{
						float thumbAspect = thumb.Width / (float)thumb.Height;
						Rectangle srcRect;
						if (thumbAspect > targetAspect)
						{
							int srcW = (int)(thumb.Height * targetAspect);
							int srcX = (thumb.Width - srcW) / 2;
							srcRect = new Rectangle(srcX, 0, srcW, thumb.Height);
						}
						else
						{
							int srcH = (int)(thumb.Width / targetAspect);
							int srcY = (thumb.Height - srcH) / 2;
							srcRect = new Rectangle(0, srcY, thumb.Width, srcH);
						}
						var scaled = new Bitmap(screenRect.Width, screenRect.Height);
						using (var bgGraphics = Graphics.FromImage(scaled))
						{
							bgGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
							bgGraphics.DrawImage(thumb, new Rectangle(Point.Empty, scaled.Size), srcRect, GraphicsUnit.Pixel);
						}
						_scaledBackground?.Dispose();
						_scaledBackground = scaled;
						_scaledBackgroundSource = thumb;
						_scaledBackgroundSize = screenRect.Size;
					}
					g.DrawImageUnscaled(_scaledBackground, screenRect.Location);
				}
				else
				{
					using var bgBrush = new LinearGradientBrush(screenRect, Color.FromArgb(16, 28, 48), Color.FromArgb(7, 12, 22), 45f);
					g.FillRectangle(bgBrush, screenRect);

					using var gridPen = new Pen(Color.FromArgb(20, 255, 255, 255), 1f);
					for (int x = screenX; x < screenX + screenW; x += 30) g.DrawLine(gridPen, x, screenY, x, screenY + screenH);
					for (int y = screenY; y < screenY + screenH; y += 30) g.DrawLine(gridPen, screenX, y, screenX + screenW, y);
				}

				// 2.2 获取当前要预览的文案 (默认采用示例演示文案)
				string sampleText = "filho precisa desta oração hoje.";
				if (_panel._grid != null && _panel._grid.SelectedRows.Count > 0 && _panel._grid.SelectedRows[0].Tag is ScriptBatchItem item)
				{
					if (!string.IsNullOrWhiteSpace(item.ScriptText))
					{
						sampleText = _panel._settings.SubtitleDisplayMode == 4
							? item.ScriptText.Trim()
							: item.ScriptText.Split(new[] { '\r', '\n', '.' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
					}
				}

				// 2.3 绘制字幕文字与底框 (支持预设库样式与 XY 偏移)
				if (_panel._settings.SubtitleUppercase) sampleText = sampleText.ToUpperInvariant();
				var preset = SubtitlePresetCatalog.CreatePreviewPreset(_panel._settings);
				int displayMode = _panel._settings.SubtitleDisplayMode;

				float posPercent = _panel._settings.SubtitleVerticalPercent / 100f;
				float subCenterY = screenY + (screenH * posPercent);
				float scale = screenW / 1080f;
				float subShiftX = _panel._settings.SubtitleOffsetX * scale;

				using var guidePen = new Pen(Color.FromArgb(35, 245, 158, 11), 1f) { DashStyle = DashStyle.Dash };
				g.DrawLine(guidePen, screenX + 10, subCenterY, screenX + screenW - 10, subCenterY);

				float previewFontSize = Math.Max(12f, _panel._settings.SubtitleFontSize * scale);
				string fontName = string.IsNullOrWhiteSpace(_panel._settings.SubtitleFontFamily) ? "Arial" : _panel._settings.SubtitleFontFamily;
				FontStyle previewFontStyle = (_panel._settings.SubtitleBold ? FontStyle.Bold : FontStyle.Regular) | (_panel._settings.SubtitleItalic ? FontStyle.Italic : FontStyle.Regular);
				using var font = new Font(fontName, previewFontSize, previewFontStyle, GraphicsUnit.Pixel);

				if (displayMode == 5)
				{
					DrawBrightPhrasePreview(g, sampleText, font, screenX, screenW, subCenterY, subShiftX);
				}
				else if (displayMode == 4)
				{
					DrawScrollingSubtitlePreview(g, sampleText, preset, font, screenX, screenY, screenW, screenH, subCenterY, subShiftX);
				}
				else if (displayMode == 1 || displayMode == 3)
				{
					string wrapped = ScriptBatchComposer.WrapToShortLines(sampleText, 16);
					string[] subLines = wrapped.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
					if (subLines.Length == 0) subLines = new[] { sampleText };
					int previewWordCount = subLines.Sum(line => line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length);
					int activeWordIndex = previewWordCount > 0 ? (int)((_subtitlePreviewClock.ElapsedMilliseconds / 450) % previewWordCount) : -1;
					int globalWordIndex = 0;

					float lineH = font.GetHeight(g) * 1.15f;
					float totalH = subLines.Length * lineH;
					float curY = subCenterY - (totalH / 2f);

					for (int li = 0; li < subLines.Length; li++)
					{
						string lText = subLines[li].Trim();
						var words = lText.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
						if (words.Length == 0) continue;

						float[] wordWidths = new float[words.Length];
						float spaceW = g.MeasureString(" ", font).Width * 0.7f;
						float rowW = 0;
						for (int wi = 0; wi < words.Length; wi++)
						{
							wordWidths[wi] = g.MeasureString(words[wi], font).Width;
							rowW += wordWidths[wi];
							if (wi > 0) rowW += spaceW;
						}

						float wordX = screenX + (screenW - rowW) / 2f + subShiftX;

						for (int wi = 0; wi < words.Length; wi++)
						{
							string word = words[wi];
							float wW = wordWidths[wi];

							if (globalWordIndex == activeWordIndex)
							{
								float padBoxX = 8f * scale + 4f;
								float padBoxY = 3f * scale + 2f;
								var boxRect = new RectangleF(wordX - padBoxX, curY - padBoxY, wW + padBoxX * 2, lineH + padBoxY * 2);
								if (displayMode == 3 && _panel._settings.SubtitleHighlightBoxEnabled)
								{
									using var bgBrush = new SolidBrush(Color.FromArgb(
										Math.Max(0, Math.Min(255, (int)Math.Round(_panel._settings.SubtitleHighlightBoxOpacity * 2.55))), preset.PreviewHighlightBgColor));
									using var boxPath = GetRoundedRectPath(boxRect, Math.Max(3f, 6f * scale));
									g.FillPath(bgBrush, boxPath);
								}
								if (preset.OutlineWidth > 0)
								{
									using var highlightPath = new GraphicsPath();
									highlightPath.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(wordX, curY), StringFormat.GenericDefault);
									using var highlightPen = new Pen(preset.PreviewStrokeColor, Math.Max(1f, preset.OutlineWidth * scale * 2f)) { LineJoin = LineJoin.Round };
									g.DrawPath(highlightPen, highlightPath);
								}

								using var hlBrush = new SolidBrush(preset.PreviewHighlightTextColor);
								using var fillPath = new GraphicsPath();
								fillPath.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(wordX, curY), StringFormat.GenericDefault);
								g.FillPath(hlBrush, fillPath);
							}
							else
							{
								// 绘制立体光影 (去黑化：暖色3D立体落影 + 纯净白字)
								if (preset.PreviewShadowColor != Color.Transparent)
								{
									float shX = preset.ShadowDepth * scale;
									float shY = preset.ShadowDepth * scale;
									using var shadowPath = new GraphicsPath();
									shadowPath.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(wordX, curY), StringFormat.GenericDefault);
									using var translation = new Matrix();
									translation.Translate(shX, shY);
									shadowPath.Transform(translation);
									using var shadowBrush = new SolidBrush(preset.PreviewShadowColor);
									g.FillPath(shadowBrush, shadowPath);
								}

								if (preset.OutlineWidth > 0 && preset.PreviewStrokeColor != Color.Transparent)
								{
									float strokeW = Math.Max(1f, preset.OutlineWidth * scale * 2f);
									using var strokePen = new Pen(preset.PreviewStrokeColor, strokeW) { LineJoin = LineJoin.Round };
									using var path = new GraphicsPath();
									path.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(wordX, curY), StringFormat.GenericDefault);
									g.DrawPath(strokePen, path);
								}

								using var whiteBrush = new SolidBrush(preset.PreviewTextColor);
								using var fillPath = new GraphicsPath();
								fillPath.AddString(word, font.FontFamily, (int)font.Style, font.Size, new PointF(wordX, curY), StringFormat.GenericDefault);
								g.FillPath(whiteBrush, fillPath);
							}

							wordX += wW + spaceW;
							globalWordIndex++;
						}

						curY += lineH;
					}
				}
				else
				{
					float maxSubW = screenW * 0.90f;
					var subFormat = new StringFormat
					{
						Alignment = StringAlignment.Center,
						LineAlignment = StringAlignment.Center,
						FormatFlags = StringFormatFlags.LineLimit
					};

					var textSize = g.MeasureString(sampleText, font, (int)maxSubW, subFormat);
					float textX = screenX + (screenW - textSize.Width) / 2 + subShiftX;
					float textY = subCenterY - (textSize.Height / 2);
					var subRect = new RectangleF(textX, textY, textSize.Width, textSize.Height);
					using var subtitlePath = new GraphicsPath();
					subtitlePath.AddString(sampleText, font.FontFamily, (int)font.Style, font.Size, subRect, subFormat);

					if (preset.HasBox)
					{
						float padBoxX = 14f * scale + 4f;
						float padBoxY = 6f * scale + 2f;
						var boxRect = new RectangleF(textX - padBoxX, textY - padBoxY, textSize.Width + padBoxX * 2, textSize.Height + padBoxY * 2);

						using var boxBrush = new SolidBrush(preset.PreviewBoxColor);
						using var boxPath = GetRoundedRectPath(boxRect, Math.Max(3f, 6f * scale));
						g.FillPath(boxBrush, boxPath);

						if (preset.OutlineWidth > 0 && preset.PreviewStrokeColor != Color.Transparent)
						{
						using var strokePen = new Pen(preset.PreviewStrokeColor, preset.OutlineWidth * scale * 2f) { LineJoin = LineJoin.Round };
						g.DrawPath(strokePen, subtitlePath);
						}
						using var textBrush = new SolidBrush(preset.PreviewTextColor);
						g.FillPath(textBrush, subtitlePath);
					}
					else
					{
						// 绘制纯净 3D 立体落影 (非黑色)
						if (preset.PreviewShadowColor != Color.Transparent)
						{
							float shX = preset.ShadowDepth * scale;
							float shY = preset.ShadowDepth * scale;
							using var shadowPath = (GraphicsPath)subtitlePath.Clone();
							using var translation = new Matrix();
							translation.Translate(shX, shY);
							shadowPath.Transform(translation);
							using var shadowBrush = new SolidBrush(preset.PreviewShadowColor);
							g.FillPath(shadowBrush, shadowPath);
						}

						// 绘制微立体轮廓 (非黑色)
						if (preset.OutlineWidth > 0 && preset.PreviewStrokeColor != Color.Transparent)
						{
							float strokeWidth = Math.Max(1f, preset.OutlineWidth * scale * 2f);
							using var strokePen = new Pen(preset.PreviewStrokeColor, strokeWidth) { LineJoin = LineJoin.Round };
							g.DrawPath(strokePen, subtitlePath);
						}

						using var textBrush = new SolidBrush(preset.PreviewTextColor);
						g.FillPath(textBrush, subtitlePath);
					}
				}

				// 2.4 与导出共用同一张水印图层，预览只按屏幕尺寸缩小。
				DrawCachedWatermark(g, screenRect);
				DrawCachedTitle(g, screenRect);

				// 2.5 绘制 GIF 动图贴纸 (支持多贴纸、旋转、缩放、不透明度、选中高亮框与旋转控制手柄)
				if (_panel._settings.GifStickers != null && _panel._settings.GifStickers.Count > 0)
				{
					foreach (var stk in _panel._settings.GifStickers)
					{
						if (!stk.Enabled || string.IsNullOrWhiteSpace(stk.FilePath) || !File.Exists(stk.FilePath))
							continue;

						var img = _panel.GetOrLoadStickerImage(stk.FilePath);
						if (img == null) continue;

						try { ImageAnimator.UpdateFrames(img); } catch { }

						float targetW = screenW * (stk.ScalePercent / 100f);
						float targetH = targetW * (img.Height / (float)img.Width);
						GetPreviewStickerPosition(stk, out float stickerX, out float stickerY);
						float centerX = screenX + (screenW * (stickerX / 100f));
						float centerY = screenY + (screenH * (stickerY / 100f));
						if (stk == _panel._selectedSticker && stk.MotionStyle != 0 && !_isMotionPreviewPlaying)
						{
							float endX = screenX + screenW * stk.EndXPercent / 100f;
							float endY = screenY + screenH * stk.EndYPercent / 100f;
							using var pathPen = new Pen(Color.FromArgb(190, 59, 130, 246), 2f) { DashStyle = DashStyle.Dash };
							using var startBrush = new SolidBrush(Color.FromArgb(59, 130, 246));
							using var endBrush = new SolidBrush(Color.FromArgb(255, 156, 42));
							g.DrawLine(pathPen, centerX, centerY, endX, endY);
							g.FillEllipse(startBrush, centerX - 6, centerY - 6, 12, 12);
							g.FillEllipse(endBrush, endX - 9, endY - 9, 18, 18);
						}

						var state = g.Save();
						g.TranslateTransform(centerX, centerY);
						if (Math.Abs(stk.RotationAngle) > 0.01f)
						{
							g.RotateTransform(stk.RotationAngle);
						}

						float opacity = Math.Max(0.1f, Math.Min(1.0f, stk.OpacityPercent / 100f));
						using (var attr = new System.Drawing.Imaging.ImageAttributes())
						{
							var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = opacity };
							attr.SetColorMatrix(cm, System.Drawing.Imaging.ColorMatrixFlag.Default, System.Drawing.Imaging.ColorAdjustType.Bitmap);

							var drawRect = new RectangleF(-targetW / 2f, -targetH / 2f, targetW, targetH);
							g.DrawImage(img, new Rectangle((int)drawRect.X, (int)drawRect.Y, (int)drawRect.Width, (int)drawRect.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
						}

						// 选中指示虚线边框与交互控制手柄
						if (stk == _panel._selectedSticker)
						{
							using var selPen = new Pen(Color.FromArgb(59, 130, 246), 1.8f) { DashStyle = DashStyle.Dash };
							g.DrawRectangle(selPen, -targetW / 2f, -targetH / 2f, targetW, targetH);

							// 4 个角控制手柄
							using var handleBrush = new SolidBrush(Color.White);
							using var handlePen = new Pen(Color.FromArgb(59, 130, 246), 1.5f);
							float hs = 6f;
							g.FillRectangle(handleBrush, -targetW / 2f - hs / 2, -targetH / 2f - hs / 2, hs, hs);
							g.DrawRectangle(handlePen, -targetW / 2f - hs / 2, -targetH / 2f - hs / 2, hs, hs);
							g.FillRectangle(handleBrush, targetW / 2f - hs / 2, -targetH / 2f - hs / 2, hs, hs);
							g.DrawRectangle(handlePen, targetW / 2f - hs / 2, -targetH / 2f - hs / 2, hs, hs);
							g.FillRectangle(handleBrush, -targetW / 2f - hs / 2, targetH / 2f - hs / 2, hs, hs);
							g.DrawRectangle(handlePen, -targetW / 2f - hs / 2, targetH / 2f - hs / 2, hs, hs);
							g.FillRectangle(handleBrush, targetW / 2f - hs / 2, targetH / 2f - hs / 2, hs, hs);
							g.DrawRectangle(handlePen, targetW / 2f - hs / 2, targetH / 2f - hs / 2, hs, hs);

							// 顶部旋转控制连线与圆点
							using var rotLinePen = new Pen(Color.FromArgb(245, 158, 11), 1.5f);
							using var rotCircleBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
							g.DrawLine(rotLinePen, 0, -targetH / 2f, 0, -targetH / 2f - 14);
							g.FillEllipse(rotCircleBrush, -4, -targetH / 2f - 18, 8, 8);
						}

						g.Restore(state);
					}
				}

				// 恢复屏幕全局裁切
				g.Clip = prevClip;

				// 3. 绘制真机屏幕细节 (灵动岛、手势小白条、精致屏幕内边框)
				if (isVertical)
				{
					// 顶部灵动岛 (Dynamic Island)
					int islandW = Math.Max(46, (int)(screenW * 0.28f));
					int islandH = Math.Max(12, (int)(screenH * 0.022f));
					int islandX = screenX + (screenW - islandW) / 2;
					int islandY = screenY + 4;
					var islandRect = new RectangleF(islandX, islandY, islandW, islandH);
					using (var islandPath = GetRoundedRectPath(islandRect, islandH / 2f))
					using (var islandBrush = new SolidBrush(Color.FromArgb(245, 10, 15, 20)))
					{
						g.FillPath(islandBrush, islandPath);
					}
					// 摄像头镜头反光微点
					using (var camBrush = new SolidBrush(Color.FromArgb(160, 30, 58, 95)))
					{
						g.FillEllipse(camBrush, islandX + islandW - 14, islandY + (islandH - 5) / 2f, 5, 5);
					}

					// 底部手势小白条 (Home Indicator)
					int barW = Math.Max(55, (int)(screenW * 0.35f));
					int barH = 3;
					int barX = screenX + (screenW - barW) / 2;
					int barY = screenY + screenH - 8;
					var barRect = new RectangleF(barX, barY, barW, barH);
					using (var barPath = GetRoundedRectPath(barRect, 1.5f))
					using (var barBrush = new SolidBrush(Color.FromArgb(180, 255, 255, 255)))
					{
						g.FillPath(barBrush, barPath);
					}
				}

				// 精致屏幕微发光内边框
				using (var innerBorderPen = new Pen(Color.FromArgb(75, 255, 255, 255), 1f))
				{
					g.DrawPath(innerBorderPen, screenPath);
				}

				// 顶部悬浮角标 (半透明玻璃拟物徽标)
				using (var badgeBgBrush = new SolidBrush(Color.FromArgb(160, 15, 23, 42)))
				{
					var badgeRect = new RectangleF(screenX + 8, screenY + (isVertical ? 22 : 8), 136, 18);
					using var badgePath = GetRoundedRectPath(badgeRect, 4f);
					g.FillPath(badgeBgBrush, badgePath);
				}
				using (var textMutedBrush = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
				using (var badgeFont2 = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold))
				{
					g.DrawString(isVertical ? "📱 9:16 (1080×1920)" : "🖥️ 16:9 (1920×1080)", badgeFont2, textMutedBrush, screenX + 13, screenY + (isVertical ? 24 : 10));
				}

				if (_panel._isProcessing)
				{
					using var lockBg = new SolidBrush(Color.FromArgb(220, 180, 83, 9));
					using var lockPen = new Pen(Color.FromArgb(230, 251, 191, 36), 1f);
					using var lockFg = new SolidBrush(Color.FromArgb(254, 243, 199));
					using var lockFont = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
					string lockText = "🔒 合成中 · 参数已锁定";
					var sz = g.MeasureString(lockText, lockFont);
					float lw = sz.Width + 16;
					float lh = 22;
					float lx = screenX + (screenW - lw) / 2f;
					float ly = screenY + (isVertical ? 46 : 32);
					var lockRect = new RectangleF(lx, ly, lw, lh);
					using var lockPath = GetRoundedRectPath(lockRect, 11f);
					g.FillPath(lockBg, lockPath);
					g.DrawPath(lockPen, lockPath);
					g.DrawString(lockText, lockFont, lockFg, lx + 8, ly + 4);
				}
			}

			protected override void OnMouseDown(MouseEventArgs e)
			{
				base.OnMouseDown(e);
				if (_panel._isProcessing) return;
				if (e.Button != MouseButtons.Left) return;
				if (_lastScreenRect.Width <= 0 || _lastScreenRect.Height <= 0) return;
				if (_panel._selectedSticker != null && _panel._selectedSticker.Enabled && _panel._selectedSticker.MotionStyle != 0)
				{
					var sticker = _panel._selectedSticker;
					float endX = _lastScreenRect.X + _lastScreenRect.Width * sticker.EndXPercent / 100f;
					float endY = _lastScreenRect.Y + _lastScreenRect.Height * sticker.EndYPercent / 100f;
					if (Math.Abs(e.X - endX) <= 14 && Math.Abs(e.Y - endY) <= 14)
					{
						_isMotionPreviewPlaying = false;
						_isDraggingMotionEnd = true;
						_activeSticker = sticker;
						Capture = true;
						return;
					}
				}

				// 优先检测是否点中了当前选中贴纸的顶部旋转手柄
				if (_panel._selectedSticker != null && _panel._selectedSticker.Enabled)
				{
					var selStk = _panel._selectedSticker;
					var selImg = _panel.GetOrLoadStickerImage(selStk.FilePath);
					if (selImg != null)
					{
						float targetW = _lastScreenRect.Width * (selStk.ScalePercent / 100f);
						float targetH = targetW * (selImg.Height / (float)selImg.Width);
						GetPreviewStickerPosition(selStk, out float selectedX, out float selectedY);
						float centerX = _lastScreenRect.X + (_lastScreenRect.Width * (selectedX / 100f));
						float centerY = _lastScreenRect.Y + (_lastScreenRect.Height * (selectedY / 100f));

						float dx = e.X - centerX;
						float dy = e.Y - centerY;
						double rad = -selStk.RotationAngle * Math.PI / 180.0;
						float localX = (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
						float localY = (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));

						if (Math.Abs(localX) <= 14 && localY >= -targetH / 2f - 24 && localY <= -targetH / 2f - 4)
						{
							_isRotatingSticker = true;
							_activeSticker = selStk;
							Capture = true;
							return;
						}
					}
				}

				// 从上至下反向检测所有贴纸本体
				if (_panel._settings.GifStickers != null)
				{
					for (int i = _panel._settings.GifStickers.Count - 1; i >= 0; i--)
					{
						var stk = _panel._settings.GifStickers[i];
						if (!stk.Enabled || string.IsNullOrWhiteSpace(stk.FilePath) || !File.Exists(stk.FilePath))
							continue;

						var img = _panel.GetOrLoadStickerImage(stk.FilePath);
						if (img == null) continue;

						float targetW = _lastScreenRect.Width * (stk.ScalePercent / 100f);
						float targetH = targetW * (img.Height / (float)img.Width);
						GetPreviewStickerPosition(stk, out float stickerX, out float stickerY);
						float centerX = _lastScreenRect.X + (_lastScreenRect.Width * (stickerX / 100f));
						float centerY = _lastScreenRect.Y + (_lastScreenRect.Height * (stickerY / 100f));

						float dx = e.X - centerX;
						float dy = e.Y - centerY;
						double rad = -stk.RotationAngle * Math.PI / 180.0;
						float localX = (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
						float localY = (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));

						if (localX >= -targetW / 2f && localX <= targetW / 2f && localY >= -targetH / 2f && localY <= targetH / 2f)
						{
							_panel._selectedSticker = stk;
							_panel.SyncStickerDetailsFromModel();
							_activeSticker = stk;
							_isDraggingSticker = true;
							Capture = true;
							Invalidate();
							return;
						}
					}
				}
			}

			protected override void OnMouseMove(MouseEventArgs e)
			{
				base.OnMouseMove(e);
				if (_panel._isProcessing) return;
				if (_isDraggingMotionEnd && _activeSticker != null && _lastScreenRect.Width > 0 && _lastScreenRect.Height > 0)
				{
					_activeSticker.EndXPercent = (float)Math.Round(Math.Max(-30f, Math.Min(130f, (e.X - _lastScreenRect.X) * 100f / _lastScreenRect.Width)));
					_activeSticker.EndYPercent = (float)Math.Round(Math.Max(-30f, Math.Min(130f, (e.Y - _lastScreenRect.Y) * 100f / _lastScreenRect.Height)));
					_panel.SyncStickerDetailsFromModel();
					Invalidate();
					return;
				}

				if (_isDraggingSticker && _activeSticker != null && _lastScreenRect.Width > 0 && _lastScreenRect.Height > 0)
				{
					float newX = (e.X - _lastScreenRect.X) / (float)_lastScreenRect.Width * 100f;
					float newY = (e.Y - _lastScreenRect.Y) / (float)_lastScreenRect.Height * 100f;
					_isMotionPreviewPlaying = false;
					_activeSticker.XPercent = (float)Math.Round(Math.Max(-30f, Math.Min(130f, newX)));
					_activeSticker.YPercent = (float)Math.Round(Math.Max(-30f, Math.Min(130f, newY)));
					_panel.SyncStickerDetailsFromModel();
					Invalidate();
					return;
				}

				if (_isRotatingSticker && _activeSticker != null && _lastScreenRect.Width > 0 && _lastScreenRect.Height > 0)
				{
					float centerX = _lastScreenRect.X + (_lastScreenRect.Width * (_activeSticker.XPercent / 100f));
					float centerY = _lastScreenRect.Y + (_lastScreenRect.Height * (_activeSticker.YPercent / 100f));
					double curAngle = Math.Atan2(e.Y - centerY, e.X - centerX) * 180.0 / Math.PI;
					float deg = (float)(curAngle + 90.0);
					while (deg > 180) deg -= 360;
					while (deg < -180) deg += 360;
					_activeSticker.RotationAngle = (float)Math.Round(deg);
					_panel.SyncStickerDetailsFromModel();
					Invalidate();
					return;
				}

				// 悬停光标指示
				if (_panel._selectedSticker != null && _lastScreenRect.Width > 0)
				{
					var selStk = _panel._selectedSticker;
					if (selStk.MotionStyle != 0)
					{
						float endX = _lastScreenRect.X + _lastScreenRect.Width * selStk.EndXPercent / 100f;
						float endY = _lastScreenRect.Y + _lastScreenRect.Height * selStk.EndYPercent / 100f;
						if (Math.Abs(e.X - endX) <= 14 && Math.Abs(e.Y - endY) <= 14)
						{
							Cursor = Cursors.Hand;
							return;
						}
					}
					var selImg = _panel.GetOrLoadStickerImage(selStk.FilePath);
					if (selImg != null)
					{
						float targetW = _lastScreenRect.Width * (selStk.ScalePercent / 100f);
						float targetH = targetW * (selImg.Height / (float)selImg.Width);
						GetPreviewStickerPosition(selStk, out float selectedX, out float selectedY);
						float centerX = _lastScreenRect.X + (_lastScreenRect.Width * (selectedX / 100f));
						float centerY = _lastScreenRect.Y + (_lastScreenRect.Height * (selectedY / 100f));

						float dx = e.X - centerX;
						float dy = e.Y - centerY;
						double rad = -selStk.RotationAngle * Math.PI / 180.0;
						float localX = (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
						float localY = (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));

						if (Math.Abs(localX) <= 14 && localY >= -targetH / 2f - 24 && localY <= -targetH / 2f - 4)
						{
							Cursor = Cursors.Hand;
							return;
						}
						if (localX >= -targetW / 2f && localX <= targetW / 2f && localY >= -targetH / 2f && localY <= targetH / 2f)
						{
							Cursor = Cursors.SizeAll;
							return;
						}
					}
				}
				Cursor = Cursors.Default;
			}

			protected override void OnMouseUp(MouseEventArgs e)
			{
				base.OnMouseUp(e);
				if (_isDraggingSticker || _isRotatingSticker || _isDraggingMotionEnd)
				{
					_isDraggingSticker = false;
					_isDraggingMotionEnd = false;
					_isRotatingSticker = false;
					_activeSticker = null;
					Capture = false;
					_panel.SaveSettings();
					_panel.RefreshStickerList();
				}
			}

			protected override void OnMouseWheel(MouseEventArgs e)
			{
				base.OnMouseWheel(e);
				if (_panel._selectedSticker != null)
				{
					if ((ModifierKeys & Keys.Control) == Keys.Control)
					{
						// Ctrl + 滚轮缩放大小
						int delta = e.Delta > 0 ? 2 : -2;
						_panel._selectedSticker.ScalePercent = Math.Max(5, Math.Min(90, _panel._selectedSticker.ScalePercent + delta));
						_panel.SyncStickerDetailsFromModel();
						Invalidate();
						_panel.SaveSettings();
					}
					else if ((ModifierKeys & Keys.Shift) == Keys.Shift)
					{
						// Shift + 滚轮微调旋转角度
						int delta = e.Delta > 0 ? 5 : -5;
						float deg = _panel._selectedSticker.RotationAngle + delta;
						while (deg > 180) deg -= 360;
						while (deg < -180) deg += 360;
						_panel._selectedSticker.RotationAngle = deg;
						_panel.SyncStickerDetailsFromModel();
						Invalidate();
						_panel.SaveSettings();
					}
				}
			}

			private static GraphicsPath GetRoundedRectPath(RectangleF rect, float radius)
			{
				var path = new GraphicsPath();
				float d = radius * 2;
				if (d > rect.Width) d = rect.Width;
				if (d > rect.Height) d = rect.Height;
				path.AddArc(rect.X, rect.Y, d, d, 180, 90);
				path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
				path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
				path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
				path.CloseFigure();
				return path;
			}
		}
	}
}
