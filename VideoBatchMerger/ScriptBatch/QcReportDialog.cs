using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VideoBatchMerger.ScriptBatch
{
	internal sealed class QcReportDialog : Form
	{
		private readonly ScriptBatchItem _item;

		private static Color DarkBg => UiAppearanceManager.Palette.CanvasBg;
		private static Color CardBg => UiAppearanceManager.Palette.CardBg;
		private static Color BorderColor => UiAppearanceManager.Palette.CardAltBg;
		private static Color TextWhite => UiAppearanceManager.Palette.TextPrimary;
		private static Color TextMuted => UiAppearanceManager.Palette.TextMuted;
		private static Color AccentBlue => UiAppearanceManager.Palette.AccentPrimary;
		private static Color AccentGreen => UiAppearanceManager.Palette.SemanticSuccess;
		private static Color AccentRed => UiAppearanceManager.Palette.SemanticDanger;
		private static Color AccentYellow => UiAppearanceManager.Palette.SemanticWarning;

		public QcReportDialog(ScriptBatchItem item)
		{
			_item = item ?? throw new ArgumentNullException(nameof(item));

			Text = "📋 AI 4重质检雷达 · 全景诊断报告";
			Size = new Size(760, 580);
			MinimumSize = new Size(650, 480);
			StartPosition = FormStartPosition.CenterParent;
			BackColor = DarkBg;
			ForeColor = TextWhite;
			Font = new Font("Microsoft YaHei UI", 9.5f);
			ShowIcon = false;

			InitializeComponents();
			UiAppearanceManager.ApplyToForm(this);
		}

		private void InitializeComponents()
		{
			var mainLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
				Padding = new Padding(18)
			};
			mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76f));  // 顶部状态卡
			mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // 中部诊断详情文本区
			mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));  // 底部操作区

			// 1. 顶部状态卡
			var topCard = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = CardBg,
				Padding = new Padding(16, 12, 16, 12)
			};
			var lblTitle = new Label
			{
				Text = $"任务 #{_item.Id}  |  文案代码: {(_item.ScriptCode ?? "无")}  |  标题: {_item.ChineseTitle}",
				Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
				ForeColor = TextWhite,
				AutoSize = true,
				Location = new Point(16, 12)
			};
			var lblBadge = new Label
			{
				Text = string.IsNullOrEmpty(_item.QcBadge) ? "⚪ 未执行质检" : _item.QcBadge,
				Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
				ForeColor = GetBadgeColor(_item.QcBadge),
				AutoSize = true,
				Location = new Point(16, 40)
			};
			topCard.Controls.Add(lblTitle);
			topCard.Controls.Add(lblBadge);
			mainLayout.Controls.Add(topCard, 0, 0);

			// 2. 中部诊断详情文本区
			var detailBox = new RichTextBox
			{
				Dock = DockStyle.Fill,
				BackColor = CardBg,
				ForeColor = TextWhite,
				BorderStyle = BorderStyle.None,
				Font = new Font("Microsoft YaHei UI", 10f),
				ReadOnly = true,
				Margin = new Padding(0, 10, 0, 10)
			};

			string details = _item.QcDetails;
			if (string.IsNullOrWhiteSpace(details))
			{
				details = "【质检说明】\n本条目尚未执行全链路质检检测。\n\n批量成片渲染时，AI 4重质检雷达将全自动执行以下 4 项全景检测：\n" +
				          "1. 🎙️ 语音波形健康度与语速检测 (CPS 标准区间 12~17 字符/秒)\n" +
				          "2. 📝 字幕排版与视界安全区检测 (自动排查超长单句并智能折行)\n" +
				          "3. 🎞️ 视频渲染与音画对齐完整性检测 (严格核对时长与体积)\n" +
				          "4. 💡 专属优化实操建议 (针对语速/排版给出具体参数调节方案)";
			}
			detailBox.Text = details;
			mainLayout.Controls.Add(detailBox, 0, 1);

			// 3. 底部操作按钮
			var bottomFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.RightToLeft,
				Margin = new Padding(0)
			};

			var btnClose = new Button
			{
				Text = "我知道了",
				Width = 110,
				Height = 36,
				BackColor = AccentBlue,
				ForeColor = Color.White,
				FlatStyle = FlatStyle.Flat,
				Cursor = Cursors.Hand,
				DialogResult = DialogResult.OK
			};
			btnClose.FlatAppearance.BorderSize = 0;
			bottomFlow.Controls.Add(btnClose);

			if (File.Exists(_item.VideoOutputPath))
			{
				var btnOpenDir = new Button
				{
					Text = "📁 打开所在目录",
					Width = 130,
					Height = 36,
					BackColor = BorderColor,
					ForeColor = TextWhite,
					FlatStyle = FlatStyle.Flat,
					Cursor = Cursors.Hand,
					Margin = new Padding(0, 0, 10, 0)
				};
				btnOpenDir.FlatAppearance.BorderSize = 0;
				btnOpenDir.Click += (_, _) =>
				{
					try
					{
						Process.Start("explorer.exe", $"/select,{ScriptBatchComposer.QuoteArg(_item.VideoOutputPath)}");
					}
					catch { }
				};
				bottomFlow.Controls.Add(btnOpenDir);

				var btnPlay = new Button
				{
					Text = "▶️ 播放成品视频",
					Width = 130,
					Height = 36,
					BackColor = AccentGreen,
					ForeColor = Color.White,
					FlatStyle = FlatStyle.Flat,
					Cursor = Cursors.Hand,
					Margin = new Padding(0, 0, 10, 0)
				};
				btnPlay.FlatAppearance.BorderSize = 0;
				btnPlay.Click += (_, _) =>
				{
					try
					{
						Process.Start(new ProcessStartInfo(_item.VideoOutputPath) { UseShellExecute = true });
					}
					catch { }
				};
				bottomFlow.Controls.Add(btnPlay);
			}

			mainLayout.Controls.Add(bottomFlow, 0, 2);
			Controls.Add(mainLayout);
		}

		private static Color GetBadgeColor(string badge)
		{
			if (string.IsNullOrEmpty(badge)) return TextMuted;
			if (badge.Contains("合格")) return AccentGreen;
			if (badge.Contains("微调")) return AccentYellow;
			if (badge.Contains("异常") || badge.Contains("失败")) return AccentRed;
			return TextWhite;
		}
	}
}
