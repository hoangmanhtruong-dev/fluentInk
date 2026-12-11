using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentInk.InkEngine;
using Windows.Foundation;
using Windows.UI.Input.Inking;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--real", var path])
{
    await VerifyRealFixtures(path);
    return;
}
if (args.Length != 1)
    throw new ArgumentException("Supply synthetic fixture JSON from make-fixtures.py");
var fixtures = JsonSerializer.Deserialize<Sample[]>(File.ReadAllText(args[0]))!;
var builder = new InkStrokeBuilder();
builder.SetDefaultDrawingAttributes(
    new InkDrawingAttributes { FitToCurve = false, Size = new Size(2, 2) }
);

foreach (var sample in fixtures)
{
    var strokes = sample
        .Paths.Select(path =>
            builder.CreateStrokeFromInkPoints(
                path.Select(point => new InkPoint(new Point(point[0], point[1]), .5f)).ToArray(),
                Matrix3x2.CreateTranslation(-120, 780)
            )
        )
        .ToArray();
    var language = Enum.Parse<HandwritingLanguage>(sample.Language);
    var timer = Stopwatch.StartNew();
    var received = await HandwritingRecognizer.RecognizeAsync(strokes, language);
    var normalized = received.ReplaceLineEndings("\n");
    int edits = EditDistance(sample.Expected.ToUpperInvariant(), normalized.ToUpperInvariant());
    Console.WriteLine(
        $"{sample.Language} {timer.ElapsedMilliseconds} ms [{edits} edits, limit {sample.MaxEdits}]  "
            + $"{sample.Expected.Replace("\n", " | ")} => {normalized.Replace("\n", " | ")}"
    );
    if (
        edits > sample.MaxEdits
        || normalized.Count(c => c == '\n') != sample.Expected.Count(c => c == '\n')
    )
        Environment.ExitCode = 1;
}

foreach (
    var (language, phrases) in new[]
    {
        (HandwritingLanguage.Vietnamese, new[] { "Tiếng Việt", "cà phê", "Bản nháp" }),
        (HandwritingLanguage.English, new[] { "hello", "ink note", "hello" }),
    }
)
{
    // Two groups share a baseline but their horizontal gap is much wider than a space.
    var locations = new[]
    {
        new Vector2(-1700, 820),
        new Vector2(700, 820),
        new Vector2(720, 2520),
    };
    var groups = phrases
        .Select(
            (phrase, i) =>
                fixtures
                    .Single(f => f.Expected == phrase)
                    .Paths.Select(path =>
                        builder.CreateStrokeFromInkPoints(
                            path.Select(point => new InkPoint(new Point(point[0], point[1]), .5f))
                                .ToArray(),
                            Matrix3x2.CreateTranslation(locations[i])
                        )
                    )
                    .ToArray()
        )
        .ToArray();
    using var index = new HandwritingSearchIndex.Builder(language);
    var entries = await index.IndexAsync(
        groups.SelectMany(group => group).ToArray(),
        CancellationToken.None
    );
    for (int i = 0; i < locations.Length; i++)
    {
        var originalLeft = groups[i].Min(stroke => stroke.BoundingRect.Left);
        var originalTop = groups[i].Min(stroke => stroke.BoundingRect.Top);
        var query = HandwritingSearchIndex.Normalize(
            phrases[i].ToUpperInvariant().Normalize(NormalizationForm.FormD)
        );
        Check(
            entries.Any(entry =>
                Math.Abs(entry.Bounds.Left - originalLeft) < .01
                && Math.Abs(entry.Bounds.Top - originalTop) < .01
                && HandwritingSearchIndex.Matches(entry, query)
            ),
            $"{language} matches {phrases[i]} at {locations[i]}"
        );
    }
    Check(entries.Length == phrases.Length, $"{language} keeps distant groups separate");
    Check(
        !entries.Any(entry => HandwritingSearchIndex.Matches(entry, "absent")),
        $"{language} rejects absent term"
    );
    if (language == HandwritingLanguage.Vietnamese)
        Check(
            !entries.Any(entry => HandwritingSearchIndex.Matches(entry, "tieng viet")),
            "Vietnamese matching preserves accents"
        );
}

var vietnameseQuery = new HandwritingSearchIndex.Query("Thái Bình", HandwritingLanguage.Vietnamese);
Check(
    vietnameseQuery.Match(new("Thái Bình", Rect.Empty)) == HandwritingSearchMatch.Exact
        && vietnameseQuery.Match(new("Thai, Binh", Rect.Empty))
            == HandwritingSearchMatch.PossibleDiacritics
        && vietnameseQuery.Match(new("Thai Binhduong", Rect.Empty)) == HandwritingSearchMatch.None,
    "Vietnamese marks full-token accent fallback and ranks exact separately"
);
var englishQuery = new HandwritingSearchIndex.Query("pug mill", HandwritingLanguage.English);
Check(
    englishQuery.Match(new("the pug-mill", Rect.Empty)) == HandwritingSearchMatch.Exact
        && englishQuery.Match(new("the pig-mill", Rect.Empty)) == HandwritingSearchMatch.None,
    "English matches punctuation differences without guessing letters"
);

static void Check(bool passed, string name)
{
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}");
    if (!passed)
        Environment.ExitCode = 1;
}

static int EditDistance(string expected, string actual)
{
    var previous = Enumerable.Range(0, actual.Length + 1).ToArray();
    var current = new int[previous.Length];
    for (int row = 0; row < expected.Length; row++)
    {
        current[0] = row + 1;
        for (int col = 0; col < actual.Length; col++)
            current[col + 1] = Math.Min(
                previous[col] + (expected[row] == actual[col] ? 0 : 1),
                1 + Math.Min(previous[col + 1], current[col])
            );
        (previous, current) = (current, previous);
    }
    return previous[^1];
}

static async Task VerifyRealFixtures(string path)
{
    var cases = JsonSerializer.Deserialize<RealSample[]>(File.ReadAllText(path))!;
    var pen = new InkStrokeBuilder();
    pen.SetDefaultDrawingAttributes(new() { FitToCurve = false, Size = new(2, 2) });

    foreach (var language in Enum.GetValues<HandwritingLanguage>())
    {
        using var index = new HandwritingSearchIndex.Builder(language);
        int exact = 0,
            possible = 0,
            total = 0;
        foreach (var sample in cases.Where(sample => sample.Language == language.ToString()))
        {
            var ink = sample
                .Paths.Select(stroke =>
                    pen.CreateStrokeFromInkPoints(
                        stroke
                            .Select(point => new InkPoint(new Point(point[0], point[1]), .5f))
                            .ToArray(),
                        Matrix3x2.Identity
                    )
                )
                .ToArray();
            var entries = await index.IndexAsync(ink, CancellationToken.None);
            var terms = Regex
                .Matches(sample.Expected.Normalize(), @"\p{L}{3,}")
                .Select(match => match.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            Console.WriteLine(
                $"{sample.Source} → {string.Join(" | ", entries.Select(entry => entry.Text))}"
            );
            foreach (var term in terms)
            {
                total++;
                var query = new HandwritingSearchIndex.Query(term, language);
                var matches = entries.Select(query.Match).ToArray();
                if (matches.Contains(HandwritingSearchMatch.Exact))
                    exact++;
                else if (matches.Contains(HandwritingSearchMatch.PossibleDiacritics))
                {
                    possible++;
                    Console.WriteLine($"  Có thể sai dấu: {term}");
                }
                else
                    Console.WriteLine($"  Bỏ sót: {term}");
            }
        }
        Console.WriteLine(
            $"{language}: {exact}/{total} khớp, thêm {possible} gợi ý, còn thiếu {total - exact - possible}"
        );
    }
}

record Sample(string Language, string Expected, double[][][] Paths, int MaxEdits);

record RealSample(string Language, string Expected, double[][][] Paths, string Source);
