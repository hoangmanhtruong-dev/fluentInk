using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IOPath = System.IO.Path;

namespace FluentInk.UI.Services;

public static partial class LatexMathRenderer
{
    public sealed record RenderedMath(
        byte[] PngBytes,
        double DipWidth,
        double DipHeight,
        string NormalizedLatex
    );

    private static readonly Regex BlockMathRegex = new(
        @"\$\$([\s\S]+?)\$\$|\\\[([\s\S]+?)\\\]|\\\((.+?)\\\)|(?<!\$)\$(?!\s|\d+(?:[.,]\d{1,2})?\s*(?:USD|VND|\$|\b))([^\$\n]{2,140}?)\$(?!\$)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250)
    );

    public static bool TryExtractMathBlocks(
        string text,
        out List<(string Raw, string Latex, bool IsDisplay)> blocks
    )
    {
        blocks = [];
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in BlockMathRegex.Matches(text))
        {
            bool isDisplay = m.Groups[1].Success || m.Groups[2].Success;
            string inner =
                m.Groups[1].Success ? m.Groups[1].Value :
                m.Groups[2].Success ? m.Groups[2].Value :
                m.Groups[3].Success ? m.Groups[3].Value :
                m.Groups[4].Value;
            var trimmed = inner.Trim();
            if (trimmed.Length == 0)
                continue;
            // For single $...$, require at least one math indicator so currency or plain words aren't captured.
            if (!isDisplay && !m.Groups[3].Success && !LooksLikeMath(trimmed))
                continue;
            if (seen.Add(trimmed))
                blocks.Add((m.Value, trimmed, isDisplay));
        }
        return blocks.Count > 0;
    }

    private static bool LooksLikeMath(string s) =>
        s.Contains('\\') || s.Contains('^') || s.Contains('_')
        || s.Contains('=') || s.Contains('+') || s.Contains('×')
        || s.Contains('/') || s.Contains('∑') || s.Contains('∫');

    public static RenderedMath RenderToPng(string latex, double fontSizeDip, uint colorArgb)
    {
        string normalized = (latex ?? string.Empty).Trim();
        if (normalized.Length == 0)
            normalized = "x";
        double clampedSize = Math.Clamp(double.IsFinite(fontSizeDip) ? fontSizeDip : 24, 12, 72);

        byte a = (byte)(colorArgb >> 24);
        byte r = (byte)(colorArgb >> 16);
        byte g = (byte)(colorArgb >> 8);
        byte b = (byte)colorArgb;
        if (a == 0) a = 255;
        var wpfColor = Color.FromArgb(a, r, g, b);

        RenderedMath? result = null;
        if (Application.Current?.Dispatcher is { } dispatcher && dispatcher.CheckAccess())
        {
            result = RenderInternal(normalized, clampedSize, wpfColor);
        }
        else if (Application.Current?.Dispatcher is { } appDispatcher)
        {
            result = appDispatcher.Invoke(() => RenderInternal(normalized, clampedSize, wpfColor));
        }
        else
        {
            var tcs = new TaskCompletionSource<RenderedMath>();
            var thread = new Thread(() =>
            {
                try { tcs.SetResult(RenderInternal(normalized, clampedSize, wpfColor)); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            result = tcs.Task.GetAwaiter().GetResult();
        }
        return result;
    }

    private static RenderedMath RenderInternal(string latex, double fontSize, Color color)
    {
        var tokens = Tokenize(latex);
        int pos = 0;
        var root = ParseSequence(tokens, ref pos, stopAt: null);

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var ctx = new RenderCtx(brush, fontSize);
        var measured = root.Measure(ctx, fontSize, isItalicMath: true);

        const double padX = 10;
        const double padY = 8;
        double dipW = Math.Clamp(Math.Ceiling(measured.Width + padX * 2), 24, 900);
        double dipH = Math.Clamp(Math.Ceiling(measured.Height + padY * 2), 24, 600);

        const double scale = 3.0;
        int pxW = Math.Clamp((int)Math.Ceiling(dipW * scale), 48, 1800);
        int pxH = Math.Clamp((int)Math.Ceiling(dipH * scale), 48, 1200);
        double actualScaleX = pxW / dipW;
        double actualScaleY = pxH / dipH;
        double renderScale = Math.Min(actualScaleX, actualScaleY);
        dipW = pxW / renderScale;
        dipH = pxH / renderScale;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(renderScale, renderScale));
            root.Draw(dc, ctx, fontSize, padX, padY + measured.Ascent, isItalicMath: true);
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return new RenderedMath(ms.ToArray(), dipW, dipH, latex);
    }

    // -------------------------------------------------------------------------
    // Tokenization & Recursive Box AST Parser
    // -------------------------------------------------------------------------
    private enum TokKind { Command, Char, LBrace, RBrace, Sup, Sub, Amp, NewLine }
    private sealed record Tok(TokKind Kind, string Text);

    private static List<Tok> Tokenize(string s)
    {
        var list = new List<Tok>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\')
            {
                if (i + 1 < s.Length && s[i + 1] == '\\')
                {
                    list.Add(new(TokKind.NewLine, "\\\\"));
                    i++;
                }
                else if (i + 1 < s.Length && !char.IsLetter(s[i + 1]))
                {
                    list.Add(new(TokKind.Command, "\\" + s[i + 1]));
                    i++;
                }
                else
                {
                    int start = i + 1;
                    int j = start;
                    while (j < s.Length && char.IsLetter(s[j]))
                        j++;
                    list.Add(new(TokKind.Command, "\\" + s[start..j]));
                    i = j - 1;
                }
            }
            else if (c == '{') list.Add(new(TokKind.LBrace, "{"));
            else if (c == '}') list.Add(new(TokKind.RBrace, "}"));
            else if (c == '^') list.Add(new(TokKind.Sup, "^"));
            else if (c == '_') list.Add(new(TokKind.Sub, "_"));
            else if (c == '&') list.Add(new(TokKind.Amp, "&"));
            else if (c == '$' && (i == 0 || s[i - 1] != '\\')) continue;
            else list.Add(new(TokKind.Char, c.ToString()));
        }
        return list;
    }

    private sealed class RenderCtx(Brush brush, double baseSize)
    {
        public Brush Brush { get; } = brush;
        public double BaseSize { get; } = baseSize;
        public Typeface MathItalic { get; } = new(new FontFamily("Cambria Math, Cambria, Times New Roman"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal);
        public Typeface MathRegular { get; } = new(new FontFamily("Cambria Math, Cambria, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public Typeface MathBold { get; } = new(new FontFamily("Cambria Math, Cambria, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        public Typeface TextUi { get; } = new(new FontFamily("Segoe UI, Cambria"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public FormattedText MakeText(string text, double size, Typeface face) =>
            new(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                face,
                Math.Max(6, size),
                Brush,
                1.0
            );
    }

    private readonly record struct BoxMetrics(double Width, double Ascent, double Descent)
    {
        public double Height => Ascent + Descent;
    }

    private abstract class MathNode
    {
        public abstract BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath);
        public abstract void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath);
    }

    private sealed class RowNode(List<MathNode> children) : MathNode
    {
        public List<MathNode> Children { get; } = children;
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            if (Children.Count == 0)
                return new(size * 0.25, size * 0.7, size * 0.2);
            double w = 0, asc = 0, desc = 0;
            foreach (var c in Children)
            {
                var m = c.Measure(ctx, size, isItalicMath);
                w += m.Width;
                asc = Math.Max(asc, m.Ascent);
                desc = Math.Max(desc, m.Descent);
            }
            return new(w, asc, desc);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            double cur = x;
            foreach (var c in Children)
            {
                var m = c.Measure(ctx, size, isItalicMath);
                c.Draw(dc, ctx, size, cur, baselineY, isItalicMath);
                cur += m.Width;
            }
        }
    }

    private sealed class TextRunNode(string text, bool forceRegular = false, bool forceBold = false, bool isOperator = false) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            var face = forceBold ? ctx.MathBold
                : forceRegular ? ctx.TextUi
                : (isItalicMath && IsAsciiLetter(text) ? ctx.MathItalic : ctx.MathRegular);
            var ft = ctx.MakeText(text, isOperator ? size * 1.15 : size, face);
            double pad = isOperator ? size * 0.14 : 0;
            return new(Math.Max(ft.WidthIncludingTrailingWhitespace, ft.Width) + pad * 2, ft.Baseline, Math.Max(0, ft.Height - ft.Baseline));
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            var face = forceBold ? ctx.MathBold
                : forceRegular ? ctx.TextUi
                : (isItalicMath && IsAsciiLetter(text) ? ctx.MathItalic : ctx.MathRegular);
            var ft = ctx.MakeText(text, isOperator ? size * 1.15 : size, face);
            double pad = isOperator ? size * 0.14 : 0;
            dc.DrawText(ft, new Point(x + pad, baselineY - ft.Baseline));
        }

        private static bool IsAsciiLetter(string s) =>
            s.Length == 1 && ((s[0] >= 'a' && s[0] <= 'z') || (s[0] >= 'A' && s[0] <= 'Z'));
    }

    private sealed class AccentNode(MathNode inner, string kind) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            var m = inner.Measure(ctx, size, isItalicMath);
            return new(Math.Max(m.Width, size * 0.5), m.Ascent + size * 0.28, m.Descent);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            var m = inner.Measure(ctx, size, isItalicMath);
            double innerW = Math.Max(m.Width, size * 0.5);
            inner.Draw(dc, ctx, size, x + (innerW - m.Width) / 2, baselineY, isItalicMath);
            double yTop = baselineY - m.Ascent - size * 0.1;
            var pen = new Pen(ctx.Brush, Math.Max(1.0, size * 0.065));
            pen.Freeze();
            if (kind == "hat")
            {
                dc.DrawLine(pen, new Point(x + innerW * 0.15, yTop + size * 0.08), new Point(x + innerW * 0.5, yTop - size * 0.08));
                dc.DrawLine(pen, new Point(x + innerW * 0.5, yTop - size * 0.08), new Point(x + innerW * 0.85, yTop + size * 0.08));
            }
            else if (kind == "vec")
            {
                dc.DrawLine(pen, new Point(x + 2, yTop), new Point(x + innerW - 2, yTop));
                dc.DrawLine(pen, new Point(x + innerW - 6, yTop - size * 0.08), new Point(x + innerW - 2, yTop));
                dc.DrawLine(pen, new Point(x + innerW - 6, yTop + size * 0.08), new Point(x + innerW - 2, yTop));
            }
            else
            {
                dc.DrawLine(pen, new Point(x + 1, yTop), new Point(x + innerW - 1, yTop));
            }
        }
    }

    private sealed class FracNode(MathNode num, MathNode den) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            double subSize = size * 0.78;
            var mn = num.Measure(ctx, subSize, isItalicMath);
            var md = den.Measure(ctx, subSize, isItalicMath);
            double w = Math.Max(mn.Width, md.Width) + size * 0.28;
            double gap = size * 0.14;
            double axisOffset = size * 0.28;
            double asc = axisOffset + gap + mn.Height;
            double desc = Math.Max(size * 0.2, md.Height + gap - axisOffset);
            return new(w, asc, desc);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            double subSize = size * 0.78;
            var mn = num.Measure(ctx, subSize, isItalicMath);
            var md = den.Measure(ctx, subSize, isItalicMath);
            double w = Math.Max(mn.Width, md.Width) + size * 0.28;
            double gap = size * 0.14;
            double axisY = baselineY - size * 0.28;

            var pen = new Pen(ctx.Brush, Math.Max(1.0, size * 0.065));
            pen.Freeze();
            dc.DrawLine(pen, new Point(x + size * 0.06, axisY), new Point(x + w - size * 0.06, axisY));

            num.Draw(dc, ctx, subSize, x + (w - mn.Width) / 2, axisY - gap - mn.Descent, isItalicMath);
            den.Draw(dc, ctx, subSize, x + (w - md.Width) / 2, axisY + gap + md.Ascent, isItalicMath);
        }
    }

    private sealed class SqrtNode(MathNode body, MathNode? index) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            var mb = body.Measure(ctx, size, isItalicMath);
            double lead = size * 0.56;
            if (index != null)
                lead = Math.Max(lead, index.Measure(ctx, size * 0.55, isItalicMath).Width + size * 0.26);
            return new(lead + mb.Width + size * 0.14, mb.Ascent + size * 0.22, mb.Descent + size * 0.06);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            var mb = body.Measure(ctx, size, isItalicMath);
            double lead = size * 0.56;
            double idxW = 0;
            if (index != null)
            {
                var mi = index.Measure(ctx, size * 0.55, isItalicMath);
                idxW = mi.Width;
                lead = Math.Max(lead, idxW + size * 0.26);
                index.Draw(dc, ctx, size * 0.55, x + 2, baselineY - mb.Ascent * 0.55, isItalicMath);
            }
            double topY = baselineY - mb.Ascent - size * 0.16;
            double botY = baselineY + mb.Descent;
            double midY = baselineY - mb.Ascent * 0.25;
            double hookX = x + Math.Max(2, lead - size * 0.42);
            double dipX = x + lead - size * 0.22;
            double joinX = x + lead - size * 0.04;
            double endX = x + lead + mb.Width + size * 0.08;

            var pen = new Pen(ctx.Brush, Math.Max(1.1, size * 0.07)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            var geo = new StreamGeometry();
            using (var gc = geo.Open())
            {
                gc.BeginFigure(new Point(hookX, midY), false, false);
                gc.LineTo(new Point(dipX, botY), true, true);
                gc.LineTo(new Point(joinX, topY), true, true);
                gc.LineTo(new Point(endX, topY), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
            body.Draw(dc, ctx, size, x + lead, baselineY, isItalicMath);
        }
    }

    private sealed class ScriptNode(MathNode baseNode, MathNode? sub, MathNode? sup, bool stackedLimits) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            var mb = baseNode.Measure(ctx, size, isItalicMath);
            double ss = size * 0.65;
            var mSub = sub?.Measure(ctx, ss, isItalicMath);
            var mSup = sup?.Measure(ctx, ss, isItalicMath);
            if (stackedLimits)
            {
                double w = Math.Max(mb.Width, Math.Max(mSub?.Width ?? 0, mSup?.Width ?? 0)) + size * 0.08;
                double asc = mb.Ascent + (mSup != null ? mSup.Value.Height + size * 0.06 : 0);
                double desc = mb.Descent + (mSub != null ? mSub.Value.Height + size * 0.06 : 0);
                return new(w, asc, desc);
            }
            double scriptW = Math.Max(mSub?.Width ?? 0, mSup?.Width ?? 0);
            double newAsc = mb.Ascent + (mSup != null ? Math.Max(0, mSup.Value.Height - size * 0.25) : 0);
            double newDesc = mb.Descent + (mSub != null ? Math.Max(0, mSub.Value.Height - size * 0.22) : 0);
            return new(mb.Width + scriptW + size * 0.05, newAsc, newDesc);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            var mb = baseNode.Measure(ctx, size, isItalicMath);
            double ss = size * 0.65;
            var mSub = sub?.Measure(ctx, ss, isItalicMath);
            var mSup = sup?.Measure(ctx, ss, isItalicMath);
            if (stackedLimits)
            {
                double w = Math.Max(mb.Width, Math.Max(mSub?.Width ?? 0, mSup?.Width ?? 0)) + size * 0.08;
                baseNode.Draw(dc, ctx, size, x + (w - mb.Width) / 2, baselineY, isItalicMath);
                if (sup != null && mSup != null)
                    sup.Draw(dc, ctx, ss, x + (w - mSup.Value.Width) / 2, baselineY - mb.Ascent - size * 0.06 - mSup.Value.Descent, isItalicMath);
                if (sub != null && mSub != null)
                    sub.Draw(dc, ctx, ss, x + (w - mSub.Value.Width) / 2, baselineY + mb.Descent + size * 0.06 + mSub.Value.Ascent, isItalicMath);
                return;
            }
            baseNode.Draw(dc, ctx, size, x, baselineY, isItalicMath);
            double sx = x + mb.Width + size * 0.03;
            if (sup != null)
                sup.Draw(dc, ctx, ss, sx, baselineY - size * 0.38, isItalicMath);
            if (sub != null)
                sub.Draw(dc, ctx, ss, sx, baselineY + size * 0.22, isItalicMath);
        }
    }

    private sealed class DelimNode(MathNode inner, string left, string right) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            var mi = inner.Measure(ctx, size, isItalicMath);
            double bw = size * 0.34;
            double padL = left.Length > 0 ? bw : 0;
            double padR = right.Length > 0 ? bw : 0;
            return new(padL + mi.Width + padR, mi.Ascent + size * 0.05, mi.Descent + size * 0.05);
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            var mi = inner.Measure(ctx, size, isItalicMath);
            double bw = size * 0.34;
            double padL = left.Length > 0 ? bw : 0;
            double topY = baselineY - mi.Ascent - size * 0.04;
            double botY = baselineY + mi.Descent + size * 0.04;
            var pen = new Pen(ctx.Brush, Math.Max(1.1, size * 0.065));
            pen.Freeze();

            if (left.Length > 0) DrawBracket(dc, pen, left, x + bw * 0.5, topY, botY, true);
            inner.Draw(dc, ctx, size, x + padL, baselineY, isItalicMath);
            if (right.Length > 0) DrawBracket(dc, pen, right, x + padL + mi.Width + bw * 0.5, topY, botY, false);
        }

        private static void DrawBracket(DrawingContext dc, Pen pen, string ch, double cx, double top, double bot, bool isLeft)
        {
            double h = Math.Max(8, bot - top);
            double dx = Math.Min(6, h * 0.14) * (isLeft ? 1 : -1);
            if (ch == "|")
            {
                dc.DrawLine(pen, new Point(cx, top), new Point(cx, bot));
                return;
            }
            if (ch is "[" or "]")
            {
                dc.DrawLine(pen, new Point(cx, top), new Point(cx, bot));
                dc.DrawLine(pen, new Point(cx, top), new Point(cx + dx, top));
                dc.DrawLine(pen, new Point(cx, bot), new Point(cx + dx, bot));
                return;
            }
            if (ch is "{" or "}")
            {
                double mid = (top + bot) / 2;
                var geo = new StreamGeometry();
                using (var gc = geo.Open())
                {
                    gc.BeginFigure(new Point(cx + dx, top), false, false);
                    gc.BezierTo(new Point(cx, top), new Point(cx, mid - h * 0.06), new Point(cx - dx * 0.65, mid), true, true);
                    gc.BezierTo(new Point(cx, mid + h * 0.06), new Point(cx, bot), new Point(cx + dx, bot), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
                return;
            }
            var paren = new StreamGeometry();
            using (var gc = paren.Open())
            {
                gc.BeginFigure(new Point(cx + dx, top), false, false);
                gc.QuadraticBezierTo(new Point(cx - dx * 1.1, (top + bot) / 2), new Point(cx + dx, bot), true, true);
            }
            paren.Freeze();
            dc.DrawGeometry(null, pen, paren);
        }
    }

    private sealed class MatrixNode(List<List<MathNode>> rows, string env) : MathNode
    {
        public override BoxMetrics Measure(RenderCtx ctx, double size, bool isItalicMath)
        {
            double sub = size * 0.84;
            int cols = rows.Count == 0 ? 1 : rows.Max(r => r.Count);
            var colW = new double[cols];
            double totalH = 0;
            foreach (var r in rows)
            {
                double rh = 0;
                for (int c = 0; c < r.Count; c++)
                {
                    var m = r[c].Measure(ctx, sub, isItalicMath);
                    colW[c] = Math.Max(colW[c], m.Width);
                    rh = Math.Max(rh, m.Height);
                }
                totalH += rh + size * 0.18;
            }
            double colGap = size * 0.45;
            double bodyW = colW.Sum() + Math.Max(0, cols - 1) * colGap;
            double bracket = env == "cases" ? size * 0.38 : size * 0.7;
            double mid = totalH / 2;
            return new(bodyW + bracket + size * 0.16, mid + size * 0.24, Math.Max(size * 0.2, mid - size * 0.24));
        }

        public override void Draw(DrawingContext dc, RenderCtx ctx, double size, double x, double baselineY, bool isItalicMath)
        {
            double sub = size * 0.84;
            int cols = rows.Count == 0 ? 1 : rows.Max(r => r.Count);
            var colW = new double[cols];
            var rowAsc = new double[rows.Count];
            var rowDesc = new double[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < rows[r].Count; c++)
                {
                    var m = rows[r][c].Measure(ctx, sub, isItalicMath);
                    colW[c] = Math.Max(colW[c], m.Width);
                    rowAsc[r] = Math.Max(rowAsc[r], m.Ascent);
                    rowDesc[r] = Math.Max(rowDesc[r], m.Descent);
                }
            }
            double colGap = size * 0.45;
            double bodyW = colW.Sum() + Math.Max(0, cols - 1) * colGap;
            double totalH = Enumerable.Range(0, rows.Count).Sum(r => rowAsc[r] + rowDesc[r] + size * 0.18);
            double topY = baselineY - size * 0.24 - totalH / 2;
            double botY = topY + totalH;

            string leftD = env switch
            {
                "bmatrix" => "[",
                "vmatrix" => "|",
                "cases" => "{",
                _ => "(",
            };
            string rightD = env switch
            {
                "bmatrix" => "]",
                "vmatrix" => "|",
                "cases" => "",
                _ => ")",
            };

            var pen = new Pen(ctx.Brush, Math.Max(1.1, size * 0.065));
            pen.Freeze();
            double padL = size * 0.36;
            DrawSimpleBracket(dc, pen, leftD, x + padL * 0.5, topY, botY, true);
            if (!string.IsNullOrEmpty(rightD))
                DrawSimpleBracket(dc, pen, rightD, x + padL + bodyW + padL * 0.5, topY, botY, false);

            double curY = topY + size * 0.09;
            for (int r = 0; r < rows.Count; r++)
            {
                double rowBaseline = curY + rowAsc[r];
                double curX = x + padL;
                for (int c = 0; c < rows[r].Count; c++)
                {
                    var m = rows[r][c].Measure(ctx, sub, isItalicMath);
                    double cellX = env == "cases" ? curX : curX + (colW[c] - m.Width) / 2;
                    rows[r][c].Draw(dc, ctx, sub, cellX, rowBaseline, isItalicMath);
                    curX += colW[c] + colGap;
                }
                curY += rowAsc[r] + rowDesc[r] + size * 0.18;
            }
        }

        private static void DrawSimpleBracket(DrawingContext dc, Pen pen, string ch, double cx, double top, double bot, bool isLeft)
        {
            double dx = 4.5 * (isLeft ? 1 : -1);
            if (ch == "|") dc.DrawLine(pen, new Point(cx, top), new Point(cx, bot));
            else if (ch is "[" or "]")
            {
                dc.DrawLine(pen, new Point(cx, top), new Point(cx, bot));
                dc.DrawLine(pen, new Point(cx, top), new Point(cx + dx, top));
                dc.DrawLine(pen, new Point(cx, bot), new Point(cx + dx, bot));
            }
            else if (ch == "{")
            {
                double mid = (top + bot) / 2;
                var geo = new StreamGeometry();
                using (var gc = geo.Open())
                {
                    gc.BeginFigure(new Point(cx + dx, top), false, false);
                    gc.QuadraticBezierTo(new Point(cx, (top + mid) / 2), new Point(cx - dx * 0.7, mid), true, true);
                    gc.QuadraticBezierTo(new Point(cx, (mid + bot) / 2), new Point(cx + dx, bot), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
            else
            {
                var geo = new StreamGeometry();
                using (var gc = geo.Open())
                {
                    gc.BeginFigure(new Point(cx + dx, top), false, false);
                    gc.QuadraticBezierTo(new Point(cx - dx, (top + bot) / 2), new Point(cx + dx, bot), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
        }
    }

    private static MathNode ParseSequence(List<Tok> tokens, ref int pos, string? stopAt)
    {
        var nodes = new List<MathNode>();
        while (pos < tokens.Count)
        {
            var t = tokens[pos];
            if (t.Kind == TokKind.RBrace || t.Kind == TokKind.Amp || t.Kind == TokKind.NewLine)
                break;
            if (stopAt != null && t.Kind == TokKind.Command && t.Text == stopAt)
                break;
            nodes.Add(ParseAtomWithScripts(tokens, ref pos));
        }
        return nodes.Count == 1 ? nodes[0] : new RowNode(nodes);
    }

    private static MathNode ParseAtomWithScripts(List<Tok> tokens, ref int pos)
    {
        var (atom, isLargeOp) = ParseAtom(tokens, ref pos);
        MathNode? sub = null;
        MathNode? sup = null;
        while (pos < tokens.Count && tokens[pos].Kind is TokKind.Sub or TokKind.Sup)
        {
            var kind = tokens[pos].Kind;
            pos++;
            var arg = ParseGroupOrAtom(tokens, ref pos);
            if (kind == TokKind.Sub) sub = arg;
            else sup = arg;
        }
        if (sub == null && sup == null)
            return atom;
        return new ScriptNode(atom, sub, sup, isLargeOp);
    }

    private static MathNode ParseGroupOrAtom(List<Tok> tokens, ref int pos)
    {
        if (pos >= tokens.Count)
            return new TextRunNode("");
        if (tokens[pos].Kind == TokKind.LBrace)
        {
            pos++;
            var inner = ParseSequence(tokens, ref pos, null);
            if (pos < tokens.Count && tokens[pos].Kind == TokKind.RBrace)
                pos++;
            return inner;
        }
        return ParseAtom(tokens, ref pos).Node;
    }

    private static (MathNode Node, bool IsLargeOp) ParseAtom(List<Tok> tokens, ref int pos)
    {
        if (pos >= tokens.Count)
            return (new TextRunNode(""), false);

        var t = tokens[pos++];
        if (t.Kind == TokKind.LBrace)
        {
            var inner = ParseSequence(tokens, ref pos, null);
            if (pos < tokens.Count && tokens[pos].Kind == TokKind.RBrace)
                pos++;
            return (inner, false);
        }
        if (t.Kind == TokKind.Char)
        {
            if (char.IsWhiteSpace(t.Text[0]))
                return (new TextRunNode(" "), false);
            return (new TextRunNode(t.Text), false);
        }
        if (t.Kind != TokKind.Command)
            return (new TextRunNode(t.Text), false);

        switch (t.Text)
        {
            case "\\frac":
            case "\\dfrac":
            case "\\tfrac":
            {
                var num = ParseGroupOrAtom(tokens, ref pos);
                var den = ParseGroupOrAtom(tokens, ref pos);
                return (new FracNode(num, den), false);
            }
            case "\\sqrt":
            {
                MathNode? idx = null;
                if (pos < tokens.Count && tokens[pos] is { Kind: TokKind.Char, Text: "[" })
                {
                    pos++;
                    var idxNodes = new List<MathNode>();
                    while (pos < tokens.Count && !(tokens[pos] is { Kind: TokKind.Char, Text: "]" }))
                        idxNodes.Add(ParseAtomWithScripts(tokens, ref pos));
                    if (pos < tokens.Count) pos++;
                    idx = new RowNode(idxNodes);
                }
                var body = ParseGroupOrAtom(tokens, ref pos);
                return (new SqrtNode(body, idx), false);
            }
            case "\\left":
            {
                string ld = ReadDelimiter(tokens, ref pos);
                var inner = ParseSequence(tokens, ref pos, "\\right");
                string rd = "";
                if (pos < tokens.Count && tokens[pos].Text == "\\right")
                {
                    pos++;
                    rd = ReadDelimiter(tokens, ref pos);
                }
                return (new DelimNode(inner, ld, rd), false);
            }
            case "\\text":
            case "\\mathrm":
                return (new TextRunNode(ExtractRawTextArg(tokens, ref pos), forceRegular: true), false);
            case "\\mathbf":
                return (new TextRunNode(ExtractRawTextArg(tokens, ref pos), forceBold: true), false);
            case "\\vec":
                return (new AccentNode(ParseGroupOrAtom(tokens, ref pos), "vec"), false);
            case "\\hat":
                return (new AccentNode(ParseGroupOrAtom(tokens, ref pos), "hat"), false);
            case "\\bar":
            case "\\overline":
                return (new AccentNode(ParseGroupOrAtom(tokens, ref pos), "bar"), false);
            case "\\begin":
            {
                string env = ExtractRawTextArg(tokens, ref pos);
                var rows = new List<List<MathNode>>();
                var curRow = new List<MathNode>();
                while (pos < tokens.Count)
                {
                    if (tokens[pos].Kind == TokKind.Command && tokens[pos].Text == "\\end")
                    {
                        pos++;
                        _ = ExtractRawTextArg(tokens, ref pos);
                        break;
                    }
                    var cell = ParseSequence(tokens, ref pos, "\\end");
                    curRow.Add(cell);
                    if (pos < tokens.Count && tokens[pos].Kind == TokKind.Amp)
                    {
                        pos++;
                    }
                    else if (pos < tokens.Count && tokens[pos].Kind == TokKind.NewLine)
                    {
                        pos++;
                        rows.Add(curRow);
                        curRow = [];
                    }
                }
                if (curRow.Count > 0)
                    rows.Add(curRow);
                return (new MatrixNode(rows, env), false);
            }
            case "\\sum": return (new TextRunNode("∑", isOperator: true), true);
            case "\\prod": return (new TextRunNode("∏", isOperator: true), true);
            case "\\int": return (new TextRunNode("∫", isOperator: true), true);
            case "\\oint": return (new TextRunNode("∮", isOperator: true), true);
            case "\\lim": return (new TextRunNode("lim", forceRegular: true), true);
        }

        if (Symbols.TryGetValue(t.Text, out var sym))
            return (new TextRunNode(sym), false);

        return (new TextRunNode(t.Text.TrimStart('\\'), forceRegular: true), false);
    }

    private static string ReadDelimiter(List<Tok> tokens, ref int pos)
    {
        if (pos >= tokens.Count) return "";
        var t = tokens[pos++];
        if (t.Text is "." or "\\.") return "";
        if (t.Text is "\\{" or "{") return "{";
        if (t.Text is "\\}" or "}") return "}";
        return t.Text;
    }

    private static string ExtractRawTextArg(List<Tok> tokens, ref int pos)
    {
        if (pos >= tokens.Count) return "";
        if (tokens[pos].Kind != TokKind.LBrace)
            return tokens[pos++].Text;
        pos++;
        var sb = new StringBuilder();
        int depth = 1;
        while (pos < tokens.Count && depth > 0)
        {
            var tk = tokens[pos++];
            if (tk.Kind == TokKind.LBrace) depth++;
            else if (tk.Kind == TokKind.RBrace) depth--;
            else sb.Append(tk.Text);
        }
        return sb.ToString();
    }

    private static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        ["\\alpha"] = "α", ["\\beta"] = "β", ["\\gamma"] = "γ", ["\\delta"] = "δ",
        ["\\epsilon"] = "ε", ["\\varepsilon"] = "ε", ["\\zeta"] = "ζ", ["\\eta"] = "η",
        ["\\theta"] = "θ", ["\\iota"] = "ι", ["\\kappa"] = "κ", ["\\lambda"] = "λ",
        ["\\mu"] = "μ", ["\\nu"] = "ν", ["\\xi"] = "ξ", ["\\pi"] = "π",
        ["\\rho"] = "ρ", ["\\sigma"] = "σ", ["\\tau"] = "τ", ["\\upsilon"] = "υ",
        ["\\phi"] = "φ", ["\\varphi"] = "φ", ["\\chi"] = "χ", ["\\psi"] = "ψ",
        ["\\omega"] = "ω",
        ["\\Gamma"] = "Γ", ["\\Delta"] = "Δ", ["\\Theta"] = "Θ", ["\\Lambda"] = "Λ",
        ["\\Xi"] = "Ξ", ["\\Pi"] = "Π", ["\\Sigma"] = "Σ", ["\\Phi"] = "Φ",
        ["\\Psi"] = "Ψ", ["\\Omega"] = "Ω",
        ["\\pm"] = " ± ", ["\\mp"] = " ∓ ", ["\\times"] = " × ", ["\\div"] = " ÷ ",
        ["\\cdot"] = "·", ["\\le"] = " ≤ ", ["\\leq"] = " ≤ ", ["\\ge"] = " ≥ ",
        ["\\geq"] = " ≥ ", ["\\ne"] = " ≠ ", ["\\neq"] = " ≠ ", ["\\approx"] = " ≈ ",
        ["\\equiv"] = " ≡ ", ["\\sim"] = " ~ ", ["\\infty"] = "∞", ["\\to"] = " → ",
        ["\\rightarrow"] = " → ", ["\\leftarrow"] = " ← ", ["\\leftrightarrow"] = " ↔ ",
        ["\\Rightarrow"] = " ⇒ ", ["\\Leftarrow"] = " ⇐ ", ["\\Leftrightarrow"] = " ⇔ ",
        ["\\in"] = " ∈ ", ["\\notin"] = " ∉ ", ["\\subset"] = " ⊂ ", ["\\subseteq"] = " ⊆ ",
        ["\\cup"] = " ∪ ", ["\\cap"] = " ∩ ", ["\\emptyset"] = "∅", ["\\forall"] = "∀",
        ["\\exists"] = "∃", ["\\partial"] = "∂", ["\\nabla"] = "∇", ["\\angle"] = "∠",
        ["\\triangle"] = "△", ["\\perp"] = "⊥", ["\\parallel"] = "∥",
        ["\\degree"] = "°", ["\\circ"] = "°", ["\\ldots"] = "…", ["\\cdots"] = "⋯",
        ["\\dots"] = "…", ["\\sin"] = "sin", ["\\cos"] = "cos", ["\\tan"] = "tan",
        ["\\log"] = "log", ["\\ln"] = "ln", ["\\exp"] = "exp", ["\\max"] = "max",
        ["\\min"] = "min", ["\\,"] = " ", ["\\;"] = " ", ["\\!"] = "", ["\\quad"] = "  ",
    };
}
