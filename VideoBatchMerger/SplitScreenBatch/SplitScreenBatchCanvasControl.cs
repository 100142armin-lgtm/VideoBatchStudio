using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VideoBatchMerger.SplitScreenBatch
{
	/// <summary>
	/// 交互式高保真可视化拼屏构图画布：
	/// - 与 FFmpeg 渲染共用同一套几何坐标，1:1 所见即所得
	/// - 普通格：点击选区、左键拖拽平移人物、滚轮缩放、双击重置
	/// - 画中画浮窗：支持双模式（调小窗位置大小 / 调窗内人物构图）、8 手柄缩放改宽高比、磁吸对齐参考线、圆角与独立描边、Reels/TikTok 安全区参考线
	/// </summary>
	internal sealed class SplitScreenBatchCanvasControl : Control
	{
		private enum PipDragHandle
		{
			None = 0,
			Move,
			NW,
			N,
			NE,
			E,
			SE,
			S,
			SW,
			W
		}

		private SplitScreenBatchTaskItem _task;
		private int _canvasW = 1080;
		private int _canvasH = 1920;
		private int _borderWidth = 0;
		private Color _borderColor = Color.White;
		private int _featherPx = 0;
		private int _selectedRegion = 0;
		private bool _isLocked = false;
		private bool _pipWindowEditMode = true;
		private bool _showSafeZoneGuide = false;

		private SplitScreenBatchSettings _wmSettings;
		private string _wmCacheKey = string.Empty;
		private Bitmap _wmCacheBmp;
		private Rectangle _wmControlRect = Rectangle.Empty;
		private Point _wmLastCanvasPos = Point.Empty;

		private bool _isDragging = false;
		private bool _isDraggingWm = false;
		private bool _wmHovered = false;
		private PipDragHandle _pipDragHandle = PipDragHandle.None;
		private RectangleF _pipDragStartNorm;
		private float? _snapGuideX;
		private float? _snapGuideY;

		private Point _dragStartMouse;
		private int _dragStartCropX;
		private int _dragStartCropY;
		private int _dragStartWmX;
		private int _dragStartWmY;
		private Rectangle _stageRect;

		private readonly Dictionary<string, Bitmap> _thumbCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, Bitmap> _blurCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

		public event Action<int> SelectedRegionChanged;
		public event Action<int> RegionViewChanged;
		public event Action<int, int> WatermarkDragged;
		public event Action<bool> PipEditModeChanged;

		public int SelectedRegion
		{
			get => _selectedRegion;
			set
			{
				if (_selectedRegion != value)
				{
					_selectedRegion = Math.Max(0, Math.Min(4, value));
					Invalidate();
				}
			}
		}

		public bool PipWindowEditMode
		{
			get => _pipWindowEditMode;
			set
			{
				if (_pipWindowEditMode != value)
				{
					_pipWindowEditMode = value;
					Invalidate();
				}
			}
		}

		public bool ShowSafeZoneGuide
		{
			get => _showSafeZoneGuide;
			set
			{
				if (_showSafeZoneGuide != value)
				{
					_showSafeZoneGuide = value;
					Invalidate();
				}
			}
		}

		public bool IsLocked
		{
			get => _isLocked;
			set
			{
				if (_isLocked != value)
				{
					_isLocked = value;
					_isDragging = false;
					_isDraggingWm = false;
					_pipDragHandle = PipDragHandle.None;
					_snapGuideX = null;
					_snapGuideY = null;
					Cursor = _isLocked ? Cursors.No : Cursors.Hand;
					Invalidate();
				}
			}
		}

		public SplitScreenBatchCanvasControl()
		{
			DoubleBuffered = true;
			SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
			BackColor = Color.FromArgb(11, 15, 25);
			Cursor = Cursors.Hand;
		}

		public void SetTask(SplitScreenBatchTaskItem task, int canvasW, int canvasH, int borderWidth, Color borderColor, int featherPx = 0, SplitScreenBatchSettings wmSettings = null)
		{
			_task = task;
			_canvasW = Math.Max(360, canvasW);
			_canvasH = Math.Max(360, canvasH);
			_borderWidth = Math.Max(0, borderWidth);
			_borderColor = borderColor;
			_featherPx = Math.Max(0, Math.Min(80, featherPx));
			_wmSettings = wmSettings;
			if (_task != null)
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
				if (_selectedRegion >= layout.RegionCount) _selectedRegion = 0;
			}
			Invalidate();
		}

		public void ClearThumbnailCache()
		{
			foreach (var kv in _thumbCache) { try { kv.Value?.Dispose(); } catch { } }
			foreach (var kv in _blurCache) { try { kv.Value?.Dispose(); } catch { } }
			_thumbCache.Clear();
			_blurCache.Clear();
			try { _wmCacheBmp?.Dispose(); } catch { }
			_wmCacheBmp = null;
			_wmCacheKey = string.Empty;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) ClearThumbnailCache();
			base.Dispose(disposing);
		}

		private bool IsRegionPipFloating(int regionIndex)
		{
			if (_task == null || regionIndex <= 0) return false;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
			return layout != null && layout.IsPip && regionIndex < layout.RegionCount;
		}

		private RectangleF GetRegionNormRect(SplitScreenBatchLayoutSpec layout, int regionIndex)
		{
			var reg = (_task?.Regions != null && regionIndex >= 0 && regionIndex < _task.Regions.Length)
				? _task.Regions[regionIndex]
				: null;
			return SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, reg, regionIndex);
		}

		private Bitmap GetThumbnail(string path, int rotDeg = 0, bool flipH = false)
		{
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
			int rot = SplitScreenBatchRenderEngine.NormalizeRotationDegrees(rotDeg);
			string cacheKey = $"{path}|{rot}|{(flipH ? 1 : 0)}";
			if (_thumbCache.TryGetValue(cacheKey, out var bmp)) return bmp;
			try
			{
				Bitmap baseBmp;
				if (rot == 0 && !flipH)
				{
					byte[] bytes = File.ReadAllBytes(path);
					using var ms = new MemoryStream(bytes);
					using var raw = Image.FromStream(ms);
					baseBmp = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
					using (var g = Graphics.FromImage(baseBmp))
					{
						g.DrawImage(raw, 0, 0, raw.Width, raw.Height);
					}
					if (_thumbCache.Count > 120) ClearThumbnailCache();
					_thumbCache[cacheKey] = baseBmp;
					return baseBmp;
				}

				var orig = GetThumbnail(path, 0, false);
				if (orig == null) return null;
				var copy = new Bitmap(orig.Width, orig.Height, PixelFormat.Format32bppPArgb);
				using (var g = Graphics.FromImage(copy))
				{
					g.DrawImage(orig, 0, 0, orig.Width, orig.Height);
				}
				var rf = (rot, flipH) switch
				{
					(90, false) => RotateFlipType.Rotate90FlipNone,
					(90, true) => RotateFlipType.Rotate90FlipX,
					(180, false) => RotateFlipType.Rotate180FlipNone,
					(180, true) => RotateFlipType.Rotate180FlipX,
					(270, false) => RotateFlipType.Rotate270FlipNone,
					(270, true) => RotateFlipType.Rotate270FlipX,
					(_, true) => RotateFlipType.RotateNoneFlipX,
					_ => RotateFlipType.RotateNoneFlipNone
				};
				if (rf != RotateFlipType.RotateNoneFlipNone) copy.RotateFlip(rf);
				if (_thumbCache.Count > 120) ClearThumbnailCache();
				_thumbCache[cacheKey] = copy;
				return copy;
			}
			catch
			{
				return null;
			}
		}

		private Bitmap GetBlurredThumbnail(string path, int rotDeg = 0, bool flipH = false)
		{
			if (string.IsNullOrWhiteSpace(path)) return null;
			int rot = SplitScreenBatchRenderEngine.NormalizeRotationDegrees(rotDeg);
			string cacheKey = $"{path}|{rot}|{(flipH ? 1 : 0)}";
			if (_blurCache.TryGetValue(cacheKey, out var cached)) return cached;
			var src = GetThumbnail(path, rot, flipH);
			if (src == null) return null;
			try
			{
				int tinyW = Math.Max(12, src.Width / 22);
				int tinyH = Math.Max(12, src.Height / 22);
				using var tiny = new Bitmap(tinyW, tinyH, PixelFormat.Format32bppPArgb);
				using (var gt = Graphics.FromImage(tiny))
				{
					gt.InterpolationMode = InterpolationMode.HighQualityBilinear;
					gt.DrawImage(src, 0, 0, tinyW, tinyH);
				}
				var blurred = new Bitmap(Math.Max(64, src.Width / 3), Math.Max(64, src.Height / 3), PixelFormat.Format32bppPArgb);
				using (var gb = Graphics.FromImage(blurred))
				{
					gb.InterpolationMode = InterpolationMode.HighQualityBicubic;
					gb.DrawImage(tiny, 0, 0, blurred.Width, blurred.Height);
					using var dim = new SolidBrush(Color.FromArgb(72, 0, 0, 0));
					gb.FillRectangle(dim, 0, 0, blurred.Width, blurred.Height);
				}
				_blurCache[cacheKey] = blurred;
				return blurred;
			}
			catch
			{
				return src;
			}
		}

		private Rectangle ComputeStageRect()
		{
			int pad = 16;
			int availW = Math.Max(80, Width - pad * 2);
			int availH = Math.Max(80, Height - pad * 2);
			double ar = _canvasW / (double)Math.Max(1, _canvasH);
			int w = availW;
			int h = (int)Math.Round(w / ar);
			if (h > availH)
			{
				h = availH;
				w = (int)Math.Round(h * ar);
			}
			int x = (Width - w) / 2;
			int y = (Height - h) / 2;
			return new Rectangle(x, y, Math.Max(60, w), Math.Max(60, h));
		}

		private Rectangle RegionToControlRect(RectangleF norm, Rectangle stage)
		{
			int x = stage.X + (int)Math.Round(norm.X * stage.Width);
			int y = stage.Y + (int)Math.Round(norm.Y * stage.Height);
			int r = stage.X + (int)Math.Round((norm.X + norm.Width) * stage.Width);
			int b = stage.Y + (int)Math.Round((norm.Y + norm.Height) * stage.Height);
			return new Rectangle(x, y, Math.Max(10, r - x), Math.Max(10, b - y));
		}

		private int HitTestRegion(Point pt)
		{
			if (_task == null) return -1;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
			var stage = ComputeStageRect();
			for (int i = layout.RegionCount - 1; i >= 0; i--)
			{
				var r = RegionToControlRect(GetRegionNormRect(layout, i), stage);
				if (r.Contains(pt)) return i;
			}
			return -1;
		}

		private static (PipDragHandle Handle, Point Center)[] GetPipHandles(Rectangle r)
		{
			int cx = r.X + r.Width / 2;
			int cy = r.Y + r.Height / 2;
			return new[]
			{
				(PipDragHandle.NW, new Point(r.Left, r.Top)),
				(PipDragHandle.NE, new Point(r.Right, r.Top)),
				(PipDragHandle.SE, new Point(r.Right, r.Bottom)),
				(PipDragHandle.SW, new Point(r.Left, r.Bottom)),
				(PipDragHandle.N, new Point(cx, r.Top)),
				(PipDragHandle.S, new Point(cx, r.Bottom)),
				(PipDragHandle.W, new Point(r.Left, cy)),
				(PipDragHandle.E, new Point(r.Right, cy))
			};
		}

		private PipDragHandle HitTestSelectedPipHandle(Point pt)
		{
			if (_task == null || _isLocked || !IsRegionPipFloating(_selectedRegion)) return PipDragHandle.None;
			var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
			var stage = ComputeStageRect();
			var r = RegionToControlRect(GetRegionNormRect(layout, _selectedRegion), stage);
			const int hitRad = 11;
			foreach (var (handle, center) in GetPipHandles(r))
			{
				if (Math.Abs(pt.X - center.X) <= hitRad && Math.Abs(pt.Y - center.Y) <= hitRad)
					return handle;
			}
			return PipDragHandle.None;
		}

		private static Cursor CursorForHandle(PipDragHandle h)
		{
			return h switch
			{
				PipDragHandle.NW or PipDragHandle.SE => Cursors.SizeNWSE,
				PipDragHandle.NE or PipDragHandle.SW => Cursors.SizeNESW,
				PipDragHandle.N or PipDragHandle.S => Cursors.SizeNS,
				PipDragHandle.W or PipDragHandle.E => Cursors.SizeWE,
				PipDragHandle.Move => Cursors.SizeAll,
				_ => Cursors.Hand
			};
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.InterpolationMode = InterpolationMode.HighQualityBicubic;
			g.Clear(BackColor);

			_stageRect = ComputeStageRect();

			// 外框阴影与暗黑画布底框
			using (var frameBrush = new SolidBrush(Color.FromArgb(6, 9, 16)))
			using (var framePen = new Pen(Color.FromArgb(46, 62, 92), 2f))
			{
				g.FillRectangle(frameBrush, _stageRect);
				g.DrawRectangle(framePen, _stageRect.X - 1, _stageRect.Y - 1, _stageRect.Width + 2, _stageRect.Height + 2);
			}

			if (_task == null)
			{
				using var f = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
				using var b = new SolidBrush(Color.FromArgb(148, 163, 184));
				var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
				g.DrawString("请先在左侧【拉取任务表】并选中任意一条任务\n下载素材后即可在此直接拖拽调整人物构图与画中画小窗", f, b, _stageRect, sf);
				return;
			}

			var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
			int count = Math.Min(layout.RegionCount, _task.Regions?.Length ?? 0);
			double previewScale = _stageRect.Width / (double)Math.Max(1, _canvasW);
			int scaledFeather = _featherPx > 0
				? Math.Max(2, (int)Math.Round(_featherPx * previewScale))
				: 0;

			// 第一遍：按绘制顺序渲染全部视频画面（支持画中画圆角、羽化与独立描边，与 FFmpeg 1:1 一致）
			for (int i = 0; i < count; i++)
			{
				var reg = _task.Regions[i];
				var plan = SplitScreenBatchRenderEngine.ComputeSeamOverlapPlan(layout, i, _stageRect.Width, _stageRect.Height, scaledFeather, reg);
				var drawRect = new Rectangle(
					_stageRect.X + plan.ExpandedRect.X,
					_stageRect.Y + plan.ExpandedRect.Y,
					plan.ExpandedRect.Width,
					plan.ExpandedRect.Height);

				int rotDeg = reg != null ? SplitScreenBatchRenderEngine.NormalizeRotationDegrees(reg.RotationDegrees) : 0;
				bool flipH = reg != null && reg.FlipHorizontal;
				var thumb = reg != null ? GetThumbnail(reg.ThumbnailPath, rotDeg, flipH) : null;

				if (thumb != null && plan.HasAnyFeather)
				{
					int cw = Math.Max(2, drawRect.Width);
					int ch = Math.Max(2, drawRect.Height);
					using var cellBmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
					using (var cg = Graphics.FromImage(cellBmp))
					{
						cg.SmoothingMode = SmoothingMode.AntiAlias;
						cg.InterpolationMode = InterpolationMode.HighQualityBicubic;
						DrawRegionMedia(cg, new Rectangle(0, 0, cw, ch), reg, thumb, rotDeg, flipH);
					}
					ApplyPreviewFeatherAlpha(cellBmp, plan);
					g.DrawImageUnscaled(cellBmp, drawRect.X, drawRect.Y);
				}
				else
				{
					var state = g.Save();
					if (plan.IsPipFloating && plan.HasCornerRadius)
					{
						using var clipPath = SplitScreenBatchRenderEngine.CreateRoundedRectPath(drawRect, plan.CornerRadiusPx);
						g.SetClip(clipPath, CombineMode.Intersect);
					}
					else
					{
						g.SetClip(drawRect);
					}

					if (thumb != null)
					{
						DrawRegionMedia(g, drawRect, reg, thumb, rotDeg, flipH);
					}
					else
					{
						using var emptyBg = new SolidBrush(i % 2 == 0 ? Color.FromArgb(20, 29, 46) : Color.FromArgb(25, 36, 56));
						g.FillRectangle(emptyBg, drawRect);
						using var f = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
						using var b = new SolidBrush(Color.FromArgb(148, 163, 184));
						var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
						string msg = (reg != null && reg.HasSource) ? $"区域 {i + 1}\n(待预下载视频)" : $"区域 {i + 1}\n(表格未填链接)";
						g.DrawString(msg, f, b, drawRect, sf);
					}

					if (!plan.IsPipFloating && _borderWidth > 0 && scaledFeather == 0)
					{
						float previewBw = Math.Max(1f, (float)(_borderWidth * previewScale));
						using var bp = new Pen(_borderColor, previewBw);
						g.DrawRectangle(bp, drawRect.X + previewBw / 2f, drawRect.Y + previewBw / 2f, drawRect.Width - previewBw, drawRect.Height - previewBw);
					}
					g.Restore(state);

					// 画中画独立抗锯齿圆角描边（仅在未开启羽化时绘制，与 FFmpeg 1:1 对齐）
					if (plan.IsPipFloating && scaledFeather == 0 && reg != null && reg.PipBorderWidth > 0)
					{
						float pipBw = Math.Max(1f, (float)(reg.PipBorderWidth * (Math.Min(_stageRect.Width, _stageRect.Height) / 1080.0)));
						Color pipCol = SplitScreenBatchRenderEngine.ParseHexColor(reg.PipBorderColorHex, Color.White);
						float inset = pipBw / 2f;
						var inner = new RectangleF(drawRect.X + inset, drawRect.Y + inset, Math.Max(2f, drawRect.Width - pipBw), Math.Max(2f, drawRect.Height - pipBw));
						float rad = Math.Max(0f, plan.CornerRadiusPx - inset * 0.5f);
						using var borderPath = SplitScreenBatchRenderEngine.CreateRoundedRectPath(inner, rad);
						using var pipPen = new Pen(pipCol, pipBw) { LineJoin = LineJoin.Round };
						g.DrawPath(pipPen, borderPath);
					}
				}
			}

			// 可选：Reels / TikTok / Shorts 平台安全区参考线（仅预览提示，绝不烧入成片）
			if (_showSafeZoneGuide)
			{
				DrawSafeZoneOverlay(g);
			}

			// 第二遍：叠加选中高亮框、拖拽三分线、区域角标、易裁切提示与画中画 8 向缩放手柄
			for (int i = 0; i < count; i++)
			{
				var reg = _task.Regions[i];
				var normRect = GetRegionNormRect(layout, i);
				var ctrlRect = RegionToControlRect(normRect, _stageRect);
				bool isSel = (i == _selectedRegion);
				bool isPipFloat = layout.IsPip && i > 0;
				int rotDeg = reg != null ? SplitScreenBatchRenderEngine.NormalizeRotationDegrees(reg.RotationDegrees) : 0;
				bool flipH = reg != null && reg.FlipHorizontal;
				int cornerR = (isPipFloat && reg != null && reg.PipCornerRadius > 0)
					? Math.Min(Math.Min(ctrlRect.Width, ctrlRect.Height) / 2, (int)Math.Round(reg.PipCornerRadius * (Math.Min(_stageRect.Width, _stageRect.Height) / 1080.0)))
					: 0;

				var state = g.Save();
				if (cornerR >= 2)
				{
					using var cp = SplitScreenBatchRenderEngine.CreateRoundedRectPath(ctrlRect, cornerR);
					g.SetClip(cp, CombineMode.Intersect);
				}
				else
				{
					g.SetClip(ctrlRect);
				}

				if (_isDragging && isSel)
				{
					using var guidePen = new Pen(Color.FromArgb(135, 255, 255, 255), 1f) { DashStyle = DashStyle.Dash };
					g.DrawLine(guidePen, ctrlRect.X + ctrlRect.Width / 3, ctrlRect.Y, ctrlRect.X + ctrlRect.Width / 3, ctrlRect.Bottom);
					g.DrawLine(guidePen, ctrlRect.X + ctrlRect.Width * 2 / 3, ctrlRect.Y, ctrlRect.X + ctrlRect.Width * 2 / 3, ctrlRect.Bottom);
					g.DrawLine(guidePen, ctrlRect.X, ctrlRect.Y + ctrlRect.Height / 3, ctrlRect.Right, ctrlRect.Y + ctrlRect.Height / 3);
					g.DrawLine(guidePen, ctrlRect.X, ctrlRect.Y + ctrlRect.Height * 2 / 3, ctrlRect.Right, ctrlRect.Y + ctrlRect.Height * 2 / 3);
				}

				// 角标标签
				bool isMain = (i == _task.MainRegionIndex);
				string modeTag = reg?.FitMode == 1 ? "模糊" : (reg?.FitMode == 2 ? "黑底" : "铺满");
				string rotTag = (rotDeg != 0 || flipH) ? $" · {(rotDeg != 0 ? rotDeg + "°" : "")}{(flipH ? "镜像" : "")}" : string.Empty;
				string pipTag = isPipFloat && isSel ? (_pipWindowEditMode ? " [移窗]" : " [调人]") : string.Empty;
				string badgeText = ctrlRect.Width < 130
					? $"区{i + 1}{(isMain ? "[主]" : "")}{pipTag}"
					: $"区域{i + 1}{(isMain ? "[主]" : "")}{pipTag} · {(reg?.ScaleRatio ?? 1.0):0.00}x{rotTag} · {modeTag}";
				using (var bf = new Font("Microsoft YaHei UI", 7.4f, FontStyle.Bold))
				{
					var sz = g.MeasureString(badgeText, bf);
					var badgeRect = new RectangleF(ctrlRect.X + 6, ctrlRect.Y + 6, Math.Min(ctrlRect.Width - 12, sz.Width + 10), sz.Height + 4);
					Color badgeBg = isSel
						? (isPipFloat && _pipWindowEditMode ? Color.FromArgb(230, 8, 145, 178) : Color.FromArgb(225, 37, 99, 235))
						: Color.FromArgb(175, 15, 23, 42);
					using var bgBrush = new SolidBrush(badgeBg);
					using var txtBrush = new SolidBrush(Color.White);
					g.FillRectangle(bgBrush, badgeRect);
					g.DrawString(badgeText, bf, txtBrush, badgeRect.X + 5, badgeRect.Y + 2);
				}

				// 裁切风险提示角标
				if (reg != null && reg.FitMode == 0 && reg.SourceWidth > 0 && reg.SourceHeight > 0)
				{
					var fullRect = SplitScreenBatchRenderEngine.ComputePixelRect(normRect, _canvasW, _canvasH);
					var eff = SplitScreenBatchRenderEngine.GetEffectiveSourceSize(reg.SourceWidth, reg.SourceHeight, reg);
					double srcAr = eff.Width / (double)Math.Max(1, eff.Height);
					double dstAr = fullRect.Width / (double)Math.Max(1, fullRect.Height);
					if (Math.Max(srcAr / dstAr, dstAr / srcAr) >= 1.42)
					{
						string warnText = ctrlRect.Width < 165 ? "▲ 易裁切" : "▲ 易裁切 · 可拖/模糊";
						using var wf = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold);
						var wsz = g.MeasureString(warnText, wf);
						var wr = new RectangleF(ctrlRect.X + 6, ctrlRect.Bottom - wsz.Height - 8, Math.Min(ctrlRect.Width - 12, wsz.Width + 10), wsz.Height + 4);
						using var wb = new SolidBrush(Color.FromArgb(215, 180, 83, 9));
						g.FillRectangle(wb, wr);
						g.DrawString(warnText, wf, Brushes.White, wr.X + 5, wr.Y + 2);
					}
				}

				g.Restore(state);

				// 选中区域高亮边框
				Color selCol = isSel
					? (isPipFloat && _pipWindowEditMode ? Color.FromArgb(34, 211, 238) : Color.FromArgb(56, 189, 248))
					: Color.FromArgb(90, 148, 163, 184);
				using var selPen = new Pen(selCol, isSel ? 2.4f : 1f);
				if (isPipFloat && isSel && !_pipWindowEditMode) selPen.DashStyle = DashStyle.Dash;
				if (cornerR >= 2)
				{
					using var outlinePath = SplitScreenBatchRenderEngine.CreateRoundedRectPath(
						new RectangleF(ctrlRect.X + 1, ctrlRect.Y + 1, Math.Max(2, ctrlRect.Width - 2), Math.Max(2, ctrlRect.Height - 2)), cornerR);
					g.DrawPath(selPen, outlinePath);
				}
				else
				{
					g.DrawRectangle(selPen, ctrlRect.X + 1, ctrlRect.Y + 1, ctrlRect.Width - 2, ctrlRect.Height - 2);
				}

				// 画中画选中浮窗：绘制 8 个缩放控制点（四角等比/自由 + 四边改宽高比）
				if (isPipFloat && isSel && !_isLocked)
				{
					foreach (var (handle, pt) in GetPipHandles(ctrlRect))
					{
						bool isCorner = handle == PipDragHandle.NW || handle == PipDragHandle.NE || handle == PipDragHandle.SE || handle == PipDragHandle.SW;
						int hs = isCorner ? 9 : 7;
						var hr = new Rectangle(pt.X - hs / 2, pt.Y - hs / 2, hs, hs);
						using var fill = new SolidBrush(isCorner ? Color.White : Color.FromArgb(224, 242, 254));
						using var pen = new Pen(Color.FromArgb(8, 145, 178), 1.8f);
						if (isCorner)
						{
							g.FillEllipse(fill, hr);
							g.DrawEllipse(pen, hr);
						}
						else
						{
							g.FillRectangle(fill, hr);
							g.DrawRectangle(pen, hr);
						}
					}

					// 拖拽/缩放画中画小窗时显示实时坐标与尺寸浮标
					if (_pipDragHandle != PipDragHandle.None)
					{
						int wp = (int)Math.Round(normRect.Width * 100);
						int hp = (int)Math.Round(normRect.Height * 100);
						int xp = (int)Math.Round(normRect.X * 100);
						int yp = (int)Math.Round(normRect.Y * 100);
						string hud = $"宽 {wp}% × 高 {hp}%  ·  X:{xp}% Y:{yp}%";
						using var hf = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
						var hsz = g.MeasureString(hud, hf);
						float hx = Math.Max(_stageRect.X + 4, Math.Min(_stageRect.Right - hsz.Width - 14, ctrlRect.X + (ctrlRect.Width - hsz.Width - 10) / 2f));
						float hy = ctrlRect.Y > _stageRect.Y + 30 ? ctrlRect.Y - hsz.Height - 10 : ctrlRect.Bottom + 8;
						hy = Math.Max(_stageRect.Y + 4, Math.Min(_stageRect.Bottom - hsz.Height - 8, hy));
						using var hb = new SolidBrush(Color.FromArgb(230, 12, 74, 110));
						using var hpen = new Pen(Color.FromArgb(56, 189, 248), 1f);
						g.FillRectangle(hb, hx, hy, hsz.Width + 10, hsz.Height + 4);
						g.DrawRectangle(hpen, hx, hy, hsz.Width + 10, hsz.Height + 4);
						g.DrawString(hud, hf, Brushes.White, hx + 5, hy + 2);
					}
				}
			}

			// 磁吸对齐参考线（拖拽/缩放小窗命中中心线或安全边距时点亮）
			if (_pipDragHandle != PipDragHandle.None)
			{
				using var snapPen = new Pen(Color.FromArgb(215, 34, 211, 238), 1.3f) { DashStyle = DashStyle.Dash };
				if (_snapGuideX.HasValue)
				{
					int sx = _stageRect.X + (int)Math.Round(_snapGuideX.Value * _stageRect.Width);
					g.DrawLine(snapPen, sx, _stageRect.Y, sx, _stageRect.Bottom);
				}
				if (_snapGuideY.HasValue)
				{
					int sy = _stageRect.Y + (int)Math.Round(_snapGuideY.Value * _stageRect.Height);
					g.DrawLine(snapPen, _stageRect.X, sy, _stageRect.Right, sy);
				}
			}

			// 第三遍：绘制本板块独立视频水印（1:1 同源渲染 + 支持直接鼠标拖拽定位）
			DrawWatermarkPreview(g);

			// 锁定胶囊浮标
			if (_isLocked)
			{
				string lockTxt = "[已锁定] 批量合成中 · 构图参数不可修改";
				using var lf = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
				var lsz = g.MeasureString(lockTxt, lf);
				var lr = new RectangleF(_stageRect.X + (_stageRect.Width - lsz.Width - 20) / 2f, _stageRect.Y + 12, lsz.Width + 20, lsz.Height + 8);
				using var lb = new SolidBrush(Color.FromArgb(225, 180, 83, 9));
				g.FillRectangle(lb, lr);
				g.DrawString(lockTxt, lf, Brushes.White, lr.X + 10, lr.Y + 4);
			}
		}

		private void DrawSafeZoneOverlay(Graphics g)
		{
			if (_stageRect.Width <= 40 || _stageRect.Height <= 40) return;
			var state = g.Save();
			g.SetClip(_stageRect);

			int topH = (int)Math.Round(_stageRect.Height * 0.09);
			int botH = (int)Math.Round(_stageRect.Height * 0.17);
			int rightW = (int)Math.Round(_stageRect.Width * 0.15);
			int rightTop = _stageRect.Y + (int)Math.Round(_stageRect.Height * 0.44);
			int rightBot = _stageRect.Bottom - botH;

			using var dangerBrush = new SolidBrush(Color.FromArgb(46, 244, 63, 94));
			using var dashPen = new Pen(Color.FromArgb(165, 251, 113, 133), 1.1f) { DashStyle = DashStyle.Dash };
			using var safePen = new Pen(Color.FromArgb(120, 52, 211, 153), 1.0f) { DashStyle = DashStyle.Dot };
			using var lblFont = new Font("Microsoft YaHei UI", 7.0f, FontStyle.Bold);
			using var lblBrush = new SolidBrush(Color.FromArgb(215, 253, 164, 175));

			// 顶部状态/标题栏遮挡区
			var topZone = new Rectangle(_stageRect.X, _stageRect.Y, _stageRect.Width, topH);
			g.FillRectangle(dangerBrush, topZone);
			g.DrawLine(dashPen, _stageRect.X, topZone.Bottom, _stageRect.Right, topZone.Bottom);
			g.DrawString("顶部状态区（防遮挡）", lblFont, lblBrush, _stageRect.X + 6, _stageRect.Y + 4);

			// 底部文案/音乐栏遮挡区
			var botZone = new Rectangle(_stageRect.X, _stageRect.Bottom - botH, _stageRect.Width, botH);
			g.FillRectangle(dangerBrush, botZone);
			g.DrawLine(dashPen, _stageRect.X, botZone.Top, _stageRect.Right, botZone.Top);
			g.DrawString("Reels / TikTok 底部文案遮挡区", lblFont, lblBrush, _stageRect.X + 6, botZone.Top + 4);

			// 右侧点赞/评论/分享互动按钮遮挡区
			if (rightBot > rightTop + 12)
			{
				var rightZone = new Rectangle(_stageRect.Right - rightW, rightTop, rightW, rightBot - rightTop);
				g.FillRectangle(dangerBrush, rightZone);
				g.DrawRectangle(dashPen, rightZone);
				var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
				g.DrawString("右侧\n互动\n栏", lblFont, lblBrush, rightZone, sf);
			}

			// 中心安全框参考线
			int safeLeft = _stageRect.X + (int)Math.Round(_stageRect.Width * 0.04);
			int safeRight = _stageRect.Right - rightW;
			g.DrawRectangle(safePen, safeLeft, topZone.Bottom, Math.Max(10, safeRight - safeLeft), Math.Max(10, botZone.Top - topZone.Bottom));

			g.Restore(state);
		}

		private void DrawWatermarkPreview(Graphics g)
		{
			_wmControlRect = Rectangle.Empty;
			if (_wmSettings == null || !_wmSettings.WatermarkEnabled || _stageRect.Width <= 0 || _stageRect.Height <= 0)
				return;

			string key = _wmSettings.WatermarkType == 1
				? $"IMG|{_canvasW}x{_canvasH}|{_wmSettings.WatermarkImagePath}|{_wmSettings.WatermarkImageScalePercent}|{_wmSettings.WatermarkImageOpacity}"
				: $"TXT|{_canvasW}x{_canvasH}|{_wmSettings.WatermarkText}|{_wmSettings.WatermarkFontSize}|{_wmSettings.WatermarkTextColorHex}|{_wmSettings.WatermarkTextOpacity}|{_wmSettings.WatermarkStrokeEnabled}";

			if (!string.Equals(key, _wmCacheKey, StringComparison.Ordinal))
			{
				try { _wmCacheBmp?.Dispose(); } catch { }
				_wmCacheBmp = SplitScreenBatchRenderEngine.RenderWatermarkOverlayBitmap(_wmSettings, _canvasW, _canvasH, out _);
				_wmCacheKey = key;
			}
			if (_wmCacheBmp == null) return;

			var pos = SplitScreenBatchRenderEngine.ComputeWatermarkPosition(
				_wmSettings.WatermarkPosition, _wmSettings.WatermarkOffsetX, _wmSettings.WatermarkOffsetY,
				_canvasW, _canvasH, _wmCacheBmp.Width, _wmCacheBmp.Height);
			_wmLastCanvasPos = pos;

			double sx = _stageRect.Width / (double)Math.Max(1, _canvasW);
			double sy = _stageRect.Height / (double)Math.Max(1, _canvasH);
			int cx = _stageRect.X + (int)Math.Round(pos.X * sx);
			int cy = _stageRect.Y + (int)Math.Round(pos.Y * sy);
			int cw = Math.Max(8, (int)Math.Round(_wmCacheBmp.Width * sx));
			int ch = Math.Max(8, (int)Math.Round(_wmCacheBmp.Height * sy));
			_wmControlRect = new Rectangle(cx, cy, cw, ch);

			var state = g.Save();
			g.SetClip(_stageRect);
			g.InterpolationMode = InterpolationMode.HighQualityBicubic;
			g.DrawImage(_wmCacheBmp, _wmControlRect);

			if (!_isLocked && (_isDraggingWm || _wmHovered))
			{
				using var dp = new Pen(Color.FromArgb(220, 56, 189, 248), 1.4f) { DashStyle = DashStyle.Dash };
				g.DrawRectangle(dp, _wmControlRect);
				using var tf = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold);
				string tag = $"水印 ({pos.X}, {pos.Y})";
				var tsz = g.MeasureString(tag, tf);
				float ty = Math.Max(_stageRect.Y + 2, _wmControlRect.Y - tsz.Height - 4);
				using var tb = new SolidBrush(Color.FromArgb(215, 14, 116, 144));
				g.FillRectangle(tb, _wmControlRect.X, ty, tsz.Width + 8, tsz.Height + 2);
				g.DrawString(tag, tf, Brushes.White, _wmControlRect.X + 4, ty + 1);
			}
			g.Restore(state);
		}

		private void DrawRegionMedia(Graphics g, Rectangle rect, SplitScreenRegionViewState reg, Bitmap thumb, int rotDeg, bool flipH)
		{
			int rawW = reg.SourceWidth > 0 ? reg.SourceWidth : ((rotDeg == 90 || rotDeg == 270) ? thumb.Height : thumb.Width);
			int rawH = reg.SourceHeight > 0 ? reg.SourceHeight : ((rotDeg == 90 || rotDeg == 270) ? thumb.Width : thumb.Height);
			var geom = SplitScreenBatchRenderEngine.ComputeRegionGeometry(rawW, rawH, rect.Width, rect.Height, reg);

			if (reg.FitMode == 1)
			{
				var blurBg = GetBlurredThumbnail(reg.ThumbnailPath, rotDeg, flipH) ?? thumb;
				int bgX = rect.X - (geom.ScaledW - rect.Width) / 2;
				int bgY = rect.Y - (geom.ScaledH - rect.Height) / 2;
				g.DrawImage(blurBg, new Rectangle(bgX, bgY, geom.ScaledW, geom.ScaledH));
				g.DrawImage(thumb, new Rectangle(rect.X + geom.FgX, rect.Y + geom.FgY, geom.FgW, geom.FgH));
			}
			else if (reg.FitMode == 2)
			{
				using var blk = new SolidBrush(Color.Black);
				g.FillRectangle(blk, rect);
				g.DrawImage(thumb, new Rectangle(rect.X + geom.FgX, rect.Y + geom.FgY, geom.FgW, geom.FgH));
			}
			else
			{
				g.DrawImage(thumb, new Rectangle(rect.X - geom.CropX, rect.Y - geom.CropY, geom.ScaledW, geom.ScaledH));
			}
		}

		private static void ApplyPreviewFeatherAlpha(Bitmap bmp, SeamOverlapPlan plan)
		{
			int w = bmp.Width;
			int h = bmp.Height;
			int f = Math.Max(0, plan.FeatherWidthPx);
			double r = plan.HasCornerRadius ? Math.Min(plan.CornerRadiusPx, Math.Min(w, h) / 2.0 - 0.5) : 0.0;
			double hx = w * 0.5;
			double hy = h * 0.5;
			double bx = Math.Max(0.0, hx - r);
			double by = Math.Max(0.0, hy - r);

			var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
			try
			{
				int stride = bd.Stride;
				byte[] buf = new byte[stride * h];
				Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
				for (int y = 0; y < h; y++)
				{
					double ay = 1.0;
					if (!plan.IsPipFloating && f >= 2)
					{
						if (plan.FeatherTop && y < f) ay = Math.Min(ay, SplitScreenBatchRenderEngine.SmoothStep(y / (double)f));
						if (plan.FeatherBottom && (h - 1 - y) < f) ay = Math.Min(ay, SplitScreenBatchRenderEngine.SmoothStep((h - 1 - y) / (double)f));
						if (ay >= 0.999 && !plan.FeatherLeft && !plan.FeatherRight) continue;
					}
					int rowOff = y * stride;
					double qy = Math.Abs(y + 0.5 - hy) - by;
					for (int x = 0; x < w; x++)
					{
						double alpha = ay;
						if (plan.IsPipFloating)
						{
							double qx = Math.Abs(x + 0.5 - hx) - bx;
							double sd = Math.Sqrt(Math.Max(qx, 0.0) * Math.Max(qx, 0.0) + Math.Max(qy, 0.0) * Math.Max(qy, 0.0))
								+ Math.Min(Math.Max(qx, qy), 0.0) - r;
							if (f >= 2) alpha = SplitScreenBatchRenderEngine.SmoothStep((-sd) / f);
							else if (r >= 1.5) alpha = SplitScreenBatchRenderEngine.SmoothStep(0.5 - sd / 1.5);
						}
						else if (f >= 2)
						{
							if (plan.FeatherLeft && x < f) alpha = Math.Min(alpha, SplitScreenBatchRenderEngine.SmoothStep(x / (double)f));
							if (plan.FeatherRight && (w - 1 - x) < f) alpha = Math.Min(alpha, SplitScreenBatchRenderEngine.SmoothStep((w - 1 - x) / (double)f));
						}
						if (alpha < 0.999)
						{
							int aIdx = rowOff + x * 4 + 3;
							buf[aIdx] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(buf[aIdx] * alpha)));
						}
					}
				}
				Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
			}
			finally
			{
				bmp.UnlockBits(bd);
			}
		}

		private void CommitPipNormRect(SplitScreenRegionViewState reg, double x, double y, double w, double h)
		{
			w = Math.Max(0.12, Math.Min(0.96, Math.Round(w, 4)));
			h = Math.Max(0.08, Math.Min(0.96, Math.Round(h, 4)));
			x = Math.Max(0.0, Math.Min(1.0 - w, Math.Round(x, 4)));
			y = Math.Max(0.0, Math.Min(1.0 - h, Math.Round(y, 4)));
			reg.HasCustomWindow = true;
			reg.WindowX = x;
			reg.WindowY = y;
			reg.WindowW = w;
			reg.WindowH = h;
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			Focus();
			if (_task == null || e.Button != MouseButtons.Left) return;

			// 1) 优先命中水印框：按住可直接拖着水印在画布任意移动
			if (!_isLocked && _wmSettings != null && _wmSettings.WatermarkEnabled && _wmControlRect.Width > 0 && _wmControlRect.Contains(e.Location))
			{
				_isDraggingWm = true;
				_dragStartMouse = e.Location;
				_dragStartWmX = _wmLastCanvasPos.X;
				_dragStartWmY = _wmLastCanvasPos.Y;
				Cursor = Cursors.SizeAll;
				Invalidate();
				return;
			}

			// 2) 优先命中当前选中画中画浮窗的 8 个缩放手柄（即使处于调人物构图模式也可直接拖框缩放）
			var hitHandle = HitTestSelectedPipHandle(e.Location);
			if (hitHandle != PipDragHandle.None)
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
				_pipDragHandle = hitHandle;
				_pipDragStartNorm = GetRegionNormRect(layout, _selectedRegion);
				_dragStartMouse = e.Location;
				_snapGuideX = null;
				_snapGuideY = null;
				Cursor = CursorForHandle(hitHandle);
				Invalidate();
				return;
			}

			int hit = HitTestRegion(e.Location);
			if (hit < 0) return;

			if (_selectedRegion != hit)
			{
				_selectedRegion = hit;
				SelectedRegionChanged?.Invoke(hit);
				Invalidate();
			}

			if (_isLocked) return;
			var reg = _task.Regions[hit];
			if (reg == null) return;

			// 3) 命中画中画浮窗且处于「调小窗位置大小」模式 -> 直接自由移动整个浮窗
			if (IsRegionPipFloating(hit) && _pipWindowEditMode && (ModifierKeys & Keys.Alt) == 0)
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
				_pipDragHandle = PipDragHandle.Move;
				_pipDragStartNorm = GetRegionNormRect(layout, hit);
				_dragStartMouse = e.Location;
				_snapGuideX = null;
				_snapGuideY = null;
				Cursor = Cursors.SizeAll;
				Invalidate();
				return;
			}

			// 4) 普通构图平移模式（移动框内视频人物位置）
			_isDragging = true;
			_dragStartMouse = e.Location;
			_dragStartCropX = reg.CropXPercent;
			_dragStartCropY = reg.CropYPercent;
			Cursor = Cursors.SizeAll;
			Invalidate();
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if (_isDraggingWm && !_isLocked && _wmSettings != null && _stageRect.Width > 0 && _stageRect.Height > 0)
			{
				int dx = e.X - _dragStartMouse.X;
				int dy = e.Y - _dragStartMouse.Y;
				int cdx = (int)Math.Round(dx * (_canvasW / (double)_stageRect.Width));
				int cdy = (int)Math.Round(dy * (_canvasH / (double)_stageRect.Height));
				int wmW = _wmCacheBmp?.Width ?? 40;
				int wmH = _wmCacheBmp?.Height ?? 20;
				int nx = Math.Max(0, Math.Min(Math.Max(0, _canvasW - wmW), _dragStartWmX + cdx));
				int ny = Math.Max(0, Math.Min(Math.Max(0, _canvasH - wmH), _dragStartWmY + cdy));
				if (_wmSettings.WatermarkPosition != 7 || _wmSettings.WatermarkOffsetX != nx || _wmSettings.WatermarkOffsetY != ny)
				{
					_wmSettings.WatermarkPosition = 7;
					_wmSettings.WatermarkOffsetX = nx;
					_wmSettings.WatermarkOffsetY = ny;
					Invalidate();
					WatermarkDragged?.Invoke(nx, ny);
				}
				return;
			}

			// 画中画浮窗拖拽移动 / 8 向缩放 + 磁吸对齐
			if (_pipDragHandle != PipDragHandle.None && !_isLocked && _task != null && _stageRect.Width > 20 && _stageRect.Height > 20)
			{
				var reg = _task.Regions[_selectedRegion];
				if (reg == null) return;

				double dnx = (e.X - _dragStartMouse.X) / (double)_stageRect.Width;
				double dny = (e.Y - _dragStartMouse.Y) / (double)_stageRect.Height;
				double sx = _pipDragStartNorm.X;
				double sy = _pipDragStartNorm.Y;
				double sw = _pipDragStartNorm.Width;
				double sh = _pipDragStartNorm.Height;
				double sr = sx + sw;
				double sb = sy + sh;

				_snapGuideX = null;
				_snapGuideY = null;
				const double snapTol = 0.016;
				bool disableSnap = (ModifierKeys & Keys.Control) != 0;

				if (_pipDragHandle == PipDragHandle.Move)
				{
					double nx = Math.Max(0.0, Math.Min(1.0 - sw, sx + dnx));
					double ny = Math.Max(0.0, Math.Min(1.0 - sh, sy + dny));

					if (!disableSnap)
					{
						double rightSafe = _showSafeZoneGuide ? 0.85 : 0.96;
						double botSafe = _showSafeZoneGuide ? 0.83 : 0.96;
						double topSafe = _showSafeZoneGuide ? 0.09 : 0.04;
						// 水平磁吸：左安全边 4%、居中 50%、右安全边
						if (Math.Abs(nx - 0.04) < snapTol) { nx = 0.04; _snapGuideX = 0.04f; }
						else if (Math.Abs((nx + sw / 2.0) - 0.5) < snapTol) { nx = 0.5 - sw / 2.0; _snapGuideX = 0.5f; }
						else if (Math.Abs((nx + sw) - rightSafe) < snapTol) { nx = rightSafe - sw; _snapGuideX = (float)rightSafe; }
						else if (_showSafeZoneGuide && Math.Abs((nx + sw) - 0.96) < snapTol) { nx = 0.96 - sw; _snapGuideX = 0.96f; }

						// 垂直磁吸：顶安全边、居中 50%、底安全边
						if (Math.Abs(ny - topSafe) < snapTol) { ny = topSafe; _snapGuideY = (float)topSafe; }
						else if (Math.Abs((ny + sh / 2.0) - 0.5) < snapTol) { ny = 0.5 - sh / 2.0; _snapGuideY = 0.5f; }
						else if (Math.Abs((ny + sh) - botSafe) < snapTol) { ny = botSafe - sh; _snapGuideY = (float)botSafe; }
						else if (_showSafeZoneGuide && Math.Abs((ny + sh) - 0.96) < snapTol) { ny = 0.96 - sh; _snapGuideY = 0.96f; }
					}

					CommitPipNormRect(reg, nx, ny, sw, sh);
				}
				else
				{
					double left = sx, top = sy, right = sr, bottom = sb;
					bool moveL = _pipDragHandle == PipDragHandle.NW || _pipDragHandle == PipDragHandle.W || _pipDragHandle == PipDragHandle.SW;
					bool moveR = _pipDragHandle == PipDragHandle.NE || _pipDragHandle == PipDragHandle.E || _pipDragHandle == PipDragHandle.SE;
					bool moveT = _pipDragHandle == PipDragHandle.NW || _pipDragHandle == PipDragHandle.N || _pipDragHandle == PipDragHandle.NE;
					bool moveB = _pipDragHandle == PipDragHandle.SW || _pipDragHandle == PipDragHandle.S || _pipDragHandle == PipDragHandle.SE;

					if (moveL) left = Math.Max(0.0, Math.Min(right - 0.12, sx + dnx));
					if (moveR) right = Math.Min(1.0, Math.Max(left + 0.12, sr + dnx));
					if (moveT) top = Math.Max(0.0, Math.Min(bottom - 0.08, sy + dny));
					if (moveB) bottom = Math.Min(1.0, Math.Max(top + 0.08, sb + dny));

					double nw = right - left;
					double nh = bottom - top;

					bool lockAr = reg.PipLockAspect || (ModifierKeys & Keys.Shift) != 0;
					if (lockAr && sw > 0.01 && sh > 0.01)
					{
						double normRatio = sw / sh; // 归一化坐标下的宽/高比（等价于像素宽高比保持恒定）
						if ((moveL || moveR) && (moveT || moveB))
						{
							if (Math.Abs(dnx) >= Math.Abs(dny)) nh = nw / normRatio;
							else nw = nh * normRatio;
						}
						else if (moveL || moveR)
						{
							nh = nw / normRatio;
						}
						else if (moveT || moveB)
						{
							nw = nh * normRatio;
						}

						// 边界安全约束（保持比例不畸变）
						double maxW = moveL ? sr : (1.0 - sx);
						double maxH = moveT ? sb : (1.0 - sy);
						if (!moveL && !moveR) maxW = 1.0 - sx;
						if (!moveT && !moveB) maxH = 1.0 - sy;
						if (nw > maxW) { nw = maxW; nh = nw / normRatio; }
						if (nh > maxH) { nh = maxH; nw = nh * normRatio; }
						if (nw < 0.12) { nw = 0.12; nh = nw / normRatio; }
						if (nh < 0.08) { nh = 0.08; nw = nh * normRatio; }

						if (moveL) left = sr - nw;
						else if (!moveR) left = Math.Max(0.0, Math.Min(1.0 - nw, sx + (sw - nw) / 2.0));
						if (moveT) top = sb - nh;
						else if (!moveB) top = Math.Max(0.0, Math.Min(1.0 - nh, sy + (sh - nh) / 2.0));
					}

					CommitPipNormRect(reg, left, top, nw, nh);
				}

				Invalidate();
				RegionViewChanged?.Invoke(_selectedRegion);
				return;
			}

			if (!_isDragging)
			{
				bool overWm = !_isLocked && _wmSettings != null && _wmSettings.WatermarkEnabled && _wmControlRect.Width > 0 && _wmControlRect.Contains(e.Location);
				var hoverHandle = HitTestSelectedPipHandle(e.Location);
				Cursor nextCursor;
				if (_isLocked) nextCursor = Cursors.No;
				else if (overWm) nextCursor = Cursors.SizeAll;
				else if (hoverHandle != PipDragHandle.None) nextCursor = CursorForHandle(hoverHandle);
				else if (IsRegionPipFloating(_selectedRegion) && _pipWindowEditMode && HitTestRegion(e.Location) == _selectedRegion) nextCursor = Cursors.SizeAll;
				else nextCursor = Cursors.Hand;

				if (Cursor != nextCursor) Cursor = nextCursor;
				if (overWm != _wmHovered)
				{
					_wmHovered = overWm;
					Invalidate();
				}
				return;
			}

			if (_isLocked || _task == null) return;
			var curReg = _task.Regions[_selectedRegion];
			if (curReg == null) return;

			int mdx = e.X - _dragStartMouse.X;
			int mdy = e.Y - _dragStartMouse.Y;
			double sensitivity = 200.0 / Math.Max(90.0, Math.Min(_stageRect.Width, _stageRect.Height) * 0.55);
			int nextX = Math.Max(-100, Math.Min(100, _dragStartCropX - (int)Math.Round(mdx * sensitivity)));
			int nextY = Math.Max(-100, Math.Min(100, _dragStartCropY - (int)Math.Round(mdy * sensitivity)));

			if (nextX != curReg.CropXPercent || nextY != curReg.CropYPercent)
			{
				curReg.CropXPercent = nextX;
				curReg.CropYPercent = nextY;
				Invalidate();
				RegionViewChanged?.Invoke(_selectedRegion);
			}
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			if (_isDraggingWm)
			{
				_isDraggingWm = false;
				Cursor = _isLocked ? Cursors.No : (_wmHovered ? Cursors.SizeAll : Cursors.Hand);
				Invalidate();
			}
			if (_pipDragHandle != PipDragHandle.None)
			{
				_pipDragHandle = PipDragHandle.None;
				_snapGuideX = null;
				_snapGuideY = null;
				Cursor = _isLocked ? Cursors.No : Cursors.Hand;
				Invalidate();
			}
			if (_isDragging)
			{
				_isDragging = false;
				Cursor = _isLocked ? Cursors.No : Cursors.Hand;
				Invalidate();
			}
		}

		protected override void OnMouseDoubleClick(MouseEventArgs e)
		{
			base.OnMouseDoubleClick(e);
			if (_isLocked || _task == null) return;
			int hit = HitTestRegion(e.Location);
			if (hit < 0) return;

			// 双击画中画浮窗：在「调小窗位置大小」与「调窗内人物构图」之间快捷切换
			if (IsRegionPipFloating(hit))
			{
				if (_selectedRegion != hit)
				{
					_selectedRegion = hit;
					SelectedRegionChanged?.Invoke(hit);
				}
				_pipWindowEditMode = !_pipWindowEditMode;
				PipEditModeChanged?.Invoke(_pipWindowEditMode);
				Invalidate();
				return;
			}

			var reg = _task.Regions[hit];
			if (reg == null) return;
			reg.ScaleRatio = 1.0;
			reg.CropXPercent = 0;
			reg.CropYPercent = 0;
			Invalidate();
			RegionViewChanged?.Invoke(hit);
		}

		protected override void OnMouseWheel(MouseEventArgs e)
		{
			base.OnMouseWheel(e);
			if (_isLocked || _task == null) return;
			int hit = HitTestRegion(e.Location);
			if (hit >= 0 && hit != _selectedRegion)
			{
				_selectedRegion = hit;
				SelectedRegionChanged?.Invoke(hit);
			}
			var reg = _task.Regions[_selectedRegion];
			if (reg == null) return;

			// 画中画浮窗在「调小窗位置大小」模式下：滚轮围绕中心等比放大/缩小整个浮窗！
			if (IsRegionPipFloating(_selectedRegion) && _pipWindowEditMode)
			{
				var layout = SplitScreenBatchLayoutCatalog.GetById(_task.LayoutId);
				var cur = GetRegionNormRect(layout, _selectedRegion);
				double factor = e.Delta > 0 ? 1.06 : (1.0 / 1.06);
				double nw = cur.Width * factor;
				double nh = cur.Height * factor;
				if (nw > 0.96) { double k = 0.96 / nw; nw *= k; nh *= k; }
				if (nh > 0.96) { double k = 0.96 / nh; nw *= k; nh *= k; }
				if (nw < 0.12) { double k = 0.12 / nw; nw *= k; nh *= k; }
				if (nh < 0.08) { double k = 0.08 / nh; nw *= k; nh *= k; }
				double cx = cur.X + cur.Width / 2.0;
				double cy = cur.Y + cur.Height / 2.0;
				CommitPipNormRect(reg, cx - nw / 2.0, cy - nh / 2.0, nw, nh);
				Invalidate();
				RegionViewChanged?.Invoke(_selectedRegion);
				return;
			}

			double step = e.Delta > 0 ? 0.05 : -0.05;
			double minScale = reg.FitMode == 0 ? 1.0 : 0.50;
			double maxScale = reg.FitMode == 0 ? 3.0 : 2.0;
			double next = Math.Max(minScale, Math.Min(maxScale, Math.Round((reg.ScaleRatio + step) * 20.0) / 20.0));
			if (Math.Abs(next - reg.ScaleRatio) > 0.001)
			{
				reg.ScaleRatio = next;
				Invalidate();
				RegionViewChanged?.Invoke(_selectedRegion);
			}
		}
	}
}
