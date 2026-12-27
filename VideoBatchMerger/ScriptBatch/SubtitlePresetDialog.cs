using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VideoBatchMerger.CloudStyle;
using VideoBatchMerger.Components;

namespace VideoBatchMerger.ScriptBatch
{
	internal sealed class SubtitlePresetDialog : Form
	{
		private readonly ScriptBatchSettings _settings;
		private readonly Action _onPresetSelected;
		private readonly string _proxyUrl;

		private Panel _navPanel;
		private FlowLayoutPanel _navFlow;
		private Panel _localGalleryContainer;
		private FlowLayoutPanel _galleryFlow;
		private Panel _cloudContainer;
		private string _activeCategory = "全部";
		private Button _btnCloudNav;

		// 云端视图控件（完全沿用软件深蓝暗黑配色体系）
		private TextBox _txtCloudCode;
		private Button _btnCloudBind;
		private Button _btnCloudRefresh;
		private Button _btnToggleCloudMode;
		private Button _btnInstallCanvas;
		private Button _btnUpdateKernel;
		private Button _btnRollbackKernel;
		private Label _lblCloudEngineState;
		private Label _lblKernelVersion;
		private Label _lblCloudStatus;
		private CheckBox _chkUseCloudSub;
		private CheckBox _chkAllowMultiFx;
		private Label _lblSubSlot;
		private Label _lblParticleSlot;
		private Label _lblBorderSlot;
		private Label _lblElementSlot;

		private Panel _cloudStageHost;
		private WebView2 _cloudWebGallery;
		private Panel _cloudListPanel;
		private ComboBox _cmbListCat;
		private TextBox _txtListQuery;
		private DataGridView _gridCloudList;
		private List<CloudStyleItem> _cloudListItems = new List<CloudStyleItem>();
		private bool _cloudWebInitialized;
		private bool _isListMode;
		private bool _isSyncingCloudUi;
		private bool _isBindingCode;
		private bool _isUpdatingKernel;
		private bool _checkedRemoteKernel;
		private CloudKernelRemoteInfo _latestRemoteKernel;

		private static Color DarkBg => UiAppearanceManager.Palette.CanvasBg;
		private static Color NavBg => UiAppearanceManager.Palette.PanelBg;
		private static Color CardBg => UiAppearanceManager.Palette.CardBg;
		private static Color CardAltBg => UiAppearanceManager.Palette.CardAltBg;
		private static Color CardBorder => UiAppearanceManager.Palette.Border;
		private static Color AccentBlue => UiAppearanceManager.Palette.AccentPrimary;
		private static Color AccentGreen => Color.FromArgb(16, 185, 129);
		private static Color AccentAmber => Color.FromArgb(217, 119, 6);
		private static Color TextWhite => UiAppearanceManager.Palette.TextPrimary;
		private static Color TextMuted => UiAppearanceManager.Palette.TextMuted;

		public SubtitlePresetDialog(ScriptBatchSettings settings, Action onPresetSelected, string proxyUrl = null, bool openCloudTab = false)
		{
			_settings = settings;
			if (_settings.CloudStyle == null) _settings.CloudStyle = new CloudStyleConfig();
			_onPresetSelected = onPresetSelected;
			_proxyUrl = proxyUrl ?? string.Empty;

			Text = "🎨 字幕与云端特效预设库（本机预设 + 云端实时同步）";
			Size = new Size(1220, 780);
			MinimumSize = new Size(980, 640);
			StartPosition = FormStartPosition.CenterParent;
			BackColor = DarkBg;
			ForeColor = TextWhite;
			Font = new Font("Microsoft YaHei UI", 9f);
			ShowIcon = false;

			InitializeComponents();
			RenderGallery();
			UiAppearanceManager.ApplyToForm(this);
			if (openCloudTab)
			{
				Shown += (_, _) => _btnCloudNav?.PerformClick();
			}
		}

		private void InitializeComponents()
		{
			var mainLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 1,
				Margin = Padding.Empty,
				Padding = Padding.Empty
			};
			mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 198f));
			mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

			// 1. 左侧统一导航分类栏
			_navPanel = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = NavBg,
				Padding = new Padding(12, 16, 12, 14)
			};

			var lblNavTitle = new Label
			{
				Text = "字幕特效预设库",
				Dock = DockStyle.Top,
				Height = 32,
				Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
				ForeColor = TextWhite
			};
			_navPanel.Controls.Add(lblNavTitle);

			_navFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Padding = new Padding(0, 8, 0, 0)
			};

			var lblLocalSection = new Label
			{
				Text = "本机内置预设",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold),
				Margin = new Padding(4, 2, 0, 6)
			};
			_navFlow.Controls.Add(lblLocalSection);

			string[] categories = { "全部", "爆款推荐", "Canva花字", "纯净立体", "底框样式", "特殊动效" };
			foreach (var cat in categories)
			{
				string labelText = cat switch
				{
					"全部" => "🌟 全部预设",
					"爆款推荐" => "🔥 爆款推荐 (葡语/海外)",
					"Canva花字" => "🎨 Canva 花字特效",
					"纯净立体" => "✨ 纯净立体",
					"底框样式" => "🏷️ 胶囊底框",
					_ => "⚡ 特殊动效"
				};

				var btnCat = CreateNavButton(labelText, cat == _activeCategory);
				btnCat.Tag = cat;
				btnCat.Click += (s, _) =>
				{
					_activeCategory = cat;
					UpdateNavSelection((Button)s);
					SwitchRightView(showCloud: false);
					RenderGallery();
				};
				_navFlow.Controls.Add(btnCat);
			}

			// 精致分割线 + 云端扩展分组
			var divider = new Panel
			{
				Width = 172,
				Height = 1,
				BackColor = CardBorder,
				Margin = new Padding(0, 10, 0, 10)
			};
			_navFlow.Controls.Add(divider);

			var lblCloudSection = new Label
			{
				Text = "云端实时同步",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold),
				Margin = new Padding(4, 0, 0, 6)
			};
			_navFlow.Controls.Add(lblCloudSection);

			_btnCloudNav = CreateNavButton(BuildCloudNavText(), isSelected: false);
			_btnCloudNav.Tag = "__CLOUD__";
			_btnCloudNav.Click += async (s, _) =>
			{
				UpdateNavSelection(_btnCloudNav);
				SwitchRightView(showCloud: true);
				SyncCloudConfigToUi();
				RefreshCloudEngineBanner();
				if (!_cloudWebInitialized)
				{
					await InitCloudWebGalleryAsync();
				}
			};
			_navFlow.Controls.Add(_btnCloudNav);

			var lblCloudHint = new Label
			{
				Text = "支持动态字幕 / 滚动字幕\n粒子特效 / 动态边框 / 元素\n云端上新自动实时同步",
				Width = 172,
				Height = 52,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 7.5f),
				Margin = new Padding(4, 6, 0, 0)
			};
			_navFlow.Controls.Add(lblCloudHint);

			_navPanel.Controls.Add(_navFlow);
			_navFlow.BringToFront();
			mainLayout.Controls.Add(_navPanel, 0, 0);

			// 2. 右侧主内容容器（本机预设网格 + 云端面板共用右侧区）
			var rightHost = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = DarkBg,
				Margin = Padding.Empty,
				Padding = Padding.Empty
			};

			_localGalleryContainer = new Panel
			{
				Dock = DockStyle.Fill,
				AutoScroll = true,
				Padding = new Padding(16),
				BackColor = DarkBg
			};

			_galleryFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = true,
				Padding = new Padding(0)
			};
			_localGalleryContainer.Controls.Add(_galleryFlow);

			_cloudContainer = BuildCloudWorkspacePanel();
			_cloudContainer.Visible = false;

			rightHost.Controls.Add(_cloudContainer);
			rightHost.Controls.Add(_localGalleryContainer);
			mainLayout.Controls.Add(rightHost, 1, 0);

			Controls.Add(mainLayout);
		}

		private string BuildCloudNavText()
		{
			bool hasCloud = _settings?.CloudStyle != null && _settings.CloudStyle.HasAnyCloudEffect;
			return hasCloud ? "☁️ 云端字幕库 ●" : "☁️ 云端字幕库";
		}

		private Button CreateNavButton(string text, bool isSelected)
		{
			var btn = new Button
			{
				Text = text,
				Width = 172,
				Height = 38,
				FlatStyle = FlatStyle.Flat,
				BackColor = isSelected ? AccentBlue : Color.Transparent,
				ForeColor = isSelected ? Color.White : TextMuted,
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleLeft,
				Font = new Font("Microsoft YaHei UI", 9.1f, FontStyle.Bold),
				Margin = new Padding(0, 0, 0, 5),
				Padding = new Padding(8, 0, 0, 0)
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = CardAltBg;
			return btn;
		}

		private void UpdateNavSelection(Button activeBtn)
		{
			foreach (Control c in _navFlow.Controls)
			{
				if (c is Button b)
				{
					bool isCur = b == activeBtn;
					b.BackColor = isCur ? AccentBlue : Color.Transparent;
					b.ForeColor = isCur ? Color.White : TextMuted;
				}
			}
			_btnCloudNav.Text = BuildCloudNavText();
		}

		private void SwitchRightView(bool showCloud)
		{
			_localGalleryContainer.Visible = !showCloud;
			_cloudContainer.Visible = showCloud;
			if (showCloud)
			{
				_cloudContainer.BringToFront();
				if (!_checkedRemoteKernel)
				{
					_checkedRemoteKernel = true;
					_ = CheckRemoteKernelVersionAsync();
				}
			}
			else _localGalleryContainer.BringToFront();
		}

		// =========================================================================
		// 云端字幕库一体化面板（与软件深蓝暗黑风格 100% 统一）
		// =========================================================================
		private Panel BuildCloudWorkspacePanel()
		{
			var root = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = DarkBg
			};

			// 顶部紧凑工具栏 + 4 槽位条 + 状态与内核控制栏
			var header = new Panel
			{
				Dock = DockStyle.Top,
				Height = 138,
				BackColor = CardBg,
				Padding = new Padding(14, 10, 14, 6)
			};

			// 底部 1px 细分割线
			var headerBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = CardBorder };

			// Row 1: 编号输入 + 绑定 + 同步刷新 + 列表/画廊切换 + 引擎状态 + 确认应用
			var bar = new Panel { Dock = DockStyle.Top, Height = 34 };
			var barLeft = new FlowLayoutPanel
			{
				Dock = DockStyle.Left,
				AutoSize = true,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				Padding = Padding.Empty,
				Margin = Padding.Empty
			};

			barLeft.Controls.Add(new Label
			{
				Text = "编号:",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
				Margin = new Padding(0, 7, 4, 0)
			});

			_txtCloudCode = new TextBox
			{
				Width = 124,
				BackColor = UiAppearanceManager.Palette.InputBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.FixedSingle,
				Margin = new Padding(0, 4, 6, 0)
			};
			_txtCloudCode.KeyDown += async (_, e) =>
			{
				if (e.KeyCode == Keys.Enter)
				{
					e.SuppressKeyPress = true;
					await BindCloudCodeAsync(_txtCloudCode.Text);
				}
			};
			barLeft.Controls.Add(_txtCloudCode);

			_btnCloudBind = MakeFlatBtn("应用编号", AccentBlue, Color.White, 78, 26);
			_btnCloudBind.Margin = new Padding(0, 3, 6, 0);
			_btnCloudBind.Click += async (_, _) => await BindCloudCodeAsync(_txtCloudCode.Text);
			barLeft.Controls.Add(_btnCloudBind);

			_btnCloudRefresh = MakeFlatBtn("🔄 同步最新", CardAltBg, TextWhite, 86, 26);
			_btnCloudRefresh.Margin = new Padding(0, 3, 6, 0);
			_btnCloudRefresh.Click += async (_, _) => await RefreshCloudCatalogAsync();
			barLeft.Controls.Add(_btnCloudRefresh);

			_btnToggleCloudMode = MakeFlatBtn("📋 列表模式", CardAltBg, TextMuted, 86, 26);
			_btnToggleCloudMode.Margin = new Padding(0, 3, 10, 0);
			_btnToggleCloudMode.Click += async (_, _) => await ToggleCloudViewModeAsync();
			barLeft.Controls.Add(_btnToggleCloudMode);

			_lblCloudEngineState = new Label
			{
				Text = "● 引擎检测中",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 8.2f),
				Margin = new Padding(2, 7, 6, 0)
			};
			barLeft.Controls.Add(_lblCloudEngineState);

			_btnInstallCanvas = MakeFlatBtn("安装引擎", AccentAmber, Color.White, 72, 24);
			_btnInstallCanvas.Margin = new Padding(0, 4, 0, 0);
			_btnInstallCanvas.Visible = false;
			_btnInstallCanvas.Click += (_, _) =>
			{
				using (var dlg = new ComponentSetupForm()) dlg.ShowDialog(this);
				RefreshCloudEngineBanner();
			};
			barLeft.Controls.Add(_btnInstallCanvas);

			var barRight = new FlowLayoutPanel
			{
				Dock = DockStyle.Right,
				AutoSize = true,
				FlowDirection = FlowDirection.RightToLeft,
				WrapContents = false,
				Padding = Padding.Empty
			};

			var btnDone = MakeFlatBtn("✓ 确认应用", AccentGreen, Color.White, 92, 28);
			btnDone.Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold);
			btnDone.Margin = new Padding(6, 2, 0, 0);
			btnDone.Click += (_, _) =>
			{
				CommitCloudSettingsAndNotify();
				DialogResult = DialogResult.OK;
				Close();
			};
			barRight.Controls.Add(btnDone);

			var btnClearAll = MakeFlatBtn("切回内置", CardAltBg, TextMuted, 74, 28);
			btnClearAll.Margin = new Padding(0, 2, 0, 0);
			btnClearAll.Click += (_, _) =>
			{
				_settings.CloudStyle = new CloudStyleConfig();
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
				SetCloudStatus("已清空云端字幕与特效，主预览已同步切回本机内置字幕库。", false);
			};
			barRight.Controls.Add(btnClearAll);

			var btnClearFx = MakeFlatBtn("清空特效", UiAppearanceManager.Palette.SemanticDanger, Color.White, 74, 28);
			btnClearFx.Margin = new Padding(0, 2, 6, 0);
			btnClearFx.Click += (_, _) =>
			{
				var cfg = _settings.CloudStyle ?? (_settings.CloudStyle = new CloudStyleConfig());
				cfg.ParticleCode = cfg.ParticleTitle = string.Empty;
				cfg.BorderCode = cfg.BorderTitle = string.Empty;
				cfg.ElementCode = cfg.ElementTitle = string.Empty;
				cfg.ElementXPercent = -1f;
				cfg.ElementYPercent = -1f;
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
				SetCloudStatus("已清空所有云端特效（粒子/边框/动画元素），保留当前字幕设置。", false);
			};
			barRight.Controls.Add(btnClearFx);

			_chkAllowMultiFx = new CheckBox
			{
				Text = "允许叠加多层特效",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 8.0f),
				Margin = new Padding(0, 6, 8, 0)
			};
			_chkAllowMultiFx.CheckedChanged += (_, _) =>
			{
				if (_isSyncingCloudUi) return;
				_settings.CloudStyle.AllowMultiCloudFx = _chkAllowMultiFx.Checked;
				_settings.Save();
			};
			barRight.Controls.Add(_chkAllowMultiFx);

			bar.Controls.Add(barRight);
			bar.Controls.Add(barLeft);

			// Row 2: 4 个极简清爽已选状态槽（选款式归云端库，位置/大小/透明度等微调统一放在前台右侧栏，边看预览边调）
			var slots = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				Height = 62,
				ColumnCount = 4,
				RowCount = 1,
				Margin = Padding.Empty,
				Padding = new Padding(0, 6, 0, 4)
			};
			slots.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28f));
			slots.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
			slots.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
			slots.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
			slots.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

			// Slot 1: 云端字幕
			var cSub = MakeSlotBox();
			var cSubTop = new Panel { Dock = DockStyle.Top, Height = 22 };
			_chkUseCloudSub = new CheckBox
			{
				Text = "启用云端字幕 (S/O/C)",
				AutoSize = true,
				ForeColor = UiAppearanceManager.Palette.SemanticInfo,
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold),
				Location = new Point(0, 1)
			};
			_chkUseCloudSub.CheckedChanged += (_, _) =>
			{
				if (_isSyncingCloudUi) return;
				_settings.CloudStyle.UseCloudSubtitle = _chkUseCloudSub.Checked;
				CommitCloudSettingsAndNotify();
			};
			var btnXSub = MakeSlotClearBtn(() =>
			{
				_settings.CloudStyle.UseCloudSubtitle = false;
				_settings.CloudStyle.SubtitleCode = string.Empty;
				_settings.CloudStyle.SubtitleTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
			});
			cSubTop.Controls.Add(_chkUseCloudSub);
			cSubTop.Controls.Add(btnXSub);

			_lblSubSlot = new Label
			{
				Dock = DockStyle.Fill,
				ForeColor = TextWhite,
				Font = new Font("Microsoft YaHei UI", 8f),
				AutoEllipsis = true,
				Padding = new Padding(0, 3, 0, 0)
			};
			cSub.Controls.Add(_lblSubSlot);
			cSub.Controls.Add(cSubTop);
			slots.Controls.Add(cSub, 0, 0);

			// Slot 2: 粒子特效
			var cPart = MakeSlotBox();
			var cPartTop = new Panel { Dock = DockStyle.Top, Height = 22 };
			cPartTop.Controls.Add(new Label { Text = "✨ 粒子特效", AutoSize = true, ForeColor = UiAppearanceManager.Palette.SemanticInfo, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), Location = new Point(0, 2) });
			cPartTop.Controls.Add(MakeSlotClearBtn(() =>
			{
				_settings.CloudStyle.ParticleCode = string.Empty;
				_settings.CloudStyle.ParticleTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
			}));
			_lblParticleSlot = new Label { Dock = DockStyle.Fill, ForeColor = TextWhite, Font = new Font("Microsoft YaHei UI", 8f), AutoEllipsis = true, Padding = new Padding(0, 3, 0, 0) };
			cPart.Controls.Add(_lblParticleSlot);
			cPart.Controls.Add(cPartTop);
			slots.Controls.Add(cPart, 1, 0);

			// Slot 3: 动态边框
			var cBord = MakeSlotBox();
			var cBordTop = new Panel { Dock = DockStyle.Top, Height = 22 };
			cBordTop.Controls.Add(new Label { Text = "🖼️ 动态边框", AutoSize = true, ForeColor = UiAppearanceManager.Palette.SemanticSuccess, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), Location = new Point(0, 2) });
			cBordTop.Controls.Add(MakeSlotClearBtn(() =>
			{
				_settings.CloudStyle.BorderCode = string.Empty;
				_settings.CloudStyle.BorderTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
			}));
			_lblBorderSlot = new Label { Dock = DockStyle.Fill, ForeColor = TextWhite, Font = new Font("Microsoft YaHei UI", 8f), AutoEllipsis = true, Padding = new Padding(0, 3, 0, 0) };
			cBord.Controls.Add(_lblBorderSlot);
			cBord.Controls.Add(cBordTop);
			slots.Controls.Add(cBord, 2, 0);

			// Slot 4: 动画元素
			var cElem = MakeSlotBox();
			var cElemTop = new Panel { Dock = DockStyle.Top, Height = 22 };
			cElemTop.Controls.Add(new Label { Text = "🎀 动画元素", AutoSize = true, ForeColor = UiAppearanceManager.Palette.SemanticWarning, Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold), Location = new Point(0, 2) });
			cElemTop.Controls.Add(MakeSlotClearBtn(() =>
			{
				_settings.CloudStyle.ElementCode = string.Empty;
				_settings.CloudStyle.ElementTitle = string.Empty;
				_settings.CloudStyle.ElementXPercent = -1f;
				_settings.CloudStyle.ElementYPercent = -1f;
				CloudStyleClient.InvalidatePreviewCache();
				SyncCloudConfigToUi();
				CommitCloudSettingsAndNotify();
			}));
			_lblElementSlot = new Label { Dock = DockStyle.Fill, ForeColor = TextWhite, Font = new Font("Microsoft YaHei UI", 8f), AutoEllipsis = true, Padding = new Padding(0, 3, 0, 0) };
			cElem.Controls.Add(_lblElementSlot);
			cElem.Controls.Add(cElemTop);
			slots.Controls.Add(cElem, 3, 0);

			var statusRow = new Panel
			{
				Dock = DockStyle.Bottom,
				Height = 26,
				Padding = new Padding(0, 2, 0, 0)
			};

			var kernelOps = new FlowLayoutPanel
			{
				Dock = DockStyle.Right,
				AutoSize = true,
				FlowDirection = FlowDirection.RightToLeft,
				WrapContents = false,
				Padding = Padding.Empty,
				Margin = Padding.Empty
			};

			_btnRollbackKernel = MakeFlatBtn("↩ 回退内置", CardAltBg, TextWhite, 76, 22);
			_btnRollbackKernel.Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
			_btnRollbackKernel.Margin = new Padding(6, 0, 0, 0);
			_btnRollbackKernel.Visible = false;
			_btnRollbackKernel.Click += (_, _) => RollbackCloudKernel();
			kernelOps.Controls.Add(_btnRollbackKernel);

			_btnUpdateKernel = MakeFlatBtn("⬇️ 同步内核", CardAltBg, UiAppearanceManager.Palette.SemanticInfo, 86, 22);
			_btnUpdateKernel.Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
			_btnUpdateKernel.Margin = new Padding(6, 0, 0, 0);
			_btnUpdateKernel.Click += async (_, _) => await UpdateCloudKernelAsync();
			kernelOps.Controls.Add(_btnUpdateKernel);

			_lblKernelVersion = new Label
			{
				Text = "内核检测中...",
				AutoSize = true,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 7.8f),
				Margin = new Padding(4, 4, 2, 0)
			};
			kernelOps.Controls.Add(_lblKernelVersion);

			_lblCloudStatus = new Label
			{
				Dock = DockStyle.Fill,
				ForeColor = UiAppearanceManager.Palette.SemanticInfo,
				Font = new Font("Microsoft YaHei UI", 8f),
				Text = "💡 点击【复制编号】选好款式后点【✓ 确认应用】，即可在前台右侧「✨ 云端特效微调」中边看 9:16 预览边滑杆调节位置/大小/透明度！",
				AutoEllipsis = true,
				TextAlign = ContentAlignment.MiddleLeft
			};

			statusRow.Controls.Add(_lblCloudStatus);
			statusRow.Controls.Add(kernelOps);

			header.Controls.Add(statusRow);
			header.Controls.Add(slots);
			header.Controls.Add(bar);

			// 主体双模式容器（全幅无缝深色 WebView2 画廊 + 列表模式）
			_cloudStageHost = new Panel { Dock = DockStyle.Fill, BackColor = DarkBg };
			_cloudWebGallery = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = DarkBg };

			_cloudListPanel = BuildCloudListFallbackPanel();
			_cloudListPanel.Visible = false;

			_cloudStageHost.Controls.Add(_cloudListPanel);
			_cloudStageHost.Controls.Add(_cloudWebGallery);

			root.Controls.Add(_cloudStageHost);
			root.Controls.Add(headerBorder);
			root.Controls.Add(header);
			return root;
		}

		private Panel BuildCloudListFallbackPanel()
		{
			var p = new Panel { Dock = DockStyle.Fill, BackColor = DarkBg, Padding = new Padding(14, 10, 14, 12) };
			var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };

			_cmbListCat = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Width = 120,
				BackColor = UiAppearanceManager.Palette.InputBg,
				ForeColor = TextWhite,
				FlatStyle = FlatStyle.Flat,
				Margin = new Padding(0, 3, 6, 0)
			};
			_cmbListCat.Items.AddRange(new object[] { "全部分类", "动态字幕", "滚动字幕", "字幕组合", "粒子特效", "动态边框", "动画小元素" });
			_cmbListCat.SelectedIndex = 0;

			_txtListQuery = new TextBox
			{
				Width = 220,
				BackColor = UiAppearanceManager.Palette.InputBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.FixedSingle,
				Margin = new Padding(0, 4, 6, 0)
			};
			_txtListQuery.KeyDown += async (_, e) =>
			{
				if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadCloudListAsync(); }
			};

			var btnSearch = MakeFlatBtn("搜索", AccentBlue, Color.White, 68, 26);
			btnSearch.Margin = new Padding(0, 3, 6, 0);
			btnSearch.Click += async (_, _) => await LoadCloudListAsync();

			var btnBindSel = MakeFlatBtn("绑定选中项", AccentGreen, Color.White, 92, 26);
			btnBindSel.Margin = new Padding(0, 3, 0, 0);
			btnBindSel.Click += async (_, _) =>
			{
				if (_gridCloudList.CurrentRow?.Index >= 0 && _gridCloudList.CurrentRow.Index < _cloudListItems.Count)
					await BindCloudCodeAsync(_cloudListItems[_gridCloudList.CurrentRow.Index].Id);
			};

			top.Controls.AddRange(new Control[] { _cmbListCat, _txtListQuery, btnSearch, btnBindSel });

			_gridCloudList = new DataGridView
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				AllowUserToAddRows = false,
				AllowUserToDeleteRows = false,
				RowHeadersVisible = false,
				SelectionMode = DataGridViewSelectionMode.FullRowSelect,
				MultiSelect = false,
				BackgroundColor = DarkBg,
				GridColor = CardBorder,
				BorderStyle = BorderStyle.None,
				EnableHeadersVisualStyles = false
			};
			_gridCloudList.DefaultCellStyle.BackColor = CardBg;
			_gridCloudList.DefaultCellStyle.ForeColor = TextWhite;
			_gridCloudList.DefaultCellStyle.SelectionBackColor = AccentBlue;
			_gridCloudList.ColumnHeadersDefaultCellStyle.BackColor = NavBg;
			_gridCloudList.ColumnHeadersDefaultCellStyle.ForeColor = TextWhite;
			_gridCloudList.Columns.Add("Id", "编号");
			_gridCloudList.Columns.Add("Cat", "分类");
			_gridCloudList.Columns.Add("Title", "样式名称");
			_gridCloudList.Columns.Add("Font", "字体 / 格式");
			_gridCloudList.Columns.Add("Calls", "调用");
			_gridCloudList.Columns["Id"].Width = 86;
			_gridCloudList.Columns["Cat"].Width = 92;
			_gridCloudList.Columns["Title"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
			_gridCloudList.Columns["Font"].Width = 170;
			_gridCloudList.Columns["Calls"].Width = 68;
			_gridCloudList.CellDoubleClick += async (_, e) =>
			{
				if (e.RowIndex >= 0 && e.RowIndex < _cloudListItems.Count)
					await BindCloudCodeAsync(_cloudListItems[e.RowIndex].Id);
			};

			p.Controls.Add(_gridCloudList);
			p.Controls.Add(top);
			return p;
		}

		private async Task InitCloudWebGalleryAsync()
		{
			_cloudWebInitialized = true;
			try
			{
				string userDataDir = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
					"VideoBatchStudio",
					"WebView2CloudGallery");
				var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
				await _cloudWebGallery.EnsureCoreWebView2Async(env);
				_cloudWebGallery.CoreWebView2.Settings.AreDevToolsEnabled = false;
				_cloudWebGallery.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
				_cloudWebGallery.CoreWebView2.Settings.AreHostObjectsAllowed = false;
				_cloudWebGallery.CoreWebView2.Settings.IsStatusBarEnabled = false;

				string expectedCloudHost = new Uri(CloudStyleClient.BaseUrl).Host;
				bool IsTrustedCloudGalleryUri(string rawUri)
				{
					return !string.IsNullOrWhiteSpace(rawUri)
						&& Uri.TryCreate(rawUri, UriKind.Absolute, out Uri parsed)
						&& parsed.Scheme == Uri.UriSchemeHttps
						&& string.Equals(parsed.Host, expectedCloudHost, StringComparison.OrdinalIgnoreCase);
				}

				_cloudWebGallery.CoreWebView2.NavigationStarting += (_, e) =>
				{
					if (!IsTrustedCloudGalleryUri(e.Uri))
					{
						e.Cancel = true;
					}
				};
				_cloudWebGallery.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; };

				const string hookScript = @"
					(function() {
						const CODE_RE = /\b((?:KS|KO|KE|S|O|C|E|K)-[A-Z0-9]{2,12}|D-[FP]\d{3}|E247-\d[A-Z]|(?:DN|RN|BN|EN)\d{2}-\d|[HX]\d{3})\b/i;
						const IGNORED_BTNS = new Set([
							'ai-connect-copy-btn', 'skills-copy-install-btn',
							'ai-sdk-zip-copy-btn', 'skills-copy-offline-btn',
							'skill-copy-content-btn', 'tutorial-bottom-copy-btn'
						]);
						let lastCode = '', lastTs = 0;
						function emitCode(code) {
							if (!code) return;
							const up = String(code).trim().toUpperCase();
							const now = Date.now();
							if (up === lastCode && now - lastTs < 650) return;
							lastCode = up;
							lastTs = now;
							if (window.chrome && window.chrome.webview) {
								window.chrome.webview.postMessage(JSON.stringify({ action: 'pick_code', code: up }));
							}
						}
						function extractCodeFromClipboard(text) {
							const s = String(text || '').trim();
							if (!s || s.length > 260 || s.indexOf('\n') >= 0) return '';
							if (/^(?:KS|KO|KE|S|O|C|E|K)-[A-Z0-9]{2,12}$/i.test(s)) return s;
							const cli = s.match(/(?:^|\s)--code\s+((?:KS|KO|KE|S|O|C|E|K)-[A-Z0-9]{2,12})\b/i);
							if (cli) return cli[1];
							if (s.length <= 64) {
								const m = s.match(CODE_RE);
								if (m) return m[1];
							}
							return '';
						}
						// 1) Hook navigator.clipboard.writeText (v7.0.0 卡片复制、调参短码 C-XXXX、完整参数全部通用)
						try {
							if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
								const origWrite = navigator.clipboard.writeText.bind(navigator.clipboard);
								navigator.clipboard.writeText = function(text) {
									try {
										const c = extractCodeFromClipboard(text);
										if (c) emitCode(c);
									} catch (_) {}
									return origWrite(text);
								};
							}
						} catch (_) {}
						// 2) Hook document.execCommand('copy') fallback
						try {
							const origExec = document.execCommand.bind(document);
							document.execCommand = function(cmd) {
								try {
									if (String(cmd || '').toLowerCase() === 'copy') {
										const ae = document.activeElement;
										const txt = (ae && typeof ae.value === 'string' ? ae.value : '') || (window.getSelection ? String(window.getSelection()) : '');
										const c = extractCodeFromClipboard(txt);
										if (c) emitCode(c);
									}
								} catch (_) {}
								return origExec.apply(document, arguments);
							};
						} catch (_) {}
						// 3) Click 兜底捕获（支持点击卡片复制按钮、已复制状态重点、data-code/data-id）
						document.addEventListener('click', function(ev) {
							try {
								const btn = ev.target && ev.target.closest ? ev.target.closest('button, [data-code], [data-id]') : null;
								if (!btn) return;
								if (btn.id && IGNORED_BTNS.has(btn.id)) return;
								const raw = (btn.getAttribute('data-code') || btn.getAttribute('data-id') || btn.innerText || btn.textContent || '').trim();
								let m = raw.match(CODE_RE);
								if (!m && btn.classList && btn.classList.contains('btn-copy-main')) {
									const card = btn.closest('li, article, .asset-card');
									const idEl = card ? card.querySelector('.asset-id') : null;
									if (idEl) m = (idEl.textContent || '').trim().match(CODE_RE);
								}
								if (m) emitCode(m[1]);
							} catch (_) {}
						}, true);
					})();
				";
				await _cloudWebGallery.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(hookScript);

				_cloudWebGallery.WebMessageReceived += async (_, e) =>
				{
					try
					{
						if (!IsTrustedCloudGalleryUri(e.Source))
							return;
						string raw = e.TryGetWebMessageAsString();
						var msg = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
						if (msg != null && msg.TryGetValue("action", out object act) && string.Equals(act?.ToString(), "pick_code", StringComparison.Ordinal))
						{
							string code = msg.TryGetValue("code", out object c) ? c?.ToString() : string.Empty;
							if (!string.IsNullOrWhiteSpace(code))
							{
								await BindCloudCodeAsync(code);
							}
						}
					}
					catch { }
				};

				_cloudWebGallery.CoreWebView2.Navigate($"{CloudStyleClient.BaseUrl}/?_t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
			}
			catch (Exception ex)
			{
				SetCloudStatus("可视化画廊不可用，已切换为列表模式：" + ex.Message, true);
				await ToggleCloudViewModeAsync(forceList: true);
			}
		}

		private async Task RefreshCloudCatalogAsync()
		{
			SetCloudStatus("🔄 正在从云端同步最新样式清单...", false);
			if (_isListMode)
			{
				await LoadCloudListAsync();
			}
			else if (_cloudWebGallery?.CoreWebView2 != null)
			{
				_cloudWebGallery.CoreWebView2.Navigate($"{CloudStyleClient.BaseUrl}/?_t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
				SetCloudStatus("✅ 已重新拉取云端最新实时样式库（云端上新无需升级软件即可直接使用）。", false);
			}
		}

		private async Task ToggleCloudViewModeAsync(bool? forceList = null)
		{
			_isListMode = forceList ?? !_isListMode;
			_cloudListPanel.Visible = _isListMode;
			_cloudWebGallery.Visible = !_isListMode;
			_btnToggleCloudMode.Text = _isListMode ? "🎬 画廊模式" : "📋 列表模式";
			if (_isListMode && _cloudListItems.Count == 0)
			{
				await LoadCloudListAsync();
			}
		}

		private async Task LoadCloudListAsync()
		{
			try
			{
				string catParam = _cmbListCat.SelectedIndex switch
				{
					1 => "字幕",
					2 => "覆层",
					3 => "字幕组合",
					4 => "粒子特效",
					5 => "动态边框",
					6 => "动画小元素",
					_ => "all"
				};
				SetCloudStatus("正在同步云端样式列表...", false);
				var (items, total) = await CloudStyleClient.SearchItemsAsync(catParam, _txtListQuery.Text, "default", 0, 60, _proxyUrl, CancellationToken.None);
				_cloudListItems = items;
				_gridCloudList.Rows.Clear();
				foreach (var it in items)
				{
					string fmt = it.IsSubtitleOrOverlay ? (string.IsNullOrWhiteSpace(it.FontFamily) ? "Canvas" : it.FontFamily) : "VP9 透明视频";
					_gridCloudList.Rows.Add(it.Id, it.DisplayCategory, it.Title, fmt, it.DownloadsTotal);
				}
				SetCloudStatus($"✅ 实时同步完成：当前云端共 {total} 款样式，双击任意行即可绑定并同步预览。", false);
			}
			catch (Exception ex)
			{
				SetCloudStatus("加载云端列表失败：" + ex.Message, true);
			}
		}

		private async Task BindCloudCodeAsync(string rawInput)
		{
			if (_isBindingCode) return;
			string code = CloudStyleConfig.NormalizeCode(rawInput);
			if (string.IsNullOrEmpty(code))
			{
				SetCloudStatus("请输入有效编号（如 S-930 / O-001 / C-D4Q9 / E-128 / E-247）。", true);
				return;
			}

			_isBindingCode = true;
			_btnCloudBind.Enabled = false;
			try
			{
				SetCloudStatus($"⏳ 正在拉取 [{code}] 样式与字体/素材缓存...", false);
				var (item, _) = await CloudStyleClient.FetchItemDetailAsync(code, _proxyUrl, CancellationToken.None);
				var cfg = _settings.CloudStyle ?? (_settings.CloudStyle = new CloudStyleConfig());

				if (item.IsSubtitleOrOverlay)
				{
					cfg.UseCloudSubtitle = true;
					cfg.SubtitleCode = item.Id;
					cfg.SubtitleTitle = item.Title;
					CloudStyleClient.ApplyCloudItemBaselineToSettings(item, _settings);
				}
				else if (item.IsParticle)
				{
					if (!cfg.AllowMultiCloudFx)
					{
						cfg.BorderCode = cfg.BorderTitle = string.Empty;
						cfg.ElementCode = cfg.ElementTitle = string.Empty;
						cfg.ElementXPercent = cfg.ElementYPercent = -1f;
					}
					cfg.ParticleCode = item.Id;
					cfg.ParticleTitle = item.Title;
					cfg.ParticleXPercent = 50f;
					cfg.ParticleYPercent = 50f;
				}
				else if (item.IsBorder)
				{
					if (!cfg.AllowMultiCloudFx)
					{
						cfg.ParticleCode = cfg.ParticleTitle = string.Empty;
						cfg.ElementCode = cfg.ElementTitle = string.Empty;
						cfg.ElementXPercent = cfg.ElementYPercent = -1f;
					}
					cfg.BorderCode = item.Id;
					cfg.BorderTitle = item.Title;
				}
				else
				{
					if (!cfg.AllowMultiCloudFx)
					{
						cfg.ParticleCode = cfg.ParticleTitle = string.Empty;
						cfg.BorderCode = cfg.BorderTitle = string.Empty;
					}
					cfg.ElementCode = item.Id;
					cfg.ElementTitle = item.Title;
					cfg.ElementXPercent = -1f;
					cfg.ElementYPercent = -1f;
				}

				_txtCloudCode.Text = item.Id;
				SyncCloudConfigToUi();

				// 先清除旧缓存再预热新素材，确保切换特效时旧元素立即消失、绝不残留叠加
				CloudStyleClient.InvalidatePreviewCache();
				await CloudStyleClient.PreparePreviewPayloadAsync(cfg, _proxyUrl, CancellationToken.None);
				CommitCloudSettingsAndNotify();

				int localSeq = CloudStyleClient.GetLocalKernelEngineSeq();
				if (item.RemoteEngineSeq > 0 && localSeq > 0 && item.RemoteEngineSeq > localSeq)
				{
					SetCloudStatus($"⚠️ 已绑定 [{item.Id}] {item.Title}，但云端引擎已升级至 v{item.RemoteEngineVersion}（本地内核较旧），如预览异常请同步内核。", true);
				}
				else
				{
					SetCloudStatus($"✅ 已绑定{item.DisplayCategory} [{item.Id}] {item.Title}，主界面 9:16 预览已实时同步！", false);
				}
			}
			catch (Exception ex)
			{
				SetCloudStatus("❌ " + ex.Message, true);
			}
			finally
			{
				_isBindingCode = false;
				_btnCloudBind.Enabled = true;
			}
		}

		private void CommitCloudSettingsAndNotify()
		{
			_settings.Save();
			_btnCloudNav.Text = BuildCloudNavText();
			_onPresetSelected?.Invoke();
		}

		private void SyncCloudConfigToUi()
		{
			_isSyncingCloudUi = true;
			try
			{
				var cfg = _settings.CloudStyle ?? (_settings.CloudStyle = new CloudStyleConfig());
				_chkUseCloudSub.Checked = cfg.UseCloudSubtitle;
				if (_chkAllowMultiFx != null) _chkAllowMultiFx.Checked = cfg.AllowMultiCloudFx;
				_lblSubSlot.Text = string.IsNullOrWhiteSpace(cfg.SubtitleCode) ? "未选（使用本机内置库）" : $"[{cfg.SubtitleCode}] {cfg.SubtitleTitle}";
				_lblParticleSlot.Text = string.IsNullOrWhiteSpace(cfg.ParticleCode) ? "未选择" : $"[{cfg.ParticleCode}] {cfg.ParticleTitle}";
				_lblBorderSlot.Text = string.IsNullOrWhiteSpace(cfg.BorderCode) ? "未选择" : $"[{cfg.BorderCode}] {cfg.BorderTitle}";
				_lblElementSlot.Text = string.IsNullOrWhiteSpace(cfg.ElementCode) ? "未选择" : $"[{cfg.ElementCode}] {cfg.ElementTitle}";
			}
			finally
			{
				_isSyncingCloudUi = false;
			}
		}

		private void RefreshCloudEngineBanner()
		{
			var rt = CloudStyleClient.ResolveRuntimePaths();
			if (rt.IsReady)
			{
				_lblCloudEngineState.Text = "● Skia 渲染就绪";
				_lblCloudEngineState.ForeColor = UiAppearanceManager.Palette.SemanticSuccess;
				_btnInstallCanvas.Visible = false;
			}
			else
			{
				_lblCloudEngineState.Text = "● 缺少字幕渲染引擎";
				_lblCloudEngineState.ForeColor = UiAppearanceManager.Palette.SemanticWarning;
				_btnInstallCanvas.Visible = true;
			}

			var ks = CloudStyleClient.GetActiveKernelState();
			if (_lblKernelVersion != null)
			{
				string tag = ks.IsHotUpdated ? "热更" : "内置";
				_lblKernelVersion.Text = $"内核 v{ks.EngineVersion} ({tag})";
				_lblKernelVersion.ForeColor = ks.IsHotUpdated ? UiAppearanceManager.Palette.SemanticInfo : TextMuted;
			}
			if (_btnRollbackKernel != null)
			{
				_btnRollbackKernel.Visible = ks.IsHotUpdated;
			}
			if (_btnUpdateKernel != null && !_isUpdatingKernel)
			{
				bool hasNewer = _latestRemoteKernel != null && _latestRemoteKernel.EngineSeq > ks.EngineSeq;
				if (hasNewer)
				{
					_btnUpdateKernel.Text = $"⬆️ 升级 v{_latestRemoteKernel.EngineVersion}";
					_btnUpdateKernel.BackColor = AccentAmber;
					_btnUpdateKernel.ForeColor = Color.White;
				}
				else
				{
					_btnUpdateKernel.Text = "⬇️ 同步内核";
					_btnUpdateKernel.BackColor = CardAltBg;
					_btnUpdateKernel.ForeColor = UiAppearanceManager.Palette.SemanticInfo;
				}
			}
		}

		private async Task CheckRemoteKernelVersionAsync()
		{
			try
			{
				var remote = await CloudStyleClient.CheckLatestKernelAsync(_proxyUrl, CancellationToken.None);
				if (IsDisposed) return;
				_latestRemoteKernel = remote;
				var ks = CloudStyleClient.GetActiveKernelState();
				if (InvokeRequired)
				{
					BeginInvoke(new Action(() =>
					{
						if (IsDisposed) return;
						RefreshCloudEngineBanner();
						if (remote != null && remote.EngineSeq > ks.EngineSeq)
						{
							SetCloudStatus($"🆕 检测到云端新渲染内核 v{remote.EngineVersion}（当前 v{ks.EngineVersion}），点击右侧【⬆️ 升级】即可验签热更新！", false);
						}
					}));
				}
				else
				{
					RefreshCloudEngineBanner();
					if (remote != null && remote.EngineSeq > ks.EngineSeq)
					{
						SetCloudStatus($"🆕 检测到云端新渲染内核 v{remote.EngineVersion}（当前 v{ks.EngineVersion}），点击右侧【⬆️ 升级】即可验签热更新！", false);
					}
				}
			}
			catch { }
		}

		private async Task UpdateCloudKernelAsync()
		{
			if (_isUpdatingKernel) return;
			_isUpdatingKernel = true;
			_btnUpdateKernel.Enabled = false;
			_btnUpdateKernel.Text = "⏳ 验签中...";
			try
			{
				var (updated, state, msg) = await CloudStyleClient.UpdateKernelWithVerificationAsync(
					_proxyUrl,
					s => SetCloudStatus(s, false),
					CancellationToken.None);
				if (updated)
				{
					_latestRemoteKernel = null;
					var cfg = _settings?.CloudStyle;
					if (cfg != null && cfg.HasAnyCloudEffect)
					{
						try { await CloudStyleClient.PreparePreviewPayloadAsync(cfg, _proxyUrl, CancellationToken.None); } catch { }
						CommitCloudSettingsAndNotify();
					}
				}
				SetCloudStatus(msg, false);
			}
			catch (Exception ex)
			{
				SetCloudStatus("❌ 内核更新失败：" + ex.Message, true);
			}
			finally
			{
				_isUpdatingKernel = false;
				if (!IsDisposed)
				{
					_btnUpdateKernel.Enabled = true;
					RefreshCloudEngineBanner();
				}
			}
		}

		private void RollbackCloudKernel()
		{
			if (_isUpdatingKernel) return;
			var state = CloudStyleClient.RollbackToBundledKernel();
			RefreshCloudEngineBanner();
			CommitCloudSettingsAndNotify();
			SetCloudStatus($"↩ 已一键回退至软件内置稳定内核 v{state.EngineVersion}，主界面预览已同步刷新。", false);
		}

		private void SetCloudStatus(string msg, bool isError)
		{
			if (InvokeRequired) { BeginInvoke(new Action(() => SetCloudStatus(msg, isError))); return; }
			_lblCloudStatus.Text = msg;
			_lblCloudStatus.ForeColor = isError ? UiAppearanceManager.Palette.SemanticDanger : UiAppearanceManager.Palette.SemanticInfo;
		}

		private Panel MakeSlotBox()
		{
			return new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = DarkBg,
				Padding = new Padding(8, 4, 8, 4),
				Margin = new Padding(0, 0, 8, 0)
			};
		}

		private Button MakeSlotClearBtn(Action onClick)
		{
			var b = new Button
			{
				Text = "×",
				Width = 20,
				Height = 18,
				Dock = DockStyle.Right,
				FlatStyle = FlatStyle.Flat,
				BackColor = Color.Transparent,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
				Cursor = Cursors.Hand
			};
			b.FlatAppearance.BorderSize = 0;
			b.FlatAppearance.MouseOverBackColor = CardAltBg;
			b.Click += (_, _) => onClick();
			return b;
		}

		private static Button MakeFlatBtn(string text, Color bg, Color fg, int w, int h)
		{
			var b = new Button
			{
				Text = text,
				Width = w,
				Height = h,
				FlatStyle = FlatStyle.Flat,
				BackColor = bg,
				ForeColor = fg,
				Font = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold),
				Cursor = Cursors.Hand
			};
			b.FlatAppearance.BorderSize = 0;
			return b;
		}

		private void RenderGallery()
		{
			_galleryFlow.Controls.Clear();

			var items = _activeCategory == "全部"
				? SubtitlePresetCatalog.Presets
				: SubtitlePresetCatalog.Presets.Where(p => p.Category == _activeCategory).ToList();

			foreach (var preset in items)
			{
				var card = BuildPresetCard(preset);
				_galleryFlow.Controls.Add(card);
			}
			UiAppearanceManager.ApplyToCustomSubtree(_galleryFlow);
		}

		private Panel BuildPresetCard(SubtitlePreset preset)
		{
			var card = new Panel
			{
				Width = 210,
				Height = 305,
				BackColor = CardBg,
				Margin = new Padding(8, 8, 8, 12),
				Padding = new Padding(8)
			};

			var miniCanvas = new MiniSubtitleBox(preset)
			{
				Dock = DockStyle.Top,
				Height = 190,
				BackColor = Color.FromArgb(8, 12, 22)
			};
			card.Controls.Add(miniCanvas);

			var infoPanel = new Panel
			{
				Dock = DockStyle.Fill,
				Padding = new Padding(0, 6, 0, 0)
			};

			var lblName = new Label
			{
				Text = preset.Name,
				Dock = DockStyle.Top,
				Height = 20,
				Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
				ForeColor = TextWhite,
				AutoEllipsis = true
			};
			infoPanel.Controls.Add(lblName);

			var lblTag = new Label
			{
				Text = $"• {preset.TagText} ({preset.FontFamily})",
				Dock = DockStyle.Top,
				Height = 18,
				Font = new Font("Microsoft YaHei UI", 7.5f),
				ForeColor = TextMuted,
				AutoEllipsis = true
			};
			infoPanel.Controls.Add(lblTag);

			bool usingLocal = _settings.CloudStyle == null || !_settings.CloudStyle.HasCloudSubtitle;
			bool isSelected = usingLocal && string.Equals(_settings.SubtitleStyleId, preset.Id, StringComparison.OrdinalIgnoreCase);

			var btnApply = new Button
			{
				Text = isSelected ? "✓ 当前已选用 (点击重置为此预设)" : "选用此预设",
				Dock = DockStyle.Bottom,
				Height = 28,
				BackColor = isSelected ? AccentGreen : AccentBlue,
				ForeColor = Color.White,
				FlatStyle = FlatStyle.Flat,
				Cursor = Cursors.Hand,
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold)
			};
			btnApply.FlatAppearance.BorderSize = 0;
			btnApply.Click += (_, _) =>
			{
				ApplyPreset(preset);
				DialogResult = DialogResult.OK;
				Close();
			};
			infoPanel.Controls.Add(btnApply);
			lblName.SendToBack();

			card.Controls.Add(infoPanel);
			infoPanel.BringToFront();
			return card;
		}

		private void ApplyPreset(SubtitlePreset preset)
		{
			// 选用本机预设时自动关闭云端字幕开关（保留用户已叠加的粒子/边框/动画元素）
			if (_settings.CloudStyle != null)
			{
				_settings.CloudStyle.UseCloudSubtitle = false;
			}
			preset.ApplyToSettings(_settings);
			_settings.Save();
			_onPresetSelected?.Invoke();
		}

		// 微型 9:16 手机屏幕高保真渲染控件
		private sealed class MiniSubtitleBox : Control
		{
			private readonly SubtitlePreset _preset;

			public MiniSubtitleBox(SubtitlePreset preset)
			{
				_preset = preset;
				SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
			}

			protected override void OnPaint(PaintEventArgs e)
			{
				base.OnPaint(e);
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.InterpolationMode = InterpolationMode.HighQualityBicubic;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

				int w = ClientSize.Width;
				int h = ClientSize.Height;
				if (w <= 10 || h <= 10) return;

				using (var bgBrush = _preset.DisplayMode == 5
					? new LinearGradientBrush(ClientRectangle, Color.FromArgb(117, 199, 239), Color.FromArgb(235, 244, 231), 90f)
					: new LinearGradientBrush(ClientRectangle, Color.FromArgb(24, 36, 58), Color.FromArgb(10, 15, 28), 90f))
				{
					g.FillRectangle(bgBrush, ClientRectangle);
				}

				using (var borderPen = new Pen(Color.FromArgb(40, 56, 84), 1f))
				{
					g.DrawRectangle(borderPen, 0, 0, w - 1, h - 1);
				}

				string fontFamilyName = SubtitlePresetCatalog.ResolveInstalledFont(_preset.FontFamily);
				FontStyle fontStyle = (_preset.Bold ? FontStyle.Bold : FontStyle.Regular) | (_preset.Italic ? FontStyle.Italic : FontStyle.Regular);
				Color textCol = _preset.PreviewTextColor;
				Color strokeCol = _preset.PreviewStrokeColor;
				Color shadowCol = _preset.PreviewShadowColor;
				float strokeW = _preset.OutlineWidth > 0 ? Math.Max(1.8f, _preset.OutlineWidth * 0.55f) : 0f;

				if (_preset.DisplayMode == 6)
				{
					float fontSize = 14.5f;
					using var font = new Font(fontFamilyName, fontSize, fontStyle, GraphicsUnit.Pixel);
					string l1 = "Nos dias dezesseis,";
					string l2a = "dezessete ";
					string l2b = "e";
					float lineH = fontSize * 1.32f;
					float y1 = h * 0.43f;
					float y2 = y1 + lineH;
					DrawOutlinedCenteredLine(g, l1, font, w / 2f, y1, textCol, strokeCol, strokeW, shadowCol);
					float w2a = g.MeasureString(l2a, font).Width;
					float w2b = g.MeasureString(l2b, font).Width;
					float l2X = (w - (w2a + w2b)) / 2f;
					DrawOutlinedWordAt(g, l2a, font, l2X, y2, textCol, strokeCol, strokeW, shadowCol);
					DrawOutlinedWordAt(g, l2b, font, l2X + w2a - 2f, y2, _preset.PreviewHighlightTextColor, strokeCol, strokeW, shadowCol);
					DrawMiniCursor(g, l2X + w2a + w2b + 2f, y2 + fontSize * 0.42f, _preset.CursorStyle);
				}
				else if (_preset.DisplayMode == 7)
				{
					float fontSize = 12.2f;
					using var font = new Font(fontFamilyName, fontSize, fontStyle, GraphicsUnit.Pixel);
					string[] lines = { "Nos dias 16,", "17 e 18", "de novembro, a" };
					float lineH = fontSize * 1.54f;
					float startY = h * 0.34f;
					Color barBase = ScriptBatchSettings.ParseToColor(_preset.ScrollPanelColorHex, Color.FromArgb(46, 30, 66));
					int barAlpha = Math.Max(30, Math.Min(245, (int)Math.Round(_preset.ScrollPanelOpacity * 2.55)));
					for (int i = 0; i < lines.Length; i++)
					{
						float ly = startY + i * lineH;
						float lw = g.MeasureString(lines[i], font).Width;
						if (_preset.ScrollPanelEnabled)
						{
							var barRect = new RectangleF((w - lw) / 2f - 10f, ly - 2f, lw + 20f, fontSize + 6f);
							using var barBrush = new SolidBrush(Color.FromArgb(barAlpha, barBase));
							using var barPath = GetRoundedRectPath(barRect, 5f);
							g.FillPath(barBrush, barPath);
						}
						DrawOutlinedCenteredLine(g, lines[i], font, w / 2f, ly, textCol, strokeCol, strokeW * 0.7f, shadowCol);
						if (i == lines.Length - 1)
						{
							float lx = (w - lw) / 2f;
							DrawMiniCursor(g, lx + lw * 0.42f, ly + fontSize * 0.65f, _preset.CursorStyle);
						}
					}
				}
				else if (_preset.DisplayMode == 8)
				{
					float fontSize = 12.5f;
					using var font = new Font(fontFamilyName, fontSize, fontStyle, GraphicsUnit.Pixel);
					string[] lines = { "Que o Senhor", "cure as feridas", "do teu coração e" };
					float lineH = fontSize * 1.34f;
					float startY = h * 0.36f;
					int boxAlpha = Math.Max(40, Math.Min(255, (int)Math.Round(_preset.HighlightBoxOpacity * 2.55)));
					for (int i = 0; i < lines.Length; i++)
					{
						float ly = startY + i * lineH;
						float lw = g.MeasureString(lines[i], font).Width;
						if (i <= 1 && _preset.HighlightBoxEnabled)
						{
							float ribbonW = i == 0 ? lw : lw * 0.68f;
							float lx = (w - lw) / 2f;
							var ribRect = new RectangleF(lx - 4f, ly - 1f, ribbonW + 8f, fontSize + 3f);
							using var ribBrush = new SolidBrush(Color.FromArgb(boxAlpha, _preset.PreviewHighlightBgColor));
							g.FillRectangle(ribBrush, ribRect);
						}
						DrawOutlinedCenteredLine(g, lines[i], font, w / 2f, ly, textCol, strokeCol, strokeW, shadowCol);
					}
				}
				else if (_preset.DisplayMode == 5)
				{
					using var font = new Font(fontFamilyName, 14.5f, fontStyle, GraphicsUnit.Pixel);
					string first = "DIOS";
					string rest = " TE BENDIGA";
					float firstW = g.MeasureString(first, font).Width;
					float restW = g.MeasureString(rest, font).Width;
					float x = (w - firstW - restW) / 2f;
					float y = h * 0.49f;
					if (_preset.HasBox)
					{
						var panelRect = new RectangleF(x - 8f, y - 4f, firstW + restW + 16f, font.GetHeight(g) + 8f);
						using var panelBrush = new SolidBrush(_preset.PreviewBoxColor);
						g.FillRectangle(panelBrush, panelRect);
					}
					DrawOutlinedWordAt(g, first, font, x, y, _preset.PreviewHighlightTextColor, strokeCol, strokeW, shadowCol);
					DrawOutlinedWordAt(g, rest, font, x + firstW, y, textCol, strokeCol, strokeW, shadowCol);
				}
				else if (_preset.DisplayMode == 4)
				{
					float fontSize = 11.5f;
					using var font = new Font(fontFamilyName, fontSize, _preset.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
					string[] lines = { "Acalma o coração,", "enxuga a lágrima", "e renova a fé" };
					float lineH = fontSize * 1.38f;
					float startY = h * 0.34f;
					if (_preset.ScrollPanelEnabled)
					{
						Color panelBase = ScriptBatchSettings.ParseToColor(_preset.ScrollPanelColorHex, Color.FromArgb(234, 230, 223));
						int alpha = Math.Max(30, Math.Min(245, (int)Math.Round(_preset.ScrollPanelOpacity * 2.55)));
						var panelRect = new RectangleF(w * 0.07f, startY - 8f, w * 0.86f, lines.Length * lineH + 16f);
						using var panelBrush = new SolidBrush(Color.FromArgb(alpha, panelBase));
						using var panelPath = GetRoundedRectPath(panelRect, 6f);
						g.FillPath(panelBrush, panelPath);
					}
					for (int i = 0; i < lines.Length; i++)
					{
						DrawOutlinedCenteredLine(g, lines[i], font, w / 2f, startY + i * lineH, textCol, strokeCol, strokeW, shadowCol);
					}
				}
				else if (_preset.DisplayMode == 3)
				{
					float fontSize = 14.5f;
					using var font = new Font(fontFamilyName, fontSize, _preset.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
					string word1 = "Em nome";
					string word2 = "de";
					string word3 = "Jesus";
					float line1Y = h * 0.45f;
					float line2Y = line1Y + fontSize * 1.35f;
					DrawOutlinedCenteredLine(g, word1, font, w / 2f, line1Y, textCol, strokeCol, strokeW, shadowCol);
					var sz2 = g.MeasureString(word2, font);
					var sz3 = g.MeasureString(word3, font);
					float gap = 4f;
					float totalW = sz2.Width + gap + sz3.Width;
					float startX = (w - totalW) / 2f;
					if (_preset.HighlightBoxEnabled)
					{
						var boxRect = new RectangleF(startX - 4f, line2Y - 2f, sz2.Width + 8f, fontSize + 6f);
						int boxAlpha = Math.Max(40, Math.Min(255, (int)Math.Round(_preset.HighlightBoxOpacity * 2.55)));
						using var boxBrush = new SolidBrush(Color.FromArgb(boxAlpha, _preset.PreviewHighlightBgColor));
						using var boxPath = GetRoundedRectPath(boxRect, 4f);
						g.FillPath(boxBrush, boxPath);
					}
					DrawOutlinedWordAt(g, word2, font, startX, line2Y, _preset.PreviewHighlightTextColor, strokeCol, strokeW, shadowCol);
					DrawOutlinedWordAt(g, word3, font, startX + sz2.Width + gap, line2Y, textCol, strokeCol, strokeW, shadowCol);
				}
				else
				{
					float fontSize = _preset.Category == "Canva花字" ? 17f : 14.5f;
					using var font = new Font(fontFamilyName, fontSize, _preset.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
					string sampleLine1 = _preset.Category == "Canva花字" ? "CANVA" : "PARE TUDO";
					string sampleLine2 = _preset.Category == "Canva花字" ? "POP STYLE" : "AGORA";
					float line1Y = h * 0.44f;
					float line2Y = line1Y + fontSize * 1.32f;
					if (_preset.HasBox)
					{
						var sz1 = g.MeasureString(sampleLine1, font);
						var sz2 = g.MeasureString(sampleLine2, font);
						float maxW = Math.Max(sz1.Width, sz2.Width);
						var boxRect = new RectangleF((w - maxW) / 2f - 10f, line1Y - 5f, maxW + 20f, fontSize * 2.65f + 10f);
						using var boxBrush = new SolidBrush(_preset.PreviewBoxColor);
						using var boxPath = GetRoundedRectPath(boxRect, 6f);
						g.FillPath(boxBrush, boxPath);
					}
					Color line2Color = _preset.DisplayMode == 1 ? _preset.PreviewHighlightTextColor : textCol;
					DrawOutlinedCenteredLine(g, sampleLine1, font, w / 2f, line1Y, textCol, strokeCol, strokeW, shadowCol);
					DrawOutlinedCenteredLine(g, sampleLine2, font, w / 2f, line2Y, line2Color, strokeCol, strokeW, shadowCol);
				}
			}

			private static void DrawOutlinedCenteredLine(Graphics g, string text, Font font, float centerX, float topY, Color fillCol, Color strokeCol, float strokeW, Color shadowCol)
			{
				using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
				using var path = new GraphicsPath();
				path.AddString(text, font.FontFamily, (int)font.Style, font.Size, new PointF(centerX, topY), sf);
				if (shadowCol != Color.Transparent && shadowCol.A > 0)
				{
					using var shMatrix = new Matrix();
					shMatrix.Translate(1.5f, 1.8f);
					using var shPath = (GraphicsPath)path.Clone();
					shPath.Transform(shMatrix);
					using var shBrush = new SolidBrush(Color.FromArgb(160, shadowCol));
					g.FillPath(shBrush, shPath);
				}
				if (strokeW > 0.1f && strokeCol != Color.Transparent)
				{
					using var pen = new Pen(strokeCol, strokeW) { LineJoin = LineJoin.Round };
					g.DrawPath(pen, path);
				}
				using var brush = new SolidBrush(fillCol);
				g.FillPath(brush, path);
			}

			private static void DrawOutlinedWordAt(Graphics g, string text, Font font, float leftX, float topY, Color fillCol, Color strokeCol, float strokeW, Color shadowCol)
			{
				using var path = new GraphicsPath();
				path.AddString(text, font.FontFamily, (int)font.Style, font.Size, new PointF(leftX, topY), StringFormat.GenericDefault);
				if (shadowCol != Color.Transparent && shadowCol.A > 0)
				{
					using var shMatrix = new Matrix();
					shMatrix.Translate(1.5f, 1.8f);
					using var shPath = (GraphicsPath)path.Clone();
					shPath.Transform(shMatrix);
					using var shBrush = new SolidBrush(Color.FromArgb(160, shadowCol));
					g.FillPath(shBrush, shPath);
				}
				if (strokeW > 0.1f && strokeCol != Color.Transparent)
				{
					using var pen = new Pen(strokeCol, strokeW) { LineJoin = LineJoin.Round };
					g.DrawPath(pen, path);
				}
				using var brush = new SolidBrush(fillCol);
				g.FillPath(brush, path);
			}

			private static void DrawMiniCursor(Graphics g, float cx, float cy, int cursorStyle)
			{
				if (cursorStyle == 1)
				{
					using var stemPen = new Pen(Color.FromArgb(46, 158, 67), 1.8f);
					g.DrawLine(stemPen, cx - 1f, cy + 1f, cx - 8f, cy + 9f);
					using var leafBrush = new SolidBrush(Color.FromArgb(52, 199, 89));
					g.FillEllipse(leafBrush, cx - 8f, cy + 2f, 5f, 3.5f);
					using var petalBrush = new SolidBrush(Color.FromArgb(230, 38, 32));
					using var petalPen = new Pen(Color.FromArgb(26, 13, 13), 1f);
					double[] degs = { -82, 12, 100, -168 };
					foreach (double d in degs)
					{
						double rad = d * Math.PI / 180.0;
						float px = cx + (float)(Math.Cos(rad) * 4.6);
						float py = cy + (float)(Math.Sin(rad) * 4.6);
						g.FillEllipse(petalBrush, px - 4.4f, py - 4.4f, 8.8f, 8.8f);
						g.DrawEllipse(petalPen, px - 4.4f, py - 4.4f, 8.8f, 8.8f);
					}
					using var darkBrush = new SolidBrush(Color.FromArgb(26, 13, 13));
					using var goldBrush = new SolidBrush(Color.FromArgb(255, 216, 51));
					g.FillEllipse(darkBrush, cx - 2.6f, cy - 2.6f, 5.2f, 5.2f);
					g.FillEllipse(goldBrush, cx - 1.8f, cy - 1.8f, 3.6f, 3.6f);
					g.FillEllipse(darkBrush, cx - 0.9f, cy - 0.9f, 1.8f, 1.8f);
				}
				else if (cursorStyle == 2)
				{
					var state = g.Save();
					g.TranslateTransform(cx, cy);
					g.RotateTransform(-45f);
					using var goldBrush = new SolidBrush(Color.FromArgb(255, 224, 51));
					g.FillPolygon(goldBrush, new[] { new PointF(0f, 0f), new PointF(5f, -1.8f), new PointF(5f, 1.8f) });
					using var bodyBrush = new SolidBrush(Color.FromArgb(30, 27, 36));
					using var rimPen = new Pen(Color.FromArgb(245, 197, 66), 1.1f);
					g.FillRectangle(bodyBrush, 4.5f, -1.8f, 16f, 3.6f);
					g.DrawRectangle(rimPen, 4.5f, -1.8f, 16f, 3.6f);
					g.Restore(state);
				}
				else if (cursorStyle == 3)
				{
					using var starBrush = new SolidBrush(Color.FromArgb(255, 232, 110));
					PointF[] pts =
					{
						new PointF(cx, cy - 7f), new PointF(cx + 2f, cy - 2f),
						new PointF(cx + 7f, cy), new PointF(cx + 2f, cy + 2f),
						new PointF(cx, cy + 7f), new PointF(cx - 2f, cy + 2f),
						new PointF(cx - 7f, cy), new PointF(cx - 2f, cy - 2f)
					};
					g.FillPolygon(starBrush, pts);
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
