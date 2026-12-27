using System;
using System.Drawing;
using System.Windows.Forms;
using VideoBatchMerger.ScriptBatch;

namespace VideoBatchMerger.CloudStyle
{
	/// <summary>
	/// 前台右侧栏「云端特效实时微调」面板（文案成片与智能合成共用）：
	/// 选好云端特效后可边看 9:16 实时预览边拖滑杆调位置 / 大小 / 透明度 / 暗化蒙版，
	/// 并与预览画布的鼠标拖拽和 Ctrl+滚轮缩放实时双向同步。
	/// </summary>
	public sealed class CloudFxInspectorControl : FlowLayoutPanel
	{
		private static Color BgCard => UiAppearanceManager.Palette.CardBg;
		private static Color BgSubCard => UiAppearanceManager.Palette.CardAltBg;
		private static Color BorderCol => UiAppearanceManager.Palette.BorderStrong;
		private static Color AccentBlue => UiAppearanceManager.Palette.AccentPrimary;
		private static Color TextPrimary => UiAppearanceManager.Palette.TextPrimary;
		private static Color TextMuted => UiAppearanceManager.Palette.TextMuted;

		private readonly Func<ScriptBatchSettings> _getSettings;
		private readonly Action _onLiveChanged;
		private readonly Action _onCommitted;
		private readonly Action _onOpenCloudPicker;

		private bool _isSyncing;

		private Label _lblEmptyHint;
		private Button _btnClearAllFx;
		private Button _btnResetFx;

		// 云端字幕蒙版快捷行
		private Panel _pnlSubMask;
		private Label _lblSubTitle;
		private CheckBox _chkGlobalMask;

		// 动画元素子区
		private Panel _pnlElement;
		private Label _lblElemTitle;
		private Label _lblElemX;
		private TrackBar _trkElemX;
		private Label _lblElemY;
		private TrackBar _trkElemY;
		private Label _lblElemScale;
		private TrackBar _trkElemScale;
		private Label _lblElemOpacity;
		private TrackBar _trkElemOpacity;

		// 粒子特效子区
		private Panel _pnlParticle;
		private Label _lblPartTitle;
		private Label _lblPartX;
		private TrackBar _trkPartX;
		private Label _lblPartY;
		private TrackBar _trkPartY;
		private Label _lblPartScale;
		private TrackBar _trkPartScale;
		private Label _lblPartOpacity;
		private TrackBar _trkPartOpacity;

		// 动态边框子区
		private Panel _pnlBorder;
		private Label _lblBordTitle;
		private Label _lblBordScale;
		private TrackBar _trkBordScale;
		private Label _lblBordOpacity;
		private TrackBar _trkBordOpacity;

		public CloudFxInspectorControl(
			Func<ScriptBatchSettings> getSettings,
			Action onLiveChanged,
			Action onCommitted,
			Action onOpenCloudPicker)
		{
			_getSettings = getSettings;
			_onLiveChanged = onLiveChanged;
			_onCommitted = onCommitted;
			_onOpenCloudPicker = onOpenCloudPicker;

			AutoSize = true;
			AutoSizeMode = AutoSizeMode.GrowAndShrink;
			FlowDirection = FlowDirection.TopDown;
			WrapContents = false;
			Width = 300;
			BackColor = Color.Transparent;
			Margin = new Padding(0);
			Padding = new Padding(0, 2, 0, 4);

			BuildUi();
		}

		private CloudStyleConfig GetCfg()
		{
			var s = _getSettings?.Invoke();
			if (s == null) return new CloudStyleConfig();
			return s.CloudStyle ?? (s.CloudStyle = new CloudStyleConfig());
		}

		private void BuildUi()
		{
			// 顶部操作条
			var topBtns = new FlowLayoutPanel
			{
				AutoSize = true,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				Margin = new Padding(0, 0, 0, 6)
			};

			var btnPick = MakeBtn("☁️ 选/换云端特效", AccentBlue, Color.White, 122, 26);
			btnPick.Click += (_, _) => _onOpenCloudPicker?.Invoke();

			_btnClearAllFx = MakeBtn("🧹 清空特效", UiAppearanceManager.Palette.SemanticDanger, Color.White, 84, 26);
			_btnClearAllFx.Click += (_, _) =>
			{
				var cfg = GetCfg();
				cfg.ParticleCode = cfg.ParticleTitle = string.Empty;
				cfg.BorderCode = cfg.BorderTitle = string.Empty;
				cfg.ElementCode = cfg.ElementTitle = string.Empty;
				cfg.ElementXPercent = cfg.ElementYPercent = -1f;
				CloudStyleClient.InvalidatePreviewCache();
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			};

			_btnResetFx = MakeBtn("↺ 复位", UiAppearanceManager.Palette.CardAltBg, TextPrimary, 66, 26);
			_btnResetFx.Click += (_, _) =>
			{
				var cfg = GetCfg();
				cfg.ParticleXPercent = 50f;
				cfg.ParticleYPercent = 50f;
				cfg.ParticleScalePercent = 100;
				cfg.ParticleOpacityPercent = 100;
				cfg.BorderScalePercent = 100;
				cfg.BorderOpacityPercent = 100;
				cfg.ElementPosition = 1;
				cfg.ElementXPercent = -1f;
				cfg.ElementYPercent = -1f;
				cfg.ElementScalePercent = 30;
				cfg.ElementOpacityPercent = 100;
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			};

			topBtns.Controls.Add(btnPick);
			topBtns.Controls.Add(_btnClearAllFx);
			topBtns.Controls.Add(_btnResetFx);
			Controls.Add(topBtns);

			_lblEmptyHint = new Label
			{
				Text = "当前未选用云端特效。点上方【☁️ 选/换云端特效】挑好动画元素 / 粒子 / 边框后，可在此边看 9:16 预览边拖滑杆微调。",
				AutoSize = false,
				Width = 294,
				Height = 42,
				ForeColor = TextMuted,
				Font = new Font("Microsoft YaHei UI", 8.0f),
				Margin = new Padding(0, 0, 0, 4)
			};
			Controls.Add(_lblEmptyHint);

			// 1. 云端字幕暗化蒙版开关
			_pnlSubMask = MakeSubCard();
			var subFlow = MakeInnerFlow();
			var subHead = MakeHeaderRow("💬 云端字幕", UiAppearanceManager.Palette.SemanticInfo, out _lblSubTitle, () =>
			{
				var cfg = GetCfg();
				cfg.UseCloudSubtitle = false;
				cfg.SubtitleCode = cfg.SubtitleTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			});
			subFlow.Controls.Add(subHead);

			_chkGlobalMask = new CheckBox
			{
				Text = "启用云端原版暗化蒙版（默认关闭，保持原画亮度）",
				AutoSize = true,
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 7.9f),
				Margin = new Padding(0, 2, 0, 2)
			};
			_chkGlobalMask.CheckedChanged += (_, _) =>
			{
				if (_isSyncing) return;
				GetCfg().EnableGlobalMask = _chkGlobalMask.Checked;
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			};
			subFlow.Controls.Add(_chkGlobalMask);
			_pnlSubMask.Controls.Add(subFlow);
			Controls.Add(_pnlSubMask);

			// 2. 动画元素子区
			_pnlElement = MakeSubCard();
			var elemFlow = MakeInnerFlow();
			elemFlow.Controls.Add(MakeHeaderRow("🎀 动画元素", UiAppearanceManager.Palette.SemanticWarning, out _lblElemTitle, () =>
			{
				var cfg = GetCfg();
				cfg.ElementCode = cfg.ElementTitle = string.Empty;
				cfg.ElementXPercent = cfg.ElementYPercent = -1f;
				CloudStyleClient.InvalidatePreviewCache();
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			}));

			_lblElemX = MakeSliderLabel("↔️ 水平位置 X: 82%");
			_trkElemX = MakeTrackBar(0, 100, 82, val =>
			{
				var cfg = GetCfg();
				cfg.ElementXPercent = val;
				if (cfg.ElementYPercent < 0) cfg.ElementYPercent = ResolvePresetY(cfg.ElementPosition);
				_lblElemX.Text = $"↔️ 水平位置 X: {val}%";
			});
			elemFlow.Controls.Add(_lblElemX);
			elemFlow.Controls.Add(_trkElemX);

			_lblElemY = MakeSliderLabel("↕️ 垂直位置 Y: 15%");
			_trkElemY = MakeTrackBar(0, 100, 15, val =>
			{
				var cfg = GetCfg();
				cfg.ElementYPercent = val;
				if (cfg.ElementXPercent < 0) cfg.ElementXPercent = ResolvePresetX(cfg.ElementPosition);
				_lblElemY.Text = $"↕️ 垂直位置 Y: {val}%";
			});
			elemFlow.Controls.Add(_lblElemY);
			elemFlow.Controls.Add(_trkElemY);

			var elemPresets = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
			void AddElemPos(string text, int posIdx, int w = 52)
			{
				var b = MakeBtn(text, UiAppearanceManager.Palette.CardBg, TextPrimary, w, 22);
				b.Font = new Font("Microsoft YaHei UI", 7.6f);
				b.Click += (_, _) =>
				{
					var cfg = GetCfg();
					cfg.ElementPosition = posIdx;
					cfg.ElementXPercent = -1f;
					cfg.ElementYPercent = -1f;
					RefreshFromSettings();
					_onLiveChanged?.Invoke();
					_onCommitted?.Invoke();
				};
				elemPresets.Controls.Add(b);
			}
			AddElemPos("↖左上", 0);
			AddElemPos("↗右上", 1);
			AddElemPos("🎯居中", 4, 54);
			AddElemPos("↙左下", 2);
			AddElemPos("↘右下", 3);
			elemFlow.Controls.Add(elemPresets);

			_lblElemScale = MakeSliderLabel("🔍 缩放大小: 30%");
			_trkElemScale = MakeTrackBar(10, 100, 30, val =>
			{
				GetCfg().ElementScalePercent = val;
				_lblElemScale.Text = $"🔍 缩放大小: {val}%";
			});
			elemFlow.Controls.Add(_lblElemScale);
			elemFlow.Controls.Add(_trkElemScale);

			_lblElemOpacity = MakeSliderLabel("🌓 透明度: 100%");
			_trkElemOpacity = MakeTrackBar(10, 100, 100, val =>
			{
				GetCfg().ElementOpacityPercent = val;
				_lblElemOpacity.Text = $"🌓 透明度: {val}%";
			});
			elemFlow.Controls.Add(_lblElemOpacity);
			elemFlow.Controls.Add(_trkElemOpacity);

			_pnlElement.Controls.Add(elemFlow);
			Controls.Add(_pnlElement);

			// 3. 粒子特效子区
			_pnlParticle = MakeSubCard();
			var partFlow = MakeInnerFlow();
			partFlow.Controls.Add(MakeHeaderRow("✨ 粒子特效", UiAppearanceManager.Palette.SemanticInfo, out _lblPartTitle, () =>
			{
				var cfg = GetCfg();
				cfg.ParticleCode = cfg.ParticleTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			}));

			_lblPartX = MakeSliderLabel("↔️ 中心位置 X: 50%");
			_trkPartX = MakeTrackBar(0, 100, 50, val =>
			{
				GetCfg().ParticleXPercent = val;
				_lblPartX.Text = $"↔️ 中心位置 X: {val}%";
			});
			partFlow.Controls.Add(_lblPartX);
			partFlow.Controls.Add(_trkPartX);

			var partYRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
			_lblPartY = MakeSliderLabel("↕️ 中心位置 Y: 50%");
			var btnPartCenter = MakeBtn("🎯 居中", UiAppearanceManager.Palette.CardBg, TextPrimary, 54, 20);
			btnPartCenter.Font = new Font("Microsoft YaHei UI", 7.4f);
			btnPartCenter.Margin = new Padding(12, 0, 0, 0);
			btnPartCenter.Click += (_, _) =>
			{
				var cfg = GetCfg();
				cfg.ParticleXPercent = 50f;
				cfg.ParticleYPercent = 50f;
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			};
			partYRow.Controls.Add(_lblPartY);
			partYRow.Controls.Add(btnPartCenter);
			partFlow.Controls.Add(partYRow);

			_trkPartY = MakeTrackBar(0, 100, 50, val =>
			{
				GetCfg().ParticleYPercent = val;
				_lblPartY.Text = $"↕️ 中心位置 Y: {val}%";
			});
			partFlow.Controls.Add(_trkPartY);

			_lblPartScale = MakeSliderLabel("🔍 粒子缩放: 100%");
			_trkPartScale = MakeTrackBar(40, 140, 100, val =>
			{
				GetCfg().ParticleScalePercent = val;
				_lblPartScale.Text = $"🔍 粒子缩放: {val}%";
			});
			partFlow.Controls.Add(_lblPartScale);
			partFlow.Controls.Add(_trkPartScale);

			_lblPartOpacity = MakeSliderLabel("🌓 粒子透明度: 100%");
			_trkPartOpacity = MakeTrackBar(10, 100, 100, val =>
			{
				GetCfg().ParticleOpacityPercent = val;
				_lblPartOpacity.Text = $"🌓 粒子透明度: {val}%";
			});
			partFlow.Controls.Add(_lblPartOpacity);
			partFlow.Controls.Add(_trkPartOpacity);

			_pnlParticle.Controls.Add(partFlow);
			Controls.Add(_pnlParticle);

			// 4. 动态边框子区
			_pnlBorder = MakeSubCard();
			var bordFlow = MakeInnerFlow();
			bordFlow.Controls.Add(MakeHeaderRow("🖼️ 动态边框", UiAppearanceManager.Palette.SemanticSuccess, out _lblBordTitle, () =>
			{
				var cfg = GetCfg();
				cfg.BorderCode = cfg.BorderTitle = string.Empty;
				CloudStyleClient.InvalidatePreviewCache();
				RefreshFromSettings();
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			}));

			_lblBordScale = MakeSliderLabel("🔍 边框缩放: 100%");
			_trkBordScale = MakeTrackBar(75, 120, 100, val =>
			{
				GetCfg().BorderScalePercent = val;
				_lblBordScale.Text = $"🔍 边框缩放: {val}%";
			});
			bordFlow.Controls.Add(_lblBordScale);
			bordFlow.Controls.Add(_trkBordScale);

			_lblBordOpacity = MakeSliderLabel("🌓 边框透明度: 100%");
			_trkBordOpacity = MakeTrackBar(10, 100, 100, val =>
			{
				GetCfg().BorderOpacityPercent = val;
				_lblBordOpacity.Text = $"🌓 边框透明度: {val}%";
			});
			bordFlow.Controls.Add(_lblBordOpacity);
			bordFlow.Controls.Add(_trkBordOpacity);

			_pnlBorder.Controls.Add(bordFlow);
			Controls.Add(_pnlBorder);
		}

		public void RefreshFromSettings()
		{
			_isSyncing = true;
			try
			{
				var cfg = GetCfg();
				bool hasSub = cfg.HasCloudSubtitle;
				bool hasElem = !string.IsNullOrWhiteSpace(cfg.ElementCode);
				bool hasPart = !string.IsNullOrWhiteSpace(cfg.ParticleCode);
				bool hasBord = !string.IsNullOrWhiteSpace(cfg.BorderCode);
				bool hasAnyFx = hasElem || hasPart || hasBord;

				_lblEmptyHint.Visible = !hasSub && !hasAnyFx;
				_btnClearAllFx.Enabled = hasAnyFx;
				_btnResetFx.Enabled = hasAnyFx;

				_pnlSubMask.Visible = hasSub;
				if (hasSub)
				{
					_lblSubTitle.Text = $"💬 [{cfg.SubtitleCode}] {Truncate(cfg.SubtitleTitle, 14)}";
					_chkGlobalMask.Checked = cfg.EnableGlobalMask;
				}

				_pnlElement.Visible = hasElem;
				if (hasElem)
				{
					_lblElemTitle.Text = $"🎀 [{cfg.ElementCode}] {Truncate(cfg.ElementTitle, 14)}";
					int ex = cfg.ElementXPercent >= 0 ? ClampInt((int)Math.Round(cfg.ElementXPercent), 0, 100) : ResolvePresetX(cfg.ElementPosition);
					int ey = cfg.ElementYPercent >= 0 ? ClampInt((int)Math.Round(cfg.ElementYPercent), 0, 100) : ResolvePresetY(cfg.ElementPosition);
					int esc = ClampInt(cfg.ElementScalePercent <= 0 ? 30 : cfg.ElementScalePercent, 10, 100);
					int eop = ClampInt(cfg.ElementOpacityPercent <= 0 ? 100 : cfg.ElementOpacityPercent, 10, 100);
					_trkElemX.Value = ex;
					_lblElemX.Text = $"↔️ 水平位置 X: {ex}%";
					_trkElemY.Value = ey;
					_lblElemY.Text = $"↕️ 垂直位置 Y: {ey}%";
					_trkElemScale.Value = esc;
					_lblElemScale.Text = $"🔍 缩放大小: {esc}%";
					_trkElemOpacity.Value = eop;
					_lblElemOpacity.Text = $"🌓 透明度: {eop}%";
				}

				_pnlParticle.Visible = hasPart;
				if (hasPart)
				{
					_lblPartTitle.Text = $"✨ [{cfg.ParticleCode}] {Truncate(cfg.ParticleTitle, 14)}";
					int px = ClampInt((int)Math.Round(cfg.ParticleXPercent), 0, 100);
					int py = ClampInt((int)Math.Round(cfg.ParticleYPercent), 0, 100);
					int psc = ClampInt(cfg.ParticleScalePercent <= 0 ? 100 : cfg.ParticleScalePercent, 40, 140);
					int pop = ClampInt(cfg.ParticleOpacityPercent <= 0 ? 100 : cfg.ParticleOpacityPercent, 10, 100);
					_trkPartX.Value = px;
					_lblPartX.Text = $"↔️ 中心位置 X: {px}%";
					_trkPartY.Value = py;
					_lblPartY.Text = $"↕️ 中心位置 Y: {py}%";
					_trkPartScale.Value = psc;
					_lblPartScale.Text = $"🔍 粒子缩放: {psc}%";
					_trkPartOpacity.Value = pop;
					_lblPartOpacity.Text = $"🌓 粒子透明度: {pop}%";
				}

				_pnlBorder.Visible = hasBord;
				if (hasBord)
				{
					_lblBordTitle.Text = $"🖼️ [{cfg.BorderCode}] {Truncate(cfg.BorderTitle, 14)}";
					int bsc = ClampInt(cfg.BorderScalePercent <= 0 ? 100 : cfg.BorderScalePercent, 75, 120);
					int bop = ClampInt(cfg.BorderOpacityPercent <= 0 ? 100 : cfg.BorderOpacityPercent, 10, 100);
					_trkBordScale.Value = bsc;
					_lblBordScale.Text = $"🔍 边框缩放: {bsc}%";
					_trkBordOpacity.Value = bop;
					_lblBordOpacity.Text = $"🌓 边框透明度: {bop}%";
				}
			}
			finally
			{
				_isSyncing = false;
			}
		}

		private Panel MakeSubCard()
		{
			return new Panel
			{
				Width = 294,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				BackColor = BgSubCard,
				Padding = new Padding(8, 6, 8, 6),
				Margin = new Padding(0, 0, 0, 6)
			};
		}

		private FlowLayoutPanel MakeInnerFlow()
		{
			return new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				Width = 278,
				Margin = Padding.Empty
			};
		}

		private Panel MakeHeaderRow(string fallbackTitle, Color accent, out Label lblTitle, Action onClear)
		{
			var row = new Panel { Width = 278, Height = 22, Margin = new Padding(0, 0, 0, 2) };
			lblTitle = new Label
			{
				Text = fallbackTitle,
				Dock = DockStyle.Fill,
				ForeColor = accent,
				Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold),
				AutoEllipsis = true,
				TextAlign = ContentAlignment.MiddleLeft
			};
			var btnX = new Button
			{
				Text = "× 清除",
				Dock = DockStyle.Right,
				Width = 52,
				Height = 20,
				FlatStyle = FlatStyle.Flat,
				BackColor = BgCard,
				ForeColor = UiAppearanceManager.Palette.SemanticDanger,
				Font = new Font("Microsoft YaHei UI", 7.4f, FontStyle.Bold),
				Cursor = Cursors.Hand
			};
			btnX.FlatAppearance.BorderSize = 0;
			btnX.Click += (_, _) => onClear?.Invoke();
			row.Controls.Add(lblTitle);
			row.Controls.Add(btnX);
			return row;
		}

		private Label MakeSliderLabel(string text)
		{
			return new Label
			{
				Text = text,
				AutoSize = true,
				ForeColor = TextPrimary,
				Font = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Bold),
				Margin = new Padding(0, 2, 0, 0)
			};
		}

		private TrackBar MakeTrackBar(int min, int max, int defVal, Action<int> onValue)
		{
			var trk = new TrackBar
			{
				Minimum = min,
				Maximum = max,
				Value = ClampInt(defVal, min, max),
				Width = 274,
				Height = 24,
				TickStyle = TickStyle.None,
				Margin = new Padding(0, 0, 0, 2)
			};
			trk.Scroll += (_, _) =>
			{
				if (_isSyncing) return;
				onValue(trk.Value);
				_onLiveChanged?.Invoke();
			};
			trk.MouseUp += (_, _) =>
			{
				if (_isSyncing) return;
				_onCommitted?.Invoke();
			};
			trk.KeyUp += (_, _) =>
			{
				if (_isSyncing) return;
				onValue(trk.Value);
				_onLiveChanged?.Invoke();
				_onCommitted?.Invoke();
			};
			return trk;
		}

		private static Button MakeBtn(string text, Color bg, Color fg, int w, int h)
		{
			var b = new Button
			{
				Text = text,
				Width = w,
				Height = h,
				BackColor = bg,
				ForeColor = fg,
				FlatStyle = FlatStyle.Flat,
				Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				Margin = new Padding(0, 0, 4, 0)
			};
			b.FlatAppearance.BorderSize = 0;
			return b;
		}

		private static int ResolvePresetX(int pos) => pos switch
		{
			0 => 18,
			1 => 82,
			2 => 18,
			3 => 82,
			_ => 50
		};

		private static int ResolvePresetY(int pos) => pos switch
		{
			0 => 15,
			1 => 15,
			2 => 82,
			3 => 82,
			_ => 50
		};

		private static int ClampInt(int v, int min, int max) => Math.Max(min, Math.Min(max, v));

		private static string Truncate(string s, int max)
		{
			if (string.IsNullOrEmpty(s)) return string.Empty;
			return s.Length <= max ? s : s.Substring(0, max) + "…";
		}
	}
}
