using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using VideoBatchMerger.SmartCompose;

namespace VideoBatchMerger.SplitScreenBatch
{
	public sealed class RegionRenderGeometry
	{
		public int ScaledW { get; set; }
		public int ScaledH { get; set; }
		public int CropX { get; set; }
		public int CropY { get; set; }
		public int FgW { get; set; }
		public int FgH { get; set; }
		public int FgX { get; set; }
		public int FgY { get; set; }
	}

	public sealed class SeamOverlapPlan
	{
		public Rectangle BaseRect { get; set; }
		public Rectangle ExpandedRect { get; set; }
		public bool FeatherLeft { get; set; }
		public bool FeatherRight { get; set; }
		public bool FeatherTop { get; set; }
		public bool FeatherBottom { get; set; }
		public int FeatherWidthPx { get; set; }
		public int CornerRadiusPx { get; set; }
		public bool IsPipFloating { get; set; }
		public bool HasAnyFeather => FeatherWidthPx > 0 && (FeatherLeft || FeatherRight || FeatherTop || FeatherBottom);
		public bool HasCornerRadius => CornerRadiusPx >= 2;
		public bool NeedsAlphaMask => HasAnyFeather || HasCornerRadius;
	}

	public static class SplitScreenBatchRenderEngine
	{
		private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
		private static readonly Regex VolMeanRegex = new Regex(@"mean_volume:\s*(-?[0-9.]+)\s*dB", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex VolMaxRegex = new Regex(@"max_volume:\s*(-?[0-9.]+)\s*dB", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static readonly Regex BlackDurRegex = new Regex(@"black_duration:\s*([0-9.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
		private static bool? _nvencSupported;

		/// <summary>
		/// 计算指定区域在开启「接缝羽化」时的扩展绘制矩形与需要羽化的内边：
		/// 仅对与更早绘制区域 (j &lt; i) 相邻的内接缝做透明渐变，较早区域只向外延伸半个羽化宽度并保持不透明，
		/// 从而在接缝处形成数学上纯净的 (1-t)*A + t*B 线性混合，绝不产生发黑暗带！
		/// </summary>
		public static SeamOverlapPlan ComputeSeamOverlapPlan(
			SplitScreenBatchLayoutSpec layout,
			int regionIndex,
			int canvasW,
			int canvasH,
			int featherPx,
			SplitScreenRegionViewState reg = null)
		{
			var effNorm = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, reg, regionIndex);
			var baseRect = ComputePixelRect(effNorm, canvasW, canvasH);
			int fPx = Math.Max(0, Math.Min(80, featherPx));
			bool isPipFloating = layout != null && layout.IsPip && regionIndex > 0;

			int cornerRadius = 0;
			if (isPipFloating && reg != null && reg.PipCornerRadius > 0)
			{
				double scale = Math.Min(canvasW, canvasH) / 1080.0;
				int maxR = Math.Max(0, Math.Min(baseRect.Width, baseRect.Height) / 2 - 1);
				cornerRadius = Math.Max(0, Math.Min(maxR, (int)Math.Round(reg.PipCornerRadius * scale)));
			}

			if (isPipFloating)
			{
				int maxSafePip = Math.Max(4, Math.Min(baseRect.Width, baseRect.Height) / 3);
				int effF = fPx >= 2 ? Math.Min(fPx, maxSafePip) : 0;
				return new SeamOverlapPlan
				{
					BaseRect = baseRect,
					ExpandedRect = baseRect,
					IsPipFloating = true,
					CornerRadiusPx = cornerRadius,
					FeatherLeft = effF >= 2,
					FeatherRight = effF >= 2,
					FeatherTop = effF >= 2,
					FeatherBottom = effF >= 2,
					FeatherWidthPx = effF
				};
			}

			if (fPx < 2)
			{
				return new SeamOverlapPlan { BaseRect = baseRect, ExpandedRect = baseRect, FeatherWidthPx = 0 };
			}

			int maxSafe = Math.Max(4, Math.Min(baseRect.Width, baseRect.Height) / 3);
			fPx = Math.Min(fPx, maxSafe);
			if (fPx < 2)
			{
				return new SeamOverlapPlan { BaseRect = baseRect, ExpandedRect = baseRect, FeatherWidthPx = 0 };
			}

			if (layout.IsPip)
			{
				return new SeamOverlapPlan { BaseRect = baseRect, ExpandedRect = baseRect, FeatherWidthPx = 0 };
			}

			var cur = effNorm;
			const float eps = 0.015f;
			bool hasInternalL = cur.X > eps;
			bool hasInternalR = cur.X + cur.Width < 1f - eps;
			bool hasInternalT = cur.Y > eps;
			bool hasInternalB = cur.Y + cur.Height < 1f - eps;

			bool featherL = false, featherR = false, featherT = false, featherB = false;
			for (int j = 0; j < regionIndex; j++)
			{
				var prev = layout.Regions[j];
				bool overlapY = Math.Min(cur.Bottom, prev.Bottom) - Math.Max(cur.Top, prev.Top) > eps;
				bool overlapX = Math.Min(cur.Right, prev.Right) - Math.Max(cur.Left, prev.Left) > eps;
				if (overlapY && Math.Abs(cur.Left - prev.Right) < eps) featherL = true;
				if (overlapY && Math.Abs(cur.Right - prev.Left) < eps) featherR = true;
				if (overlapX && Math.Abs(cur.Top - prev.Bottom) < eps) featherT = true;
				if (overlapX && Math.Abs(cur.Bottom - prev.Top) < eps) featherB = true;
			}

			int half = Math.Max(1, fPx / 2);
			int left = hasInternalL ? Math.Max(0, baseRect.Left - half) : baseRect.Left;
			int right = hasInternalR ? Math.Min(canvasW, baseRect.Right + half) : baseRect.Right;
			int top = hasInternalT ? Math.Max(0, baseRect.Top - half) : baseRect.Top;
			int bottom = hasInternalB ? Math.Min(canvasH, baseRect.Bottom + half) : baseRect.Bottom;

			int w = Math.Max(16, right - left);
			int h = Math.Max(16, bottom - top);
			if (w % 2 != 0 && left + w < canvasW) w++;
			else if (w % 2 != 0 && w > 16) w--;
			if (h % 2 != 0 && top + h < canvasH) h++;
			else if (h % 2 != 0 && h > 16) h--;

			return new SeamOverlapPlan
			{
				BaseRect = baseRect,
				ExpandedRect = new Rectangle(left, top, w, h),
				FeatherLeft = featherL,
				FeatherRight = featherR,
				FeatherTop = featherT,
				FeatherBottom = featherB,
				FeatherWidthPx = fPx
			};
		}

		/// <summary>
		/// 通用接缝羽化重叠计算（供本机手动拼屏模式复用，与批量模式保持完全一致的无暗带平滑融合算法）
		/// </summary>
		public static SeamOverlapPlan ComputeSeamOverlapPlan(
			RectangleF[] normalizedRects,
			bool isPip,
			int regionIndex,
			int canvasW,
			int canvasH,
			int featherPx)
		{
			if (normalizedRects == null || regionIndex < 0 || regionIndex >= normalizedRects.Length)
				return new SeamOverlapPlan();

			var cur = normalizedRects[regionIndex];
			var baseRect = ComputePixelRect(cur, canvasW, canvasH);
			int fPx = Math.Max(0, Math.Min(80, featherPx));
			bool isPipFloating = isPip && regionIndex > 0;

			if (isPipFloating)
			{
				int maxSafePip = Math.Max(4, Math.Min(baseRect.Width, baseRect.Height) / 3);
				int effF = fPx >= 2 ? Math.Min(fPx, maxSafePip) : 0;
				return new SeamOverlapPlan
				{
					BaseRect = baseRect,
					ExpandedRect = baseRect,
					IsPipFloating = true,
					FeatherLeft = effF >= 2,
					FeatherRight = effF >= 2,
					FeatherTop = effF >= 2,
					FeatherBottom = effF >= 2,
					FeatherWidthPx = effF
				};
			}

			if (fPx < 2 || isPip)
				return new SeamOverlapPlan { BaseRect = baseRect, ExpandedRect = baseRect, FeatherWidthPx = 0 };

			int maxSafe = Math.Max(4, Math.Min(baseRect.Width, baseRect.Height) / 3);
			fPx = Math.Min(fPx, maxSafe);
			if (fPx < 2)
				return new SeamOverlapPlan { BaseRect = baseRect, ExpandedRect = baseRect, FeatherWidthPx = 0 };

			const float eps = 0.015f;
			bool hasInternalL = cur.X > eps;
			bool hasInternalR = cur.X + cur.Width < 1f - eps;
			bool hasInternalT = cur.Y > eps;
			bool hasInternalB = cur.Y + cur.Height < 1f - eps;

			bool featherL = false, featherR = false, featherT = false, featherB = false;
			for (int j = 0; j < regionIndex; j++)
			{
				var prev = normalizedRects[j];
				bool overlapY = Math.Min(cur.Bottom, prev.Bottom) - Math.Max(cur.Top, prev.Top) > eps;
				bool overlapX = Math.Min(cur.Right, prev.Right) - Math.Max(cur.Left, prev.Left) > eps;
				if (overlapY && Math.Abs(cur.Left - prev.Right) < eps) featherL = true;
				if (overlapY && Math.Abs(cur.Right - prev.Left) < eps) featherR = true;
				if (overlapX && Math.Abs(cur.Top - prev.Bottom) < eps) featherT = true;
				if (overlapX && Math.Abs(cur.Bottom - prev.Top) < eps) featherB = true;
			}

			int half = Math.Max(1, fPx / 2);
			int left = hasInternalL ? Math.Max(0, baseRect.Left - half) : baseRect.Left;
			int right = hasInternalR ? Math.Min(canvasW, baseRect.Right + half) : baseRect.Right;
			int top = hasInternalT ? Math.Max(0, baseRect.Top - half) : baseRect.Top;
			int bottom = hasInternalB ? Math.Min(canvasH, baseRect.Bottom + half) : baseRect.Bottom;

			int w = Math.Max(16, right - left);
			int h = Math.Max(16, bottom - top);
			if (w % 2 != 0 && left + w < canvasW) w++;
			else if (w % 2 != 0 && w > 16) w--;
			if (h % 2 != 0 && top + h < canvasH) h++;
			else if (h % 2 != 0 && h > 16) h--;

			return new SeamOverlapPlan
			{
				BaseRect = baseRect,
				ExpandedRect = new Rectangle(left, top, w, h),
				FeatherLeft = featherL,
				FeatherRight = featherR,
				FeatherTop = featherT,
				FeatherBottom = featherB,
				FeatherWidthPx = fPx
			};
		}

		/// <summary>
		/// 将接缝羽化 Alpha 渐变直接写入 32bppArgb 预览图，实现预览与 FFmpeg 渲染 1:1 所见即所得
		/// </summary>
		public static void ApplyFeatherAlphaToBitmap(Bitmap bmp, SeamOverlapPlan plan)
		{
			if (bmp == null || plan == null || !plan.HasAnyFeather) return;
			int w = bmp.Width;
			int h = bmp.Height;
			int f = Math.Max(0, plan.FeatherWidthPx);
			if (w < 2 || h < 2 || f < 2) return;

			var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
			try
			{
				int stride = bd.Stride;
				byte[] buf = new byte[stride * h];
				Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
				double hx = w * 0.5;
				double hy = h * 0.5;
				for (int y = 0; y < h; y++)
				{
					double ay = 1.0;
					if (!plan.IsPipFloating)
					{
						if (plan.FeatherTop && y < f) ay = Math.Min(ay, SmoothStep(y / (double)f));
						if (plan.FeatherBottom && (h - 1 - y) < f) ay = Math.Min(ay, SmoothStep((h - 1 - y) / (double)f));
						if (ay >= 0.999 && !plan.FeatherLeft && !plan.FeatherRight) continue;
					}
					int rowOff = y * stride;
					double qy = Math.Abs(y + 0.5 - hy) - hy;
					for (int x = 0; x < w; x++)
					{
						double alpha = ay;
						if (plan.IsPipFloating)
						{
							double qx = Math.Abs(x + 0.5 - hx) - hx;
							double sd = Math.Sqrt(Math.Max(qx, 0.0) * Math.Max(qx, 0.0) + Math.Max(qy, 0.0) * Math.Max(qy, 0.0))
								+ Math.Min(Math.Max(qx, qy), 0.0);
							alpha = SmoothStep((-sd) / f);
						}
						else
						{
							if (plan.FeatherLeft && x < f) alpha = Math.Min(alpha, SmoothStep(x / (double)f));
							if (plan.FeatherRight && (w - 1 - x) < f) alpha = Math.Min(alpha, SmoothStep((w - 1 - x) / (double)f));
						}
						if (alpha >= 0.999) continue;
						int idx = rowOff + x * 4 + 3;
						buf[idx] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(buf[idx] * alpha)));
					}
				}
				Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
			}
			finally
			{
				bmp.UnlockBits(bd);
			}
		}

		public static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
		{
			var path = new GraphicsPath();
			float r = Math.Max(0f, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f));
			if (r < 0.8f)
			{
				path.AddRectangle(bounds);
				path.CloseFigure();
				return path;
			}
			float d = r * 2f;
			path.AddArc(bounds.X, bounds.Y, d, d, 180f, 90f);
			path.AddArc(bounds.Right - d, bounds.Y, d, d, 270f, 90f);
			path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0f, 90f);
			path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90f, 90f);
			path.CloseFigure();
			return path;
		}

		public static void GenerateFeatherMaskPng(string path, SeamOverlapPlan plan)
		{
			int w = Math.Max(2, plan.ExpandedRect.Width);
			int h = Math.Max(2, plan.ExpandedRect.Height);
			int f = Math.Max(0, plan.FeatherWidthPx);
			double r = plan.HasCornerRadius ? Math.Min(plan.CornerRadiusPx, Math.Min(w, h) / 2.0 - 0.5) : 0.0;
			double hx = w * 0.5;
			double hy = h * 0.5;
			double bx = Math.Max(0.0, hx - r);
			double by = Math.Max(0.0, hy - r);

			using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
			var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
			try
			{
				int stride = bd.Stride;
				byte[] buf = new byte[stride * h];
				for (int y = 0; y < h; y++)
				{
					double ay = 1.0;
					if (!plan.IsPipFloating && f >= 2)
					{
						if (plan.FeatherTop && y < f) ay = Math.Min(ay, SmoothStep(y / (double)f));
						if (plan.FeatherBottom && (h - 1 - y) < f) ay = Math.Min(ay, SmoothStep((h - 1 - y) / (double)f));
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
							if (f >= 2)
							{
								alpha = SmoothStep((-sd) / f);
							}
							else if (r >= 1.5)
							{
								alpha = SmoothStep(0.5 - sd / 1.5);
							}
							else
							{
								alpha = 1.0;
							}
						}
						else if (f >= 2)
						{
							if (plan.FeatherLeft && x < f) alpha = Math.Min(alpha, SmoothStep(x / (double)f));
							if (plan.FeatherRight && (w - 1 - x) < f) alpha = Math.Min(alpha, SmoothStep((w - 1 - x) / (double)f));
						}
						byte v = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255.0)));
						int idx = rowOff + x * 4;
						buf[idx] = v;
						buf[idx + 1] = v;
						buf[idx + 2] = v;
						buf[idx + 3] = 255;
					}
				}
				Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
			}
			finally
			{
				bmp.UnlockBits(bd);
			}
			bmp.Save(path, ImageFormat.Png);
		}

		/// <summary>
		/// 为画中画浮窗生成抗锯齿圆角描边透明叠层 PNG（预览与 FFmpeg 渲染 1:1 像素对齐）
		/// </summary>
		public static void GeneratePipBorderOverlayPng(string path, int w, int h, int cornerRadiusPx, int borderWidthPx, string borderColorHex)
		{
			w = Math.Max(4, w);
			h = Math.Max(4, h);
			float bw = Math.Max(1f, Math.Min(24f, borderWidthPx));
			Color col = ParseHexColor(borderColorHex, Color.White);

			using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
			using (var g = Graphics.FromImage(bmp))
			{
				g.Clear(Color.Transparent);
				g.SmoothingMode = SmoothingMode.HighQuality;
				g.PixelOffsetMode = PixelOffsetMode.HighQuality;
				float inset = bw / 2f + 0.25f;
				var inner = new RectangleF(inset, inset, Math.Max(2f, w - inset * 2f), Math.Max(2f, h - inset * 2f));
				float rad = Math.Max(0f, cornerRadiusPx - inset * 0.5f);
				using var borderPath = CreateRoundedRectPath(inner, rad);
				using var pen = new Pen(col, bw) { LineJoin = LineJoin.Round };
				g.DrawPath(pen, borderPath);
			}
			bmp.Save(path, ImageFormat.Png);
		}

		public static double SmoothStep(double t)
		{
			if (t <= 0.0) return 0.0;
			if (t >= 1.0) return 1.0;
			return t * t * (3.0 - 2.0 * t);
		}

		private static int MakeEven(double v, int minEven = 2)
		{
			int n = Math.Max(minEven, (int)Math.Round(v));
			return (n % 2 == 0) ? n : n + 1;
		}

		public static Rectangle ComputePixelRect(RectangleF norm, int canvasW, int canvasH)
		{
			int x = Math.Max(0, (int)Math.Round(norm.X * canvasW));
			int y = Math.Max(0, (int)Math.Round(norm.Y * canvasH));
			int right = Math.Min(canvasW, (int)Math.Round((norm.X + norm.Width) * canvasW));
			int bottom = Math.Min(canvasH, (int)Math.Round((norm.Y + norm.Height) * canvasH));
			int w = Math.Max(16, right - x);
			int h = Math.Max(16, bottom - y);
			if (w % 2 != 0 && x + w < canvasW) w++;
			else if (w % 2 != 0 && w > 16) w--;
			if (h % 2 != 0 && y + h < canvasH) h++;
			else if (h % 2 != 0 && h > 16) h--;
			return new Rectangle(x, y, w, h);
		}

		public static int NormalizeRotationDegrees(int deg)
		{
			int n = ((deg % 360) + 360) % 360;
			return (n / 90) * 90;
		}

		public static (int Width, int Height) GetEffectiveSourceSize(int srcW, int srcH, SplitScreenRegionViewState view)
		{
			int rot = view != null ? NormalizeRotationDegrees(view.RotationDegrees) : 0;
			return (rot == 90 || rot == 270) ? (srcH, srcW) : (srcW, srcH);
		}

		/// <summary>
		/// 预览画布与 FFmpeg 渲染共用同一套几何计算，确保「所见即所得」1:1 像素对齐
		/// </summary>
		public static RegionRenderGeometry ComputeRegionGeometry(int srcW, int srcH, int rectW, int rectH, SplitScreenRegionViewState view)
		{
			var eff = GetEffectiveSourceSize(srcW, srcH, view);
			srcW = Math.Max(16, eff.Width);
			srcH = Math.Max(16, eff.Height);
			rectW = Math.Max(16, rectW);
			rectH = Math.Max(16, rectH);
			view = view ?? new SplitScreenRegionViewState();

			var g = new RegionRenderGeometry();
			int cxPct = Math.Max(-100, Math.Min(100, view.CropXPercent));
			int cyPct = Math.Max(-100, Math.Min(100, view.CropYPercent));

			// Cover 计算（同时供 FitMode=0 铺满裁切 和 FitMode=1 模糊背景层使用）
			double coverZoom = view.FitMode == 0
				? Math.Max(1.0, Math.Min(3.0, view.ScaleRatio <= 0 ? 1.0 : view.ScaleRatio))
				: 1.0;
			double coverFactor = Math.Max(rectW / (double)srcW, rectH / (double)srcH) * coverZoom;
			g.ScaledW = Math.Max(rectW, MakeEven(srcW * coverFactor, rectW));
			g.ScaledH = Math.Max(rectH, MakeEven(srcH * coverFactor, rectH));
			int maxOffX = Math.Max(0, g.ScaledW - rectW);
			int maxOffY = Math.Max(0, g.ScaledH - rectH);
			g.CropX = Math.Max(0, Math.Min(maxOffX, (int)Math.Round(maxOffX * (0.5 + cxPct / 200.0))));
			g.CropY = Math.Max(0, Math.Min(maxOffY, (int)Math.Round(maxOffY * (0.5 + cyPct / 200.0))));

			// Contain / BlurPad 前景计算
			double fgZoom = Math.Max(0.50, Math.Min(2.0, view.ScaleRatio <= 0 ? 1.0 : view.ScaleRatio));
			double containFactor = Math.Min(rectW / (double)srcW, rectH / (double)srcH) * fgZoom;
			g.FgW = MakeEven(srcW * containFactor, 16);
			g.FgH = MakeEven(srcH * containFactor, 16);
			g.FgX = (int)Math.Round((rectW - g.FgW) / 2.0 - (cxPct / 100.0) * rectW * 0.25);
			g.FgY = (int)Math.Round((rectH - g.FgH) / 2.0 - (cyPct / 100.0) * rectH * 0.25);

			return g;
		}

		/// <summary>
		/// 自动检测构图裁切风险（当某格使用铺满裁切且源视频与格子比例悬殊 >= 1.42 倍时标黄提醒）
		/// </summary>
		public static void EvaluateCropRisk(SplitScreenBatchTaskItem task, int canvasW, int canvasH)
		{
			if (task == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(task.LayoutId);
			var risks = new List<string>();
			int count = Math.Min(layout.RegionCount, task.Regions?.Length ?? 0);

			for (int i = 0; i < count; i++)
			{
				var r = task.Regions[i];
				if (r == null || r.SourceWidth <= 0 || r.SourceHeight <= 0) continue;
				if (r.FitMode != 0) continue; // 完整+模糊 / 完整+黑边 绝不裁切人物

				var effNorm = SplitScreenBatchLayoutCatalog.GetEffectiveRegionRect(layout, r, i);
				var rect = ComputePixelRect(effNorm, canvasW, canvasH);
				var eff = GetEffectiveSourceSize(r.SourceWidth, r.SourceHeight, r);
				double srcAr = eff.Width / (double)Math.Max(1, eff.Height);
				double dstAr = rect.Width / (double)Math.Max(1, rect.Height);
				double ratio = Math.Max(srcAr / dstAr, dstAr / srcAr);
				if (ratio >= 1.42)
				{
					string dir = srcAr > dstAr ? "偏宽(横屏进竖格)" : "偏窄(竖屏进横格)";
					risks.Add($"区域{i + 1} {eff.Width}×{eff.Height} {dir}");
				}
			}

			task.HasCropRisk = risks.Count > 0;
			task.CropRiskHint = risks.Count > 0
				? "▲ 比例差异较大，建议微调位置或切「完整+模糊背景」：" + string.Join("；", risks)
				: string.Empty;
		}

		public static string ComputeUrlCacheKey(string urlOrPath)
		{
			using var sha = SHA256.Create();
			byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes((urlOrPath ?? string.Empty).Trim().ToLowerInvariant()));
			var sb = new StringBuilder(16);
			for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
			return sb.ToString();
		}

		/// <summary>
		/// 从谷歌云盘或本地路径缓存指定任务的全部激活区域视频，并提取元数据与首帧预览图
		/// </summary>
		public static async Task DownloadAndPrepareTaskMediaAsync(
			SplitScreenBatchTaskItem task,
			SmartComposeSettings authSettings,
			SplitScreenBatchSettings batchSettings,
			string ffmpegPath,
			string ffprobePath,
			Action<string> log,
			CancellationToken ct,
			bool downloadAllFilledRegions = false)
		{
			if (task == null) return;
			var layout = SplitScreenBatchLayoutCatalog.GetById(task.LayoutId);
			int requiredCount = Math.Min(layout.RegionCount, task.Regions?.Length ?? 0);
			int scanCount = downloadAllFilledRegions ? Math.Min(5, task.Regions?.Length ?? 0) : requiredCount;

			string videosDir = Path.Combine(SplitScreenBatchSettings.CacheRootDir, "videos");
			string thumbsDir = Path.Combine(SplitScreenBatchSettings.CacheRootDir, "thumbs");
			Directory.CreateDirectory(videosDir);
			Directory.CreateDirectory(thumbsDir);

			for (int i = 0; i < scanCount; i++)
			{
				ct.ThrowIfCancellationRequested();
				var reg = task.Regions[i];
				bool isRequired = i < requiredCount;
				if (reg == null || !reg.HasSource)
				{
					if (!isRequired) continue;
					string[] mappedCols = { batchSettings?.ColRegion1, batchSettings?.ColRegion2, batchSettings?.ColRegion3, batchSettings?.ColRegion4, batchSettings?.ColRegion5 };
					string colHint = i < mappedCols.Length && !string.IsNullOrWhiteSpace(mappedCols[i]) ? $"（当前「区域 {i + 1} 链接」映射到 {mappedCols[i]} 列，请核对左侧列映射后重新拉取）" : string.Empty;
					throw new InvalidOperationException($"任务 [{task.TaskName}] 缺少区域 {i + 1} 素材链接{colHint}。");
				}

				try
				{
					if (string.IsNullOrWhiteSpace(reg.LocalVideoPath) || !File.Exists(reg.LocalVideoPath))
					{
						string url = (reg.SourceUrl ?? string.Empty).Trim();
						if (File.Exists(url.Trim('"')))
						{
							reg.LocalVideoPath = url.Trim('"');
						}
						else if (IsGoogleDriveUrl(url))
						{
							string driveId = GoogleWorkspaceClient.ExtractDriveId(url, out bool isFolder);
							if (string.IsNullOrWhiteSpace(driveId))
								throw new InvalidOperationException($"区域 {i + 1} 谷歌云盘链接格式无效：{url}");

							if (isFolder)
							{
								log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 区域{i + 1} 为云盘文件夹，正在读取首个视频...");
								var files = await GoogleWorkspaceClient.ListFolderVideosAsync(authSettings, driveId, ct).ConfigureAwait(false);
								if (files == null || files.Count == 0)
									throw new InvalidOperationException($"区域 {i + 1} 谷歌云盘文件夹内未找到视频文件。");
								driveId = files[0].Id;
							}

							string cachedMp4 = Path.Combine(videosDir, $"gd_{driveId}.mp4");
							if (!File.Exists(cachedMp4) || new FileInfo(cachedMp4).Length < 16384)
							{
								log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 正在下载区域 {i + 1} 云盘素材 ({driveId})...");
								await GoogleWorkspaceClient.DownloadDriveFileAsync(authSettings, driveId, cachedMp4, null, ct).ConfigureAwait(false);
							}
							reg.LocalVideoPath = cachedMp4;
						}
						else if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
						         url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
						{
							string urlKey = ComputeUrlCacheKey(url);
							string cachedMp4 = Path.Combine(videosDir, $"web_{urlKey}.mp4");
							if (!File.Exists(cachedMp4) || new FileInfo(cachedMp4).Length < 16384)
							{
								var (platform, _) = Downloader.DownloadEngine.IdentifyPlatform(url);
								if (Downloader.DownloadEngine.IsDirectMediaUrl(url))
								{
									log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 正在直连下载区域 {i + 1} [{platform}] 视频...");
									bool directOk = await Downloader.DownloadEngine.TryDownloadDirectHttpFileAsync(
										url, cachedMp4, authSettings?.ProxyUrl, null, log, ct).ConfigureAwait(false);
									if (!directOk)
									{
										log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 区域 {i + 1} 切换 yt-dlp 解析下载...");
										await DownloadWebVideoViaYtDlpAsync(url, cachedMp4, ffmpegPath, authSettings?.ProxyUrl, ct).ConfigureAwait(false);
									}
								}
								else
								{
									log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 正在解析下载区域 {i + 1} [{platform}] 视频...");
									try
									{
										await DownloadWebVideoViaYtDlpAsync(url, cachedMp4, ffmpegPath, authSettings?.ProxyUrl, ct).ConfigureAwait(false);
									}
									catch (Exception ytEx) when (!(ytEx is OperationCanceledException))
									{
										log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 区域 {i + 1} yt-dlp 失败，尝试直链下载兜底...");
										bool fallbackOk = false;
										try
										{
											fallbackOk = await Downloader.DownloadEngine.TryDownloadDirectHttpFileAsync(
												url, cachedMp4, authSettings?.ProxyUrl, null, log, ct).ConfigureAwait(false);
										}
										catch { }
										if (!fallbackOk) throw;
									}
								}
							}
							reg.LocalVideoPath = cachedMp4;
						}
						else
						{
							throw new InvalidOperationException($"区域 {i + 1} 链接无效（支持谷歌云盘、Facebook、TikTok、YouTube、Instagram 及本地文件路径）：{url}");
						}
					}

					// 探测分辨率/时长 + 提取缩略图
					string key = ComputeUrlCacheKey(reg.LocalVideoPath + "|" + new FileInfo(reg.LocalVideoPath).Length);
					string thumbPath = Path.Combine(thumbsDir, key + ".jpg");
					var probe = await ProbeVideoAsync(ffprobePath, reg.LocalVideoPath, ct).ConfigureAwait(false);
					reg.SourceWidth = probe.Width;
					reg.SourceHeight = probe.Height;
					reg.SourceDuration = probe.Duration;

					if (!File.Exists(thumbPath) || new FileInfo(thumbPath).Length < 512)
					{
						await ExtractThumbnailAsync(ffmpegPath, reg.LocalVideoPath, thumbPath, probe.Duration, ct).ConfigureAwait(false);
					}
					if (File.Exists(thumbPath))
					{
						reg.ThumbnailPath = thumbPath;
					}
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception ex) when (!isRequired)
				{
					log?.Invoke($"[拼屏下载] 任务[{task.TaskName}] 额外区域 {i + 1} 预下载跳过：{ex.Message}");
				}
			}

			EvaluateCropRisk(task, batchSettings.TargetWidth, batchSettings.TargetHeight);
			if (!task.FramingConfirmed)
			{
				task.Status = task.HasCropRisk ? "▲ 待调构图" : "待审构图";
			}
			else
			{
				task.Status = "✓ 已确认";
			}
		}

		private static bool IsGoogleDriveUrl(string url)
		{
			if (string.IsNullOrWhiteSpace(url)) return false;
			if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
			{
				string host = uri.Host ?? string.Empty;
				return host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase) ||
				       host.Equals("docs.google.com", StringComparison.OrdinalIgnoreCase) ||
				       host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase);
			}
			// 兼容纯 Google Drive 文件/文件夹 ID
			return Regex.IsMatch(url.Trim(), @"^[a-zA-Z0-9_-]{18,}$");
		}

		private static async Task DownloadWebVideoViaYtDlpAsync(
			string url,
			string destMp4Path,
			string ffmpegPath,
			string proxyUrl,
			CancellationToken ct)
		{
			string ytDlp = Downloader.DownloadEngine.FindYtDlpPath();
			if (string.IsNullOrWhiteSpace(ytDlp) || !File.Exists(ytDlp))
				throw new InvalidOperationException("未找到 yt-dlp.exe，无法下载 Facebook/TikTok/YouTube 等网络视频，请在底部【组件 / 模型】检查安装。");

			string tmpDir = Path.Combine(Path.GetDirectoryName(destMp4Path) ?? Path.GetTempPath(), "_dl_" + Guid.NewGuid().ToString("N").Substring(0, 8));
			Directory.CreateDirectory(tmpDir);
			try
			{
				string outTpl = Path.Combine(tmpDir, "video.%(ext)s");
				var sb = new StringBuilder();
				sb.Append("--no-playlist --no-part --concurrent-fragments 8 --retries 10 --fragment-retries 10 --file-access-retries 6 ");
				sb.Append("--extractor-args \"youtube:player_client=default,mweb,web\" --js-runtimes node ");
				sb.Append("-S \"proto:https,vcodec:h264,acodec:m4a,res:1080\" --merge-output-format mp4 --remux-video mp4 ");
				sb.Append("-f \"b[width<=1080][height<=1920][acodec!=none][protocol^=http]/b[height<=1080][acodec!=none][protocol^=http]/bv*[height<=1080][protocol^=http]+ba[protocol^=http]/bv*[width<=1080][height<=1920][protocol^=http]+ba[protocol^=http]/b[acodec!=none]/bv*+ba/b\" ");
				sb.Append($"--output \"{outTpl}\" ");

				if (!string.IsNullOrWhiteSpace(ffmpegPath) && File.Exists(ffmpegPath))
				{
					string ffDir = Path.GetDirectoryName(ffmpegPath);
					if (!string.IsNullOrEmpty(ffDir)) sb.Append($"--ffmpeg-location \"{ffDir}\" ");
				}
				if (!string.IsNullOrWhiteSpace(proxyUrl))
				{
					string safeProxy = proxyUrl.Replace("\"", "").Replace("\r", "").Replace("\n", "").Trim();
					if (!string.IsNullOrWhiteSpace(safeProxy)) sb.Append($"--proxy \"{safeProxy}\" ");
				}
				string cleanUrl = url.Replace("\"", "").Replace("\r", "").Replace("\n", "").Trim();
				sb.Append($"-- \"{cleanUrl}\"");

				await Task.Run(() =>
				{
					var psi = new ProcessStartInfo
					{
						FileName = ytDlp,
						Arguments = sb.ToString(),
						UseShellExecute = false,
						CreateNoWindow = true,
						RedirectStandardOutput = true,
						RedirectStandardError = true,
						StandardOutputEncoding = Encoding.UTF8,
						StandardErrorEncoding = Encoding.UTF8
					};
					// 把便携版内置 tools\node 加入 PATH，供 --js-runtimes node 使用
					string nodeDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "node");
					if (Directory.Exists(nodeDir))
					{
						string oldPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
						psi.EnvironmentVariables["PATH"] = nodeDir + Path.PathSeparator + oldPath;
					}

					using var proc = Process.Start(psi);
					if (proc == null) throw new InvalidOperationException("无法启动 yt-dlp.exe 进程。");

					var stderrBuf = new StringBuilder();
					proc.OutputDataReceived += (_, _) => { };
					proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) stderrBuf.AppendLine(e.Data); };
					proc.BeginOutputReadLine();
					proc.BeginErrorReadLine();

					using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
					{
						if (!proc.WaitForExit(180000))
						{
							try { proc.Kill(); } catch { }
							throw new TimeoutException($"下载超时（>180秒）：{cleanUrl}");
						}
					}

					ct.ThrowIfCancellationRequested();
					if (proc.ExitCode != 0)
					{
						string errLine = stderrBuf.ToString()
							.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
							.LastOrDefault(l => l.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase) >= 0)
							?? stderrBuf.ToString().Trim();
						if (errLine.Length > 220) errLine = errLine.Substring(0, 220) + "...";
						throw new InvalidOperationException($"网络视频下载失败：{errLine}");
					}
				}, ct).ConfigureAwait(false);

				string downloaded = Directory.GetFiles(tmpDir, "video.*")
					.Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
					.OrderByDescending(f => new FileInfo(f).Length)
					.FirstOrDefault();

				if (string.IsNullOrEmpty(downloaded) || new FileInfo(downloaded).Length < 16384)
					throw new InvalidOperationException($"未获取到有效的视频文件：{url}");

				if (File.Exists(destMp4Path)) { try { File.Delete(destMp4Path); } catch { } }
				File.Move(downloaded, destMp4Path);
			}
			finally
			{
				try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
			}
		}

		public static async Task<(int Width, int Height, double Duration, bool HasAudio)> ProbeVideoAsync(
			string ffprobePath, string videoPath, CancellationToken ct)
		{
			return await Task.Run(() =>
			{
				var psi = new ProcessStartInfo
				{
					FileName = ffprobePath,
					Arguments = $"-v error -show_entries stream=codec_type,width,height,duration:stream_tags=rotate:stream_side_data=rotation -show_entries format=duration -of json \"{videoPath}\"",
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					StandardOutputEncoding = Encoding.UTF8
				};
				using var proc = Process.Start(psi);
				string stdout = proc.StandardOutput.ReadToEnd();
				proc.WaitForExit(12000);
				if (!proc.HasExited) { try { proc.Kill(); } catch { } }

				int w = 1080, h = 1920;
				double dur = 0;
				bool hasAudio = false;
				try
				{
					var root = Json.DeserializeObject(stdout) as Dictionary<string, object>;
					if (root != null)
					{
						if (root.TryGetValue("format", out object fObj) && fObj is Dictionary<string, object> fmt &&
							fmt.TryGetValue("duration", out object fd) && fd != null &&
							double.TryParse(fd.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double fmtDur))
						{
							dur = fmtDur;
						}
						if (root.TryGetValue("streams", out object sObj) && sObj is object[] streams)
						{
							foreach (var stObj in streams)
							{
								if (!(stObj is Dictionary<string, object> st)) continue;
								string ctype = st.TryGetValue("codec_type", out object ctObj) ? ctObj?.ToString() : string.Empty;
								if (string.Equals(ctype, "audio", StringComparison.OrdinalIgnoreCase))
								{
									hasAudio = true;
								}
								else if (string.Equals(ctype, "video", StringComparison.OrdinalIgnoreCase))
								{
									int sw = st.TryGetValue("width", out object wo) && int.TryParse(wo?.ToString(), out int wi) ? wi : 0;
									int sh = st.TryGetValue("height", out object ho) && int.TryParse(ho?.ToString(), out int hi) ? hi : 0;
									int rot = 0;
									if (st.TryGetValue("tags", out object to) && to is Dictionary<string, object> tags &&
										tags.TryGetValue("rotate", out object ro) && int.TryParse(ro?.ToString(), out int ri))
									{
										rot = ri;
									}
									else if (st.TryGetValue("side_data_list", out object sdl) && sdl is object[] sdArr)
									{
										foreach (var sd in sdArr)
										{
											if (sd is Dictionary<string, object> sdd && sdd.TryGetValue("rotation", out object sro) &&
												double.TryParse(sro?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double rd))
											{
												rot = (int)Math.Round(rd);
												break;
											}
										}
									}
									if (Math.Abs(rot) % 180 == 90)
									{
										int tmp = sw; sw = sh; sh = tmp;
									}
									if (sw > 0 && sh > 0) { w = sw; h = sh; }
									if (dur <= 0.05 && st.TryGetValue("duration", out object sdo) && sdo != null &&
										double.TryParse(sdo.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double sdur))
									{
										dur = sdur;
									}
								}
							}
						}
					}
				}
				catch { }
				return (w, h, dur > 0.05 ? dur : 5.0, hasAudio);
			}, ct).ConfigureAwait(false);
		}

		private static async Task ExtractThumbnailAsync(string ffmpegPath, string videoPath, string thumbPath, double duration, CancellationToken ct)
		{
			await Task.Run(() =>
			{
				double seek = duration > 2.5 ? Math.Min(1.5, duration * 0.25) : 0.0;
				foreach (double ss in new[] { seek, 0.0 })
				{
					string part = thumbPath + ".part.jpg";
					try
					{
						var psi = new ProcessStartInfo
						{
							FileName = ffmpegPath,
							Arguments = $"-y -hide_banner -loglevel error -ss {ss.ToString("0.##", CultureInfo.InvariantCulture)} -i \"{videoPath}\" -frames:v 1 -vf \"scale='min(720,iw)':-2\" -q:v 4 \"{part}\"",
							UseShellExecute = false,
							CreateNoWindow = true,
							RedirectStandardError = true
						};
						using var proc = Process.Start(psi);
						proc.WaitForExit(10000);
						if (!proc.HasExited) { try { proc.Kill(); } catch { } }
						if (File.Exists(part) && new FileInfo(part).Length > 512)
						{
							if (File.Exists(thumbPath)) { try { File.Delete(thumbPath); } catch { } }
							File.Move(part, thumbPath);
							return;
						}
					}
					catch { }
					finally
					{
						try { if (File.Exists(part)) File.Delete(part); } catch { }
					}
				}
			}, ct).ConfigureAwait(false);
		}

		private static bool DetectWorkingNvenc(string ffmpegPath)
		{
			if (_nvencSupported.HasValue) return _nvencSupported.Value;
			try
			{
				var psi = new ProcessStartInfo
				{
					FileName = ffmpegPath,
					Arguments = "-hide_banner -loglevel error -f lavfi -i color=c=black:s=64x64:d=0.04 -c:v h264_nvenc -f null -",
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardError = true
				};
				using var p = Process.Start(psi);
				p.WaitForExit(5000);
				if (!p.HasExited) { try { p.Kill(); } catch { } }
				_nvencSupported = (p.ExitCode == 0);
			}
			catch { _nvencSupported = false; }
			return _nvencSupported.Value;
		}

		/// <summary>
		/// 单遍 FFmpeg 滤镜链高清渲染：支持 2~5 格、每格独立缩放/XY偏移/旋转镜像/铺满或完整模糊背景、接缝羽化融合、跟随主区域时长与声音、GPU NVENC 自动加速
		/// </summary>
		public static async Task<(double RenderedDuration, bool ExpectedAudio)> RenderTaskSinglePassAsync(
			SplitScreenBatchTaskItem task,
			SplitScreenBatchSettings settings,
			string ffmpegPath,
			string ffprobePath,
			string outputPath,
			double? maxDurationOverrideSec,
			Action<int> progressCallback,
			Action<string> logCallback,
			CancellationToken ct)
		{
			var layout = SplitScreenBatchLayoutCatalog.GetById(task.LayoutId);
			int regionCount = Math.Min(layout.RegionCount, task.Regions?.Length ?? 0);
			if (regionCount < 2)
				throw new InvalidOperationException("拼屏模板至少需要 2 个有效区域。");

			int mainIdx = Math.Max(0, Math.Min(regionCount - 1, task.MainRegionIndex));
			int W = Math.Max(360, (settings.TargetWidth / 2) * 2);
			int H = Math.Max(360, (settings.TargetHeight / 2) * 2);
			int featherPx = Math.Max(0, Math.Min(80, settings.SeamFeatherPx));

			// 探测各区域视频元数据（确认主区域真实时长与音轨状态）
			var probes = new (int Width, int Height, double Duration, bool HasAudio)[regionCount];
			for (int i = 0; i < regionCount; i++)
			{
				var reg = task.Regions[i];
				if (reg == null || !reg.IsDownloaded)
					throw new InvalidOperationException($"区域 {i + 1} 视频未下载，无法渲染。");
				probes[i] = await ProbeVideoAsync(ffprobePath, reg.LocalVideoPath, ct).ConfigureAwait(false);
				reg.SourceWidth = probes[i].Width;
				reg.SourceHeight = probes[i].Height;
				reg.SourceDuration = probes[i].Duration;
			}

			double targetDuration = Math.Max(0.5, probes[mainIdx].Duration);
			if (maxDurationOverrideSec.HasValue && maxDurationOverrideSec.Value > 0.5)
			{
				targetDuration = Math.Min(targetDuration, maxDurationOverrideSec.Value);
			}
			string durStr = targetDuration.ToString("0.###", CultureInfo.InvariantCulture);

			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));

			var tempMasks = new List<string>();
			try
			{
				var inputs = new StringBuilder();
				// Input 0: 底板画布（固定 30fps，长度等于主区域时长）
				inputs.Append($"-f lavfi -i \"color=c=black:s={W}x{H}:r=30:d={durStr}\" ");

				// Inputs 1..regionCount: 各区域视频（副区域短片自动无限循环补齐）
				for (int i = 0; i < regionCount; i++)
				{
					bool loopClip = (i != mainIdx) || (probes[i].Duration < targetDuration - 0.1);
					if (loopClip) inputs.Append("-stream_loop -1 ");
					inputs.Append($"-i \"{task.Regions[i].LocalVideoPath}\" ");
				}

				int nextInputIdx = regionCount + 1;
				var plans = new SeamOverlapPlan[regionCount];
				var maskInputIdx = new int[regionCount];
				var pipBorderInputIdx = new int[regionCount];
				double canvasScale = Math.Min(W, H) / 1080.0;
				for (int i = 0; i < regionCount; i++)
				{
					var reg = task.Regions[i];
					plans[i] = ComputeSeamOverlapPlan(layout, i, W, H, featherPx, reg);
					maskInputIdx[i] = -1;
					pipBorderInputIdx[i] = -1;
					if (plans[i].NeedsAlphaMask)
					{
						string maskPath = Path.Combine(Path.GetTempPath(), $"ssb_fmask_{Guid.NewGuid().ToString("N").Substring(0, 8)}_{i}.png");
						GenerateFeatherMaskPng(maskPath, plans[i]);
						tempMasks.Add(maskPath);
						inputs.Append($"-loop 1 -framerate 30 -t {durStr} -i \"{maskPath}\" ");
						maskInputIdx[i] = nextInputIdx++;
					}
					if (plans[i].IsPipFloating && featherPx == 0 && reg != null && reg.PipBorderWidth > 0)
					{
						int scaledBw = Math.Max(1, (int)Math.Round(reg.PipBorderWidth * canvasScale));
						string borderPath = Path.Combine(Path.GetTempPath(), $"ssb_pbdr_{Guid.NewGuid().ToString("N").Substring(0, 8)}_{i}.png");
						GeneratePipBorderOverlayPng(borderPath, plans[i].ExpandedRect.Width, plans[i].ExpandedRect.Height, plans[i].CornerRadiusPx, scaledBw, reg.PipBorderColorHex);
						tempMasks.Add(borderPath);
						inputs.Append($"-loop 1 -framerate 30 -t {durStr} -i \"{borderPath}\" ");
						pipBorderInputIdx[i] = nextInputIdx++;
					}
				}

				int wmInputIdx = -1;
				Point wmPos = Point.Empty;
				if (settings != null && settings.WatermarkEnabled)
				{
					using var wmBmp = RenderWatermarkOverlayBitmap(settings, W, H, out wmPos);
					if (wmBmp != null)
					{
						string wmPath = Path.Combine(Path.GetTempPath(), $"ssb_wm_{Guid.NewGuid().ToString("N").Substring(0, 8)}.png");
						wmBmp.Save(wmPath, ImageFormat.Png);
						tempMasks.Add(wmPath);
						inputs.Append($"-loop 1 -framerate 30 -t {durStr} -i \"{wmPath}\" ");
						wmInputIdx = nextInputIdx++;
					}
				}

				var fc = new StringBuilder();
				string curCanvas = "0:v";

				for (int i = 0; i < regionCount; i++)
				{
					int inIdx = i + 1;
					var reg = task.Regions[i];
					var plan = plans[i];
					var rect = plan.ExpandedRect;
					var geom = ComputeRegionGeometry(probes[i].Width, probes[i].Height, rect.Width, rect.Height, reg);
					string cellTag = $"cell_{i}";
					string xform = BuildRotationFlipFilter(reg);

					if (reg.FitMode == 1)
					{
						// 完整显示 + 高斯模糊背景（绝不裁切人物身体！）
						fc.Append($"[{inIdx}:v]fps=30,setsar=1{xform},split[bgsrc_{i}][fgsrc_{i}];");
						fc.Append($"[bgsrc_{i}]scale={geom.ScaledW}:{geom.ScaledH}:flags=bilinear,crop={rect.Width}:{rect.Height}:{(geom.ScaledW - rect.Width) / 2}:{(geom.ScaledH - rect.Height) / 2},gblur=sigma=22,eq=brightness=-0.06[bg_{i}];");
						fc.Append($"[fgsrc_{i}]scale={geom.FgW}:{geom.FgH}:flags=lanczos[fg_{i}];");
						fc.Append($"[bg_{i}][fg_{i}]overlay={geom.FgX}:{geom.FgY}:shortest=0:eof_action=repeat[{cellTag}];");
					}
					else if (reg.FitMode == 2)
					{
						// 完整显示 + 纯黑底
						fc.Append($"color=c=black:s={rect.Width}x{rect.Height}:r=30:d={durStr}[blk_{i}];");
						fc.Append($"[{inIdx}:v]fps=30,setsar=1{xform},scale={geom.FgW}:{geom.FgH}:flags=lanczos[fg_{i}];");
						fc.Append($"[blk_{i}][fg_{i}]overlay={geom.FgX}:{geom.FgY}:shortest=0:eof_action=repeat[{cellTag}];");
					}
					else
					{
						// 铺满裁切 + 精准缩放与 XY 平移（与可视化预览 1:1 像素对齐）
						fc.Append($"[{inIdx}:v]fps=30,setsar=1{xform},scale={geom.ScaledW}:{geom.ScaledH}:flags=lanczos,crop={rect.Width}:{rect.Height}:{geom.CropX}:{geom.CropY}[{cellTag}];");
					}

					// 普通分屏使用全局边框；画中画浮窗改用独立的抗锯齿圆角描边层（pipBorderInputIdx）
					if (!plan.IsPipFloating && settings.BorderWidth > 0 && featherPx == 0)
					{
						string bColor = NormalizeFfmpegColor(settings.BorderColorHex, "white");
						int bw = Math.Max(1, Math.Min(24, settings.BorderWidth));
						string borderedTag = $"cellb_{i}";
						fc.Append($"[{cellTag}]drawbox=x=0:y=0:w=iw:h=ih:color={bColor}:t={bw}[{borderedTag}];");
						cellTag = borderedTag;
					}

					if (maskInputIdx[i] >= 0)
					{
						string rgbaTag = $"crgba_{i}";
						string grayTag = $"cmask_{i}";
						string featheredTag = $"cfea_{i}";
						fc.Append($"[{cellTag}]format=rgba[{rgbaTag}];[{maskInputIdx[i]}:v]format=gray[{grayTag}];[{rgbaTag}][{grayTag}]alphamerge[{featheredTag}];");
						cellTag = featheredTag;
					}

					string nextCanvas = $"comp_{i}";
					string curTag = curCanvas == "0:v" ? "[0:v]" : $"[{curCanvas}]";
					string fmtOpt = maskInputIdx[i] >= 0 ? ":format=auto" : string.Empty;
					fc.Append($"{curTag}[{cellTag}]overlay={rect.X}:{rect.Y}{fmtOpt}:shortest=1[{nextCanvas}];");
					curCanvas = nextCanvas;

					if (pipBorderInputIdx[i] >= 0)
					{
						string bOut = $"compb_{i}";
						fc.Append($"[{curCanvas}][{pipBorderInputIdx[i]}:v]overlay={rect.X}:{rect.Y}:format=auto:shortest=1[{bOut}];");
						curCanvas = bOut;
					}
				}

				// 叠加本板块独立视频水印（文字 / 图片，位于拼屏及羽化层最顶层，与实时预览 1:1 像素一致）
				if (wmInputIdx >= 0)
				{
					string curTag = curCanvas == "0:v" ? "[0:v]" : $"[{curCanvas}]";
					fc.Append($"{curTag}[{wmInputIdx}:v]overlay={wmPos.X}:{wmPos.Y}:format=auto:shortest=1[comp_wm];");
					curCanvas = "comp_wm";
				}

				// 音频路由：默认严格跟随区域 1（主区域）声音；若开启混音则叠加全部有声轨道
				string audioMapTag;
				var audioInputs = new List<string>();
				if (task.MixAllAudio)
				{
					for (int i = 0; i < regionCount; i++)
					{
						if (!probes[i].HasAudio || task.Regions[i].VolumePercent <= 0) continue;
						double vol = Math.Max(0.0, Math.Min(2.0, task.Regions[i].VolumePercent / 100.0));
						string aTag = $"aud_{i}";
						fc.Append($"[{i + 1}:a]volume={vol.ToString("0.##", CultureInfo.InvariantCulture)},atrim=0:{durStr},asetpts=PTS-STARTPTS[{aTag}];");
						audioInputs.Add($"[{aTag}]");
					}
				}
				else if (probes[mainIdx].HasAudio)
				{
					double vol = Math.Max(0.0, Math.Min(2.0, (task.Regions[mainIdx].VolumePercent <= 0 ? 100 : task.Regions[mainIdx].VolumePercent) / 100.0));
					fc.Append($"[{mainIdx + 1}:a]volume={vol.ToString("0.##", CultureInfo.InvariantCulture)},atrim=0:{durStr},asetpts=PTS-STARTPTS[a_main];");
					audioInputs.Add("[a_main]");
				}

				bool expectedAudio = audioInputs.Count > 0;
				if (audioInputs.Count == 0)
				{
					// 主视频静音时自动补静音轨，确保兼容各大平台播放器
					fc.Append($"anullsrc=channel_layout=stereo:sample_rate=44100,atrim=0:{durStr}[a_out]");
					audioMapTag = "[a_out]";
				}
				else if (audioInputs.Count == 1)
				{
					if (fc.Length > 0 && fc[fc.Length - 1] == ';') fc.Length--;
					audioMapTag = audioInputs[0];
				}
				else
				{
					fc.Append($"{string.Concat(audioInputs)}amix=inputs={audioInputs.Count}:duration=first:dropout_transition=2[a_out]");
					audioMapTag = "[a_out]";
				}

				bool useNvenc = DetectWorkingNvenc(ffmpegPath);
				string encArgs = BuildEncoderArgs(useNvenc, settings.ExportBitratePreset);
				string fullArgs = $"-y -hide_banner -loglevel error -progress pipe:1 {inputs}-filter_complex \"{fc}\" -map \"[{curCanvas}]\" -map \"{audioMapTag}\" -t {durStr} {encArgs} -c:a aac -b:a 192k -ar 44100 -movflags +faststart \"{outputPath}\"";

				string featherNote = featherPx > 0 ? $"，羽化={featherPx}px" : string.Empty;
				string wmNote = wmInputIdx >= 0 ? (settings.WatermarkType == 1 ? "，图片水印" : "，文字水印") : string.Empty;
				logCallback?.Invoke($"[拼屏渲染] 任务[{task.TaskName}] 模板={layout.DisplayName}，时长={targetDuration:0.0}s{featherNote}{wmNote}，编码器={(useNvenc ? "GPU NVENC" : "CPU x264")}...");

				await Task.Run(() =>
				{
					var psi = new ProcessStartInfo
					{
						FileName = ffmpegPath,
						Arguments = fullArgs,
						UseShellExecute = false,
						CreateNoWindow = true,
						RedirectStandardOutput = true,
						RedirectStandardError = true,
						StandardOutputEncoding = Encoding.UTF8,
						StandardErrorEncoding = Encoding.UTF8
					};

					using var proc = Process.Start(psi);
					if (proc == null) throw new InvalidOperationException("无法启动 FFmpeg 进程。");

					var stderrBuf = new StringBuilder();
					proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) stderrBuf.AppendLine(e.Data); };
					proc.BeginErrorReadLine();

					using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
					{
						string line;
						while ((line = proc.StandardOutput.ReadLine()) != null)
						{
							if (line.StartsWith("out_time_ms=", StringComparison.Ordinal))
							{
								if (long.TryParse(line.Substring(12).Trim(), out long us) && targetDuration > 0.1)
								{
									int pct = Math.Max(0, Math.Min(99, (int)Math.Round((us / 1_000_000.0) / targetDuration * 100.0)));
									progressCallback?.Invoke(pct);
								}
							}
						}
						proc.WaitForExit();
					}

					ct.ThrowIfCancellationRequested();
					if (proc.ExitCode != 0)
					{
						throw new InvalidOperationException($"FFmpeg 单遍拼屏渲染失败 (code {proc.ExitCode}): {stderrBuf}");
					}
					progressCallback?.Invoke(100);
				}, ct).ConfigureAwait(false);

				return (targetDuration, expectedAudio);
			}
			finally
			{
				foreach (string mp in tempMasks)
				{
					try { if (File.Exists(mp)) File.Delete(mp); } catch { }
				}
			}
		}

		/// <summary>
		/// 4 维成片自动质检（文件与分辨率 / 时长同步 / 声音电平 / 画面黑屏检测）
		/// </summary>
		public static async Task<SplitScreenQcResult> RunOutputQualityCheckAsync(
			string outputPath,
			int expectedW,
			int expectedH,
			double expectedDuration,
			bool expectAudio,
			string ffmpegPath,
			string ffprobePath,
			CancellationToken ct)
		{
			var res = new SplitScreenQcResult();
			var issues = new List<string>();

			if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath) || new FileInfo(outputPath).Length < 20480)
			{
				res.Passed = false;
				res.ShortBadge = "× 文件损坏";
				res.DetailSummary = "成片文件不存在或体积过小（<20KB）。";
				return res;
			}

			// 1 & 2) 分辨率、时长、音轨存在性
			var probe = await ProbeVideoAsync(ffprobePath, outputPath, ct).ConfigureAwait(false);
			res.ActualWidth = probe.Width;
			res.ActualHeight = probe.Height;
			res.VideoDuration = probe.Duration;
			res.HasAudio = probe.HasAudio;

			int targetEvenW = Math.Max(360, (expectedW / 2) * 2);
			int targetEvenH = Math.Max(360, (expectedH / 2) * 2);
			if (Math.Abs(probe.Width - targetEvenW) > 4 || Math.Abs(probe.Height - targetEvenH) > 4)
			{
				issues.Add($"分辨率异常({probe.Width}×{probe.Height} ≠ {targetEvenW}×{targetEvenH})");
			}
			if (expectedDuration > 0.5 && Math.Abs(probe.Duration - expectedDuration) > 0.85)
			{
				issues.Add($"时长偏差({probe.Duration:0.0}s vs 预期{expectedDuration:0.0}s)");
			}
			if (!probe.HasAudio)
			{
				issues.Add("缺失音轨");
			}

			// 3 & 4) 单遍 FFmpeg 同步扫描：volumedetect + blackdetect
			await Task.Run(() =>
			{
				string args = $"-hide_banner -i \"{outputPath}\" -vf \"blackdetect=d=1.5:pix_th=0.10\" -af \"volumedetect\" -f null -";
				var psi = new ProcessStartInfo
				{
					FileName = ffmpegPath,
					Arguments = args,
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					StandardErrorEncoding = Encoding.UTF8
				};
				using var proc = Process.Start(psi);
				if (proc == null) return;
				string stderr = proc.StandardError.ReadToEnd();
				proc.WaitForExit(45000);
				if (!proc.HasExited) { try { proc.Kill(); } catch { } }

				var mm = VolMeanRegex.Match(stderr);
				if (mm.Success && double.TryParse(mm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double meanDb))
					res.MeanVolumeDb = meanDb;

				var mx = VolMaxRegex.Match(stderr);
				if (mx.Success && double.TryParse(mx.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double maxDb))
					res.MaxVolumeDb = maxDb;

				double maxBlack = 0;
				foreach (Match bm in BlackDurRegex.Matches(stderr))
				{
					if (double.TryParse(bm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bd) && bd > maxBlack)
						maxBlack = bd;
				}
				res.MaxBlackSegmentSec = maxBlack;
			}, ct).ConfigureAwait(false);

			if (expectAudio && res.MaxVolumeDb < -55.0)
			{
				issues.Add($"声音异常静音(峰值 {res.MaxVolumeDb:0.0} dB)");
			}
			if (res.MaxBlackSegmentSec >= 1.5)
			{
				issues.Add($"画面持续黑屏 {res.MaxBlackSegmentSec:0.0}s");
			}

			res.Passed = issues.Count == 0;
			res.ShortBadge = res.Passed
				? "✓ 质检通过"
				: "× " + issues[0];
			res.DetailSummary = res.Passed
				? $"画面 {res.ActualWidth}×{res.ActualHeight} · 时长 {res.VideoDuration:0.0}s · 音频均值 {res.MeanVolumeDb:0.0}dB · 无黑屏"
				: string.Join("；", issues);
			return res;
		}

		/// <summary>
		/// 统计本地拼屏素材缓存占用
		/// </summary>
		public static (int FileCount, long TotalBytes) GetCacheStats()
		{
			int count = 0;
			long bytes = 0;
			try
			{
				foreach (string sub in new[] { "videos", "thumbs", "render_tmp" })
				{
					string dir = Path.Combine(SplitScreenBatchSettings.CacheRootDir, sub);
					if (!Directory.Exists(dir)) continue;
					foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
					{
						try
						{
							bytes += new FileInfo(f).Length;
							count++;
						}
						catch { }
					}
				}
			}
			catch { }
			return (count, bytes);
		}

		/// <summary>
		/// 安全清理已完成任务的源素材缓存（自动跳过仍被其他未完成任务共用的文件，绝不删除用户外部本地文件）
		/// </summary>
		public static int CleanupTaskSourceMedia(SplitScreenBatchTaskItem completedTask, IEnumerable<SplitScreenBatchTaskItem> allTasks)
		{
			if (completedTask?.Regions == null) return 0;
			string cacheRoot = Path.GetFullPath(SplitScreenBatchSettings.CacheRootDir) + Path.DirectorySeparatorChar;

			var stillInUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (allTasks != null)
			{
				foreach (var other in allTasks)
				{
					if (other == null || ReferenceEquals(other, completedTask)) continue;
					string st = other.Status ?? string.Empty;
					if (st.StartsWith("✓ 已上传") || st.StartsWith("✓ 已完成") || st.StartsWith("✅")) continue;
					if (other.Regions == null) continue;
					foreach (var r in other.Regions)
					{
						if (r == null) continue;
						if (!string.IsNullOrWhiteSpace(r.LocalVideoPath)) stillInUse.Add(Path.GetFullPath(r.LocalVideoPath));
						if (!string.IsNullOrWhiteSpace(r.ThumbnailPath)) stillInUse.Add(Path.GetFullPath(r.ThumbnailPath));
					}
				}
			}

			int deleted = 0;
			foreach (var r in completedTask.Regions)
			{
				if (r == null) continue;
				foreach (string p in new[] { r.LocalVideoPath, r.ThumbnailPath })
				{
					if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
					try
					{
						string full = Path.GetFullPath(p);
						if (!full.StartsWith(cacheRoot, StringComparison.OrdinalIgnoreCase)) continue;
						if (stillInUse.Contains(full)) continue;
						File.Delete(full);
						deleted++;
					}
					catch { }
				}
			}
			return deleted;
		}

		/// <summary>
		/// 一键清理所有未被当前待处理任务占用的缓存视频和缩略图
		/// </summary>
		public static (int DeletedFiles, long FreedBytes) ClearUnusedCache(IEnumerable<SplitScreenBatchTaskItem> activeTasks)
		{
			var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (activeTasks != null)
			{
				foreach (var t in activeTasks)
				{
					if (t?.Regions == null) continue;
					string st = t.Status ?? string.Empty;
					if (st.StartsWith("✓ 已上传") || st.StartsWith("✓ 已完成") || st.StartsWith("✅")) continue;
					if (!string.IsNullOrWhiteSpace(t.OutputLocalPath)) try { keep.Add(Path.GetFullPath(t.OutputLocalPath)); } catch { }
					if (!string.IsNullOrWhiteSpace(t.TaskName))
					{
						try
						{
							string safeName = t.TaskName;
							foreach (char c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');
							safeName = safeName.Trim();
							if (safeName.Length > 80) safeName = safeName.Substring(0, 80);
							keep.Add(Path.GetFullPath(Path.Combine(SplitScreenBatchSettings.CacheRootDir, "render_tmp", safeName + ".mp4")));
						}
						catch { }
					}
					foreach (var r in t.Regions)
					{
						if (r == null) continue;
						if (!string.IsNullOrWhiteSpace(r.LocalVideoPath)) try { keep.Add(Path.GetFullPath(r.LocalVideoPath)); } catch { }
						if (!string.IsNullOrWhiteSpace(r.ThumbnailPath)) try { keep.Add(Path.GetFullPath(r.ThumbnailPath)); } catch { }
					}
				}
			}

			int deleted = 0;
			long freed = 0;
			foreach (string sub in new[] { "videos", "thumbs", "render_tmp" })
			{
				string dir = Path.Combine(SplitScreenBatchSettings.CacheRootDir, sub);
				if (!Directory.Exists(dir)) continue;
				foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
				{
					try
					{
						string full = Path.GetFullPath(f);
						if (keep.Contains(full)) continue;
						long len = new FileInfo(full).Length;
						File.Delete(full);
						deleted++;
						freed += len;
					}
					catch { }
				}
			}
			return (deleted, freed);
		}

		private static string BuildRotationFlipFilter(SplitScreenRegionViewState view)
		{
			if (view == null) return string.Empty;
			int rot = NormalizeRotationDegrees(view.RotationDegrees);
			var sb = new StringBuilder();
			if (rot == 90) sb.Append(",transpose=1");
			else if (rot == 180) sb.Append(",hflip,vflip");
			else if (rot == 270) sb.Append(",transpose=2");
			if (view.FlipHorizontal) sb.Append(",hflip");
			return sb.ToString();
		}

		private static string BuildEncoderArgs(bool useNvenc, int bitratePreset)
		{
			if (useNvenc)
			{
				if (bitratePreset == 2) return "-c:v h264_nvenc -preset p4 -rc vbr -cq 20 -b:v 6500k -maxrate 8500k -bufsize 16000k -pix_fmt yuv420p";
				if (bitratePreset == 0) return "-c:v h264_nvenc -preset p4 -rc vbr -cq 25 -b:v 3200k -maxrate 4500k -bufsize 8000k -pix_fmt yuv420p";
				return "-c:v h264_nvenc -preset p4 -rc vbr -cq 22 -b:v 4800k -maxrate 6500k -bufsize 12000k -pix_fmt yuv420p";
			}
			if (bitratePreset == 2) return "-c:v libx264 -preset veryfast -crf 19 -maxrate 8500k -bufsize 16000k -pix_fmt yuv420p";
			if (bitratePreset == 0) return "-c:v libx264 -preset veryfast -crf 24 -maxrate 4500k -bufsize 8000k -pix_fmt yuv420p";
			return "-c:v libx264 -preset veryfast -crf 21 -maxrate 6500k -bufsize 12000k -pix_fmt yuv420p";
		}

		private static string NormalizeFfmpegColor(string hex, string fallback)
		{
			if (string.IsNullOrWhiteSpace(hex)) return fallback;
			string s = hex.Trim();
			if (Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$")) return "0x" + s.Substring(1);
			return fallback;
		}

		public static Color ParseHexColor(string hex, Color fallback)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(hex)) return fallback;
				string s = hex.Trim();
				if (!s.StartsWith("#")) s = "#" + s;
				if (s.Length == 7)
					return ColorTranslator.FromHtml(s);
			}
			catch { }
			return fallback;
		}

		public static Point ComputeWatermarkPosition(int posMode, int offX, int offY, int canvasW, int canvasH, int wmW, int wmH)
		{
			int x, y;
			switch (posMode)
			{
				case 1: // 右上角
					x = canvasW - wmW - offX;
					y = offY;
					break;
				case 2: // 左下角
					x = offX;
					y = canvasH - wmH - offY;
					break;
				case 3: // 左上角
					x = offX;
					y = offY;
					break;
				case 4: // 底部居中
					x = (canvasW - wmW) / 2;
					y = canvasH - wmH - offY;
					break;
				case 5: // 顶部居中
					x = (canvasW - wmW) / 2;
					y = offY;
					break;
				case 6: // 正中
					x = (canvasW - wmW) / 2;
					y = (canvasH - wmH) / 2;
					break;
				case 7: // 自由坐标（左上角坐标）
					x = offX;
					y = offY;
					break;
				default: // 0: 右下角
					x = canvasW - wmW - offX;
					y = canvasH - wmH - offY;
					break;
			}
			x = Math.Max(0, Math.Min(Math.Max(0, canvasW - wmW), x));
			y = Math.Max(0, Math.Min(Math.Max(0, canvasH - wmH), y));
			return new Point(x, y);
		}

		/// <summary>
		/// 将当前板块独立水印（文字或图片）按目标画布分辨率渲染为透明 ARGB Bitmap，
		/// 供中间预览画布与 FFmpeg 单遍渲染共同复用，实现像素级 1:1 所见即所得。
		/// </summary>
		public static Bitmap RenderWatermarkOverlayBitmap(SplitScreenBatchSettings settings, int canvasW, int canvasH, out Point drawPos)
		{
			drawPos = Point.Empty;
			if (settings == null || !settings.WatermarkEnabled || canvasW <= 0 || canvasH <= 0)
				return null;

			if (settings.WatermarkType == 1)
			{
				// 图片水印
				string path = (settings.WatermarkImagePath ?? string.Empty).Trim();
				if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
					return null;
				try
				{
					byte[] bytes = File.ReadAllBytes(path);
					using var ms = new MemoryStream(bytes);
					using var src = Image.FromStream(ms);
					if (src.Width <= 0 || src.Height <= 0) return null;

					int scalePct = Math.Max(5, Math.Min(60, settings.WatermarkImageScalePercent));
					int targetW = Math.Max(24, (int)Math.Round(canvasW * (scalePct / 100.0)));
					int targetH = Math.Max(16, (int)Math.Round(targetW * (double)src.Height / src.Width));
					if (targetH > canvasH * 0.7)
					{
						double shrink = (canvasH * 0.7) / targetH;
						targetW = Math.Max(24, (int)Math.Round(targetW * shrink));
						targetH = Math.Max(16, (int)Math.Round(targetH * shrink));
					}

					float alpha = Math.Max(0.10f, Math.Min(1.0f, settings.WatermarkImageOpacity / 100f));
					var bmp = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
					using (var g = Graphics.FromImage(bmp))
					{
						g.Clear(Color.Transparent);
						g.SmoothingMode = SmoothingMode.HighQuality;
						g.InterpolationMode = InterpolationMode.HighQualityBicubic;
						g.PixelOffsetMode = PixelOffsetMode.HighQuality;
						using var ia = new ImageAttributes();
						var cm = new ColorMatrix { Matrix33 = alpha };
						ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
						g.DrawImage(src, new Rectangle(0, 0, targetW, targetH), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
					}
					drawPos = ComputeWatermarkPosition(settings.WatermarkPosition, settings.WatermarkOffsetX, settings.WatermarkOffsetY, canvasW, canvasH, targetW, targetH);
					return bmp;
				}
				catch
				{
					return null;
				}
			}
			else
			{
				// 文字水印
				string text = (settings.WatermarkText ?? string.Empty).Trim();
				if (string.IsNullOrWhiteSpace(text))
					return null;

				try
				{
					int fontPx = Math.Max(16, Math.Min(120, settings.WatermarkFontSize));
					float scaledFontPx = fontPx * (Math.Min(canvasW, canvasH) / 1080f);
					scaledFontPx = Math.Max(14f, scaledFontPx);
					float alpha = Math.Max(0.10f, Math.Min(1.0f, settings.WatermarkTextOpacity / 100f));
					int alphaByte = Math.Max(25, Math.Min(255, (int)Math.Round(alpha * 255f)));
					Color baseColor = ParseHexColor(settings.WatermarkTextColorHex, Color.White);
					Color fillColor = Color.FromArgb(alphaByte, baseColor.R, baseColor.G, baseColor.B);

					float strokeW = settings.WatermarkStrokeEnabled ? Math.Max(2f, scaledFontPx * 0.11f) : 0f;
					int pad = (int)Math.Ceiling(strokeW + 10);

					using var family = new FontFamily("Microsoft YaHei UI");
					using var sf = new StringFormat(StringFormatFlags.NoClip)
					{
						Alignment = StringAlignment.Near,
						LineAlignment = StringAlignment.Near
					};

					SizeF measured;
					using (var probeBmp = new Bitmap(4, 4))
					using (var pg = Graphics.FromImage(probeBmp))
					using (var measureFont = new Font(family, scaledFontPx, FontStyle.Bold, GraphicsUnit.Pixel))
					{
						pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
						measured = pg.MeasureString(text, measureFont, (int)(canvasW * 0.92), sf);
					}

					int bmpW = Math.Max(24, Math.Min(canvasW, (int)Math.Ceiling(measured.Width) + pad * 2));
					int bmpH = Math.Max(24, Math.Min(canvasH, (int)Math.Ceiling(measured.Height) + pad * 2));
					var bmp = new Bitmap(bmpW, bmpH, PixelFormat.Format32bppArgb);
					using (var g = Graphics.FromImage(bmp))
					{
						g.Clear(Color.Transparent);
						g.SmoothingMode = SmoothingMode.AntiAlias;
						g.InterpolationMode = InterpolationMode.HighQualityBicubic;
						g.PixelOffsetMode = PixelOffsetMode.HighQuality;
						g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

						var layoutRect = new RectangleF(pad, pad, bmpW - pad * 2, bmpH - pad * 2);
						using var path = new GraphicsPath();
						path.AddString(text, family, (int)FontStyle.Bold, scaledFontPx, layoutRect, sf);

						if (settings.WatermarkStrokeEnabled && strokeW > 0.5f)
						{
							// 柔和深色描边 + 轻阴影，浅色/白色画面下照样清晰可见
							int shadowAlpha = Math.Max(18, (int)Math.Round(alphaByte * 0.55));
							using (var shMatrix = new Matrix())
							{
								shMatrix.Translate(2f, 2f);
								using var shPath = (GraphicsPath)path.Clone();
								shPath.Transform(shMatrix);
								using var shBrush = new SolidBrush(Color.FromArgb(shadowAlpha / 2, 0, 0, 0));
								g.FillPath(shBrush, shPath);
							}
							using var strokePen = new Pen(Color.FromArgb(shadowAlpha, 12, 16, 24), strokeW) { LineJoin = LineJoin.Round };
							g.DrawPath(strokePen, path);
						}

						using var fillBrush = new SolidBrush(fillColor);
						g.FillPath(fillBrush, path);
					}
					drawPos = ComputeWatermarkPosition(settings.WatermarkPosition, settings.WatermarkOffsetX, settings.WatermarkOffsetY, canvasW, canvasH, bmpW, bmpH);
					return bmp;
				}
				catch
				{
					return null;
				}
			}
		}
	}
}
