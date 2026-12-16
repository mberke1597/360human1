using Human360.Mobile.Core.Charts;
using Human360.Mobile.Core.Design;
using Microsoft.Maui.Graphics;

namespace Human360.Mobile.Controls;

/// <summary>
/// Paints a <see cref="RangeChartModel"/> (D48/D50). All geometry is already computed in Mobile.Core; this only scales
/// 0..1 plot fractions to pixels. Colours are the D28 tokens: the data is CoralText (4.5:1 on white), the example-range band
/// is a neutral PeachStrong with dashed Secondary edges, out-of-range readings are a diamond or an amber bar with a diamond
/// cap, so no flag depends on colour alone. No trend lines. Text and its margins follow <see cref="FontScale"/>.
/// </summary>
public sealed class RangeChartDrawable : IDrawable
{
	// Same values as Resources/Styles/Colors.xaml (a Core test keeps the two in step).
	private static readonly Color Data = Color.FromArgb(DesignTokens.Colors["CoralText"]);
	private static readonly Color Flag = Color.FromArgb(DesignTokens.Colors["OutOfRange"]);
	private static readonly Color Band = Color.FromArgb(DesignTokens.Colors["PeachStrong"]);
	private static readonly Color Edge = Color.FromArgb(DesignTokens.Colors["Secondary"]);

	private const float BaseFontSize = 11;

	public RangeChartModel? Model { get; set; }

	/// <summary>The device font scale (1 = default). Chart labels and their margins grow with it, like the page's labels.</summary>
	public float FontScale { get; set; } = 1f;

	public void Draw(ICanvas canvas, RectF dirty)
	{
		if (Model is not { IsEmpty: false } m) return;

		var scale = Math.Clamp(FontScale, 1f, 2f);
		var fontSize = BaseFontSize * scale;
		var left = 34 * scale;
		const float right = 8, top = 8;
		var bottom = 24 * scale;
		var plot = new RectF(left, top, dirty.Width - left - right, dirty.Height - top - bottom);
		if (plot.Width <= 0 || plot.Height <= 0) return;
		float X(double x) => plot.X + (float)x * plot.Width;
		float Y(double y) => plot.Y + (float)y * plot.Height;

		canvas.FontSize = fontSize;
		foreach (var band in m.Bands)
		{
			canvas.FillColor = Band;
			canvas.FillRectangle(plot.X, Y(band.YTop), plot.Width, Y(band.YBottom) - Y(band.YTop));
			canvas.StrokeColor = Edge;
			canvas.StrokeSize = 1.5f;
			canvas.StrokeDashPattern = [4, 3];
			canvas.DrawLine(plot.X, Y(band.YTop), plot.Right, Y(band.YTop));
			canvas.DrawLine(plot.X, Y(band.YBottom), plot.Right, Y(band.YBottom));
			canvas.StrokeDashPattern = null;
			canvas.FontColor = Edge;
			var lineHeight = 16 * scale;
			canvas.DrawString(band.TopLabel, 0, Y(band.YTop) - lineHeight / 2, left - 4, lineHeight, HorizontalAlignment.Right, VerticalAlignment.Center);
			canvas.DrawString(band.BottomLabel, 0, Y(band.YBottom) - lineHeight / 2, left - 4, lineHeight, HorizontalAlignment.Right, VerticalAlignment.Center);
			canvas.DrawString(band.Caption, plot.X + 4, Y(band.YTop) + 1, plot.Width, 14 * scale, HorizontalAlignment.Left, VerticalAlignment.Top);
		}

		canvas.StrokeSize = 2.5f;
		canvas.StrokeLineCap = LineCap.Round;
		ChartPoint? previous = null;
		foreach (var p in m.Points)
		{
			if (previous is not null && p.ConnectsToPrevious)
			{
				canvas.StrokeColor = Data;
				canvas.DrawLine(X(previous.X), Y(previous.Y), X(p.X), Y(p.Y));
			}
			previous = p;
		}
		foreach (var p in m.Points) DrawMarker(canvas, X(p.X), Y(p.Y), p.IsOutOfRange);

		canvas.StrokeSize = 4;
		foreach (var s in m.Segments)
		{
			canvas.StrokeColor = s.IsOutOfRange ? Flag : Data;
			canvas.DrawLine(X(s.X), Y(s.YTop), X(s.X), Y(s.YBottom));
			DrawMarker(canvas, X(s.X), Y(s.YTop), s.IsOutOfRange);
		}

		var barWidth = Math.Max(3f, plot.Width / (RangeChartGeometry.Days(m.Period) * 2f));
		canvas.StrokeSize = barWidth;
		canvas.StrokeLineCap = LineCap.Butt;
		foreach (var b in m.Bars)
		{
			canvas.StrokeColor = b.IsOutOfRange ? Flag : Data;
			var height = Math.Max(4f, Y(b.YBottom) - Y(b.YTop));
			canvas.DrawLine(X(b.X), Y(b.YTop), X(b.X), Y(b.YTop) + height);
		}

		// Shape cue, never colour alone: a diamond cap on top of every flagged bar, the same mark the 7-day readings use.
		foreach (var b in m.Bars)
		{
			if (b.IsOutOfRange) DrawMarker(canvas, X(b.X), Y(b.YTop) - 7, true);
		}

		canvas.FontColor = Edge;
		canvas.FontSize = fontSize;
		var tickWidth = 48 * scale;
		foreach (var t in m.Ticks)
		{
			canvas.DrawString(t.Text, X(t.X) - tickWidth / 2, plot.Bottom + 4, tickWidth, 16 * scale, HorizontalAlignment.Center, VerticalAlignment.Top);
		}
	}

	private static void DrawMarker(ICanvas canvas, float x, float y, bool outOfRange)
	{
		if (outOfRange)
		{
			var path = new PathF();
			path.MoveTo(x, y - 7);
			path.LineTo(x + 7, y);
			path.LineTo(x, y + 7);
			path.LineTo(x - 7, y);
			path.Close();
			canvas.FillColor = Flag;
			canvas.FillPath(path);
		}
		else
		{
			canvas.FillColor = Data;
			canvas.FillCircle(x, y, 5);
		}
	}
}
