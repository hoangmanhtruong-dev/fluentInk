using System.Globalization;
using System.Text;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

public sealed record HandwritingSearchEntry(string Text, Rect Bounds);

public enum HandwritingSearchMatch
{
    None,
    Exact,
    PossibleDiacritics,
}

/// <summary>A transcript with document-space ink bounds for each recognized line or separated group.</summary>
public sealed class HandwritingSearchIndex
{
    public sealed class Builder(HandwritingLanguage language) : IDisposable
    {
        private VietnameseHandwritingModel? _vietnamese;

        public Task<HandwritingSearchEntry[]> IndexAsync(
            IReadOnlyList<InkStroke> strokes,
            CancellationToken cancellationToken
        ) =>
            Task.Run(
                async () =>
                {
                    var entries = new List<HandwritingSearchEntry>();
                    foreach (var group in TextGroups(strokes, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var bounds = HandwritingRecognizer.Bounds(group);
                        string text;
                        if (language == HandwritingLanguage.Vietnamese)
                        {
                            _vietnamese ??= new(HandwritingRecognizer.VietnameseModelDirectory);
                            text = _vietnamese.Recognize(
                                HandwritingRaster.Render(group, bounds, cancellationToken),
                                cancellationToken
                            );
                        }
                        else
                        {
                            text = await HandwritingRecognizer.RecognizeAsync(
                                group,
                                language,
                                splitLines: false,
                                cancellationToken
                            );
                        }
                        if (!string.IsNullOrWhiteSpace(text))
                            entries.Add(new(Normalize(text), bounds));
                    }
                    return entries.ToArray();
                },
                cancellationToken
            );

        public void Dispose() => _vietnamese?.Dispose();
    }

    public static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize(NormalizationForm.FormC);

    public static bool Matches(HandwritingSearchEntry entry, string normalizedQuery) =>
        entry.Text.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase);

    public sealed class Query
    {
        private readonly string _text;
        private readonly string _words;
        private readonly string _folded;

        public Query(string text, HandwritingLanguage language)
        {
            _text = Normalize(text);
            _words = Words(_text);
            _folded =
                language == HandwritingLanguage.Vietnamese && _words.Count(char.IsLetter) >= 3
                    ? FoldDiacritics(_words)
                    : "";
        }

        public HandwritingSearchMatch Match(HandwritingSearchEntry entry)
        {
            if (_text.Length == 0)
                return HandwritingSearchMatch.None;
            if (Matches(entry, _text))
                return HandwritingSearchMatch.Exact;
            if (_words.Length == 0)
                return HandwritingSearchMatch.None;

            var words = Words(entry.Text);
            if (ContainsWords(words, _words))
                return HandwritingSearchMatch.Exact;
            // Word boundaries and a minimum term size prevent one-letter fuzzy matches.
            if (_folded.Length > 0 && ContainsWords(FoldDiacritics(words), _folded))
                return HandwritingSearchMatch.PossibleDiacritics;
            return HandwritingSearchMatch.None;
        }

        private static bool ContainsWords(string line, string term) =>
            (" " + line + " ").Contains(" " + term + " ", StringComparison.OrdinalIgnoreCase);

        private static string Words(string value) =>
            Normalize(string.Concat(value.Select(c => char.IsLetterOrDigit(c) ? c : ' ')));

        private static string FoldDiacritics(string value)
        {
            var result = new StringBuilder(value.Length);
            foreach (char c in value.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                    continue;
                result.Append(
                    c switch
                    {
                        'đ' => 'd',
                        'Đ' => 'D',
                        _ => c,
                    }
                );
            }
            return result.ToString();
        }
    }

    private static IEnumerable<InkStroke[]> TextGroups(
        IReadOnlyList<InkStroke> strokes,
        CancellationToken cancellationToken
    )
    {
        var samples = strokes
            .Select((stroke, ordinal) => new StrokeSample(stroke, stroke.BoundingRect, ordinal))
            .Where(sample => !sample.Bounds.IsEmpty)
            .OrderBy(sample => sample.Bounds.Top)
            .ToArray();
        if (samples.Length == 0)
            yield break;

        double typicalHeight = TypicalHeight(samples);
        int first = 0;
        while (first < samples.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int last = first + 1;
            double bottom = samples[first].Bounds.Bottom;
            // An empty horizontal strip separates rows. Stroke centers alone can turn
            // dots, accents and the tails of cursive letters into phantom rows.
            while (
                last < samples.Length
                && samples[last].Bounds.Top <= bottom + Math.Max(5, typicalHeight * .55)
            )
            {
                bottom = Math.Max(bottom, samples[last].Bounds.Bottom);
                last++;
            }
            var band = samples[first..last];
            foreach (var row in SplitWrappedRows(band, TypicalHeight(band)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var group = new List<StrokeSample>();
                double right = double.NegativeInfinity;
                var gap = Math.Max(22, TypicalHeight(row) * 3.5);
                foreach (var sample in row.OrderBy(sample => sample.Bounds.Left))
                {
                    if (
                        group.Count > 0
                        && (sample.Bounds.Left > right + gap || group.Count == 4000)
                    )
                    {
                        yield return group.OrderBy(s => s.Ordinal).Select(s => s.Stroke).ToArray();
                        group.Clear();
                    }
                    group.Add(sample);
                    right = Math.Max(right, sample.Bounds.Right);
                }
                if (group.Count > 0)
                    yield return group.OrderBy(s => s.Ordinal).Select(s => s.Stroke).ToArray();
            }
            first = last;
        }
    }

    private sealed record StrokeSample(InkStroke Stroke, Rect Bounds, int Ordinal)
    {
        public double CenterY => Bounds.Top + Bounds.Height / 2;
    }

    private static double TypicalHeight(IEnumerable<StrokeSample> samples)
    {
        var heights = samples.Select(sample => sample.Bounds.Height).Order().ToArray();
        return heights.Length == 0 ? 5 : Math.Max(5, heights[(heights.Length - 1) * 3 / 4]);
    }

    private static IEnumerable<List<StrokeSample>> SplitWrappedRows(
        StrokeSample[] band,
        double height
    )
    {
        // When descenders and ascenders overlap, a substantial return to the left
        // at a lower baseline separates adjacent lines in the original pen order.
        double left = band.Min(s => s.Bounds.Left);
        double width = band.Max(s => s.Bounds.Right) - left;
        var row = new List<StrokeSample>();
        double right = left,
            center = 0;
        int bodies = 0;
        foreach (var sample in band.OrderBy(s => s.Ordinal))
        {
            if (sample.Bounds.Height >= height * .5)
            {
                if (
                    bodies >= 2
                    && sample.Bounds.Left <= left + width * .45
                    && right - sample.Bounds.Right >= Math.Max(width * .22, height * 3)
                    && sample.CenterY - center >= Math.Max(12, height * .65)
                )
                {
                    int end = row.Count;
                    // A short opening stroke may precede the first full-height stroke of a line.
                    while (end > 0)
                    {
                        var opening = row[end - 1];
                        if (
                            opening.CenterY <= center + height * .4
                            || Math.Abs(opening.CenterY - sample.CenterY) > height * .75
                            || opening.Bounds.Right < sample.Bounds.Left - height
                            || opening.Bounds.Left > sample.Bounds.Right + height
                        )
                            break;
                        end--;
                    }
                    var next = row.GetRange(end, row.Count - end);
                    row.RemoveRange(end, row.Count - end);
                    yield return row;
                    row = next;
                    right = left;
                    center = 0;
                    bodies = 0;
                }
                right = Math.Max(right, sample.Bounds.Right);
                center += (sample.CenterY - center) / ++bodies;
            }
            row.Add(sample);
        }
        if (row.Count > 0)
            yield return row;
    }
}
