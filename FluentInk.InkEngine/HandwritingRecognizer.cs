using System.Numerics;
using System.Text;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public enum HandwritingLanguage
{
    Vietnamese,
    English,
}

public static class HandwritingRecognizer
{
    public static string VietnameseModelDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentInk",
            "Models",
            "vi"
        );

    public static Task<string> RecognizeAsync(
        IReadOnlyList<InkStroke> strokes,
        HandwritingLanguage language,
        CancellationToken cancellationToken = default
    ) => RecognizeAsync(strokes, language, true, cancellationToken);

    internal static Task<string> RecognizeAsync(
        IReadOnlyList<InkStroke> strokes,
        HandwritingLanguage language,
        bool splitLines,
        CancellationToken cancellationToken
    ) =>
        Task.Run(
            async () =>
            {
                if (strokes.Count == 0)
                    return "";
                if (strokes.Count > 4000)
                    throw new InvalidOperationException(
                        "Hãy khoanh một đoạn chữ ngắn hơn để nhận dạng."
                    );

                var lines = splitLines ? GroupLines(strokes) : [strokes.ToArray()];
                if (lines.Count > 24)
                    throw new InvalidOperationException(
                        "Hãy khoanh tối đa 24 dòng mỗi lượt nhận dạng."
                    );
                var text = new List<string>();
                switch (language)
                {
                    case HandwritingLanguage.English:
                        var recognizers = new InkRecognizerContainer();
                        var english = recognizers
                            .GetRecognizers()
                            .Where(r =>
                                r.Name.StartsWith(
                                    "Microsoft English (",
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                            .OrderByDescending(r =>
                                r.Name.Contains("(US)", StringComparison.OrdinalIgnoreCase)
                            )
                            .FirstOrDefault()
                            ?? throw new InvalidOperationException(
                                "Windows chưa có bộ nhận dạng chữ viết tay tiếng Anh. Cài Handwriting cho English trong Cài đặt → Time & language → Language & region."
                            );
                        recognizers.SetDefaultRecognizer(english);
                        var ink = new InkStrokeContainer();
                        var bounds = Bounds(strokes);
                        var offset = Matrix3x2.CreateTranslation(
                            (float)-bounds.X,
                            (float)-bounds.Y
                        );
                        foreach (var stroke in strokes)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var copy = stroke.Clone();
                            copy.PointTransform *= offset;
                            ink.AddStroke(copy);
                        }
                        var results = await recognizers
                            .RecognizeAsync(ink, InkRecognitionTarget.All)
                            .AsTask(cancellationToken);
                        var centers = lines
                            .Select(line =>
                            {
                                var b = Bounds(line);
                                return b.Y + b.Height / 2 - bounds.Y;
                            })
                            .ToArray();
                        int LineOf(Rect word) =>
                            Enumerable
                                .Range(0, centers.Length)
                                .MinBy(i => Math.Abs(centers[i] - word.Y - word.Height / 2));
                        foreach (
                            var line in results
                                .GroupBy(r => LineOf(r.BoundingRect))
                                .OrderBy(g => g.Key)
                        )
                            text.Add(
                                string.Join(
                                    " ",
                                    line.OrderBy(r => r.BoundingRect.X)
                                        .Select(r => r.GetTextCandidates().FirstOrDefault())
                                        .Where(word => !string.IsNullOrWhiteSpace(word))
                                )
                            );
                        break;
                    case HandwritingLanguage.Vietnamese:
                        using (var model = new VietnameseHandwritingModel(VietnameseModelDirectory))
                            foreach (var line in lines)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                text.Add(
                                    model.Recognize(
                                        HandwritingRaster.Render(
                                            line,
                                            Bounds(line),
                                            cancellationToken
                                        ),
                                        cancellationToken
                                    )
                                );
                            }
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(language));
                }

                return string.Join(
                        Environment.NewLine,
                        text.Where(line => !string.IsNullOrWhiteSpace(line))
                    )
                    .Normalize(NormalizationForm.FormC);
            },
            cancellationToken
        );

    private sealed record Sample(InkStroke Stroke, Rect Bounds)
    {
        public double CenterY => Bounds.Y + Bounds.Height / 2;
    }

    private sealed class Line
    {
        public List<Sample> Samples { get; } = [];
        public double CenterY { get; private set; }
        private int _bodyCount;

        public void AddBody(Sample sample)
        {
            Samples.Add(sample);
            CenterY += (sample.CenterY - CenterY) / ++_bodyCount;
        }
    }

    internal static List<InkStroke[]> GroupLines(IReadOnlyList<InkStroke> strokes)
    {
        var samples = strokes.Select(s => new Sample(s, s.BoundingRect)).ToArray();
        var heights = samples.Select(s => s.Bounds.Height).Order().ToArray();
        double bodyHeight = Math.Max(
            2,
            Math.Max(heights[(heights.Length - 1) * 9 / 10], heights[^1] * .55)
        );
        var lines = new List<Line>();
        // Start with the letter bodies. Dots and tone marks are assigned to the nearest body later.
        foreach (
            var sample in samples
                .Where(s => s.Bounds.Height >= .5 * bodyHeight)
                .OrderBy(s => s.CenterY)
        )
        {
            var line = lines.MinBy(l => Math.Abs(sample.CenterY - l.CenterY));
            if (line == null || Math.Abs(sample.CenterY - line.CenterY) > .7 * bodyHeight)
            {
                line = new Line();
                lines.Add(line);
            }
            line.AddBody(sample);
        }
        if (lines.Count == 0)
            return [strokes.ToArray()];

        foreach (var mark in samples.Where(s => s.Bounds.Height < .5 * bodyHeight))
        {
            var line = lines.MinBy(l =>
            {
                double horizontal = l.Samples.Min(s =>
                    Math.Max(
                        0,
                        Math.Max(
                            s.Bounds.Left - mark.Bounds.Right,
                            mark.Bounds.Left - s.Bounds.Right
                        )
                    )
                );
                return Math.Abs(mark.CenterY - l.CenterY) + Math.Min(horizontal, bodyHeight) * .4;
            })!;
            line.Samples.Add(mark);
        }

        // Keep original packet order within a line, including marks written after the letters.
        var lookup = new Dictionary<InkStroke, int>();
        for (int i = 0; i < strokes.Count; i++)
            lookup.TryAdd(strokes[i], i);
        return lines
            .OrderBy(l => l.CenterY)
            .Select(l => l.Samples.Select(s => s.Stroke).OrderBy(s => lookup[s]).ToArray())
            .ToList();
    }

    internal static Rect Bounds(IEnumerable<InkStroke> strokes)
    {
        Rect result = Rect.Empty;
        foreach (var stroke in strokes)
            result.Union(stroke.BoundingRect);
        return result;
    }
}
