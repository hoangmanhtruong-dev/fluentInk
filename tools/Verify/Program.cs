using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;

static void Check(bool condition, string name)
{
    if (!condition)
        throw new Exception(name);
    Console.WriteLine("OK  " + name);
}

var ruler = new RulerGuide(new Vector2(200, 150), Math.PI / 3, 120, 19);
var edge = ruler.Snap(new Vector2(230, 130), -1);
Check(
    Math.Abs(ruler.ToLocal(edge).Y + 19) < .001 && ruler.FindEdge(edge, 10) == -1,
    "rotated ruler projects onto exact locked edge"
);
var endOfRuler = ruler.Snap(new Vector2(1000, 1000), 1);
Check(
    Math.Abs(ruler.ToLocal(endOfRuler).X - 120) < .001
        && Math.Abs(ruler.ToLocal(endOfRuler).Y - 19) < .001,
    "ruler clips projection at its endpoint"
);

var eraserBuilder = new InkStrokeBuilder();
eraserBuilder.SetDefaultDrawingAttributes(
    new InkDrawingAttributes
    {
        Color = Colors.Crimson,
        Size = new Size(2, 2),
        FitToCurve = false,
    }
);
var originalLine = eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(0, 0), .2f, 12, 8, 100), new(new Point(140, 0), .8f, 24, 14, 500)],
    Matrix3x2.CreateTranslation(-35, 70)
);
var nearbyLine = eraserBuilder.CreateStrokeFromInkPoints(
    [new(new Point(-30, 95), .5f), new(new Point(95, 95), .5f)],
    Matrix3x2.Identity
);
var eraserDocument = new InkDocument();
eraserDocument.Load([originalLine, nearbyLine]);

// A single drag enters ink twice. Its fast crossing spans a sparse two-packet stroke.
eraserDocument.Erase(new Point(0, 55), new Point(0, 83), 4, segments: true);
eraserDocument.Erase(new Point(60, 55), new Point(60, 83), 4, segments: true);
eraserDocument.FinishErase();
var remnants = eraserDocument.All.Take(3).ToArray();
Check(
    eraserDocument.Count == 4
        && eraserDocument.All.Last().Value == nearbyLine
        && remnants.All(r => r.PaintOrder == remnants[0].PaintOrder),
    "one drag preserves three fragments and their original stacking order"
);
Check(
    remnants.All(r => r.Value.PointTransform == originalLine.PointTransform)
        && remnants
            .SelectMany(r => r.Value.GetInkPoints())
            .Any(p =>
                p.Pressure is > .21f and < .79f
                && p.Timestamp is > 100 and < 500
                && p.TiltX is > 12 and < 24
            ),
    "fragment boundaries interpolate transformed pressure, tilt and time"
);
Check(
    remnants.All(r =>
        !(r.Envelope.MinX < 0 && r.Envelope.MaxX > 0)
        && !(r.Envelope.MinX < 60 && r.Envelope.MaxX > 60)
    ),
    "fast sweeps leave both gaps open"
);
eraserDocument.Undo();
Check(
    eraserDocument.Count == 2
        && eraserDocument.All.First().Value == originalLine
        && !eraserDocument.CanUndo,
    "one undo restores original stroke from both cuts"
);
eraserDocument.Erase(new Point(30, -80), new Point(60, -80), 3, segments: true);
eraserDocument.FinishErase();
Check(eraserDocument.CanRedo, "an empty erase gesture preserves redo");
eraserDocument.Redo();
Check(eraserDocument.All.Take(3).SequenceEqual(remnants), "one redo restores the same fragments");
eraserDocument.Undo();
eraserDocument.Erase(new Point(1, 62), new Point(1, 98), 5);
eraserDocument.FinishErase();
Check(eraserDocument.Count == 0, "whole-stroke drag removes both strokes");
eraserDocument.Undo();
Check(eraserDocument.Count == 2, "whole-stroke drag undoes as one operation");
eraserDocument.Redo();
Check(eraserDocument.Count == 0, "whole-stroke drag redoes as one operation");
Check(ShapeSnap.Fit([new(0, 0), new(20, 1), new(42, 0)])?.Length == 2, "straight line");
Check(
    ShapeSnap.Fit([new(0, 0), new(80, 0), new(80, 40), new(0, 40), new(0, 0)])?.Length == 5,
    "rectangle"
);
Check(
    ShapeSnap.Fit([new(0, 0), new(80, 0), new(61, -10), new(80, 0), new(61, 10)])?.Length == 5,
    "arrow"
);
Check(
    ShapeSnap
        .Fit(
            Enumerable
                .Range(0, 65)
                .Select(i => new Point(
                    40 * Math.Cos(Math.Tau * i / 64),
                    40 * Math.Sin(Math.Tau * i / 64)
                ))
                .ToArray()
        )
        ?.Length == 65,
    "circle"
);
Check(ShapeSnap.Fit([new(1, 1), new(1, 1)]) == null, "stationary tap");

var doc = new InkDocument();
var builder = new InkStrokeBuilder();
builder.SetDefaultDrawingAttributes(
    new()
    {
        Size = new Size(3, 1),
        Color = Colors.RoyalBlue,
        PenTipTransform = Matrix3x2.CreateRotation(-.6f),
    }
);
var random = new Random(104);
var strokes = new List<InkStroke>();

// Ten A4-height bands, 20 lines × 8 cursive fragments per line, 48 samples per fragment.
for (int page = 0; page < 10; page++)
for (int line = 0; line < 20; line++)
for (int word = 0; word < 8; word++)
{
    double phase = random.NextDouble() * Math.Tau;
    var points = Enumerable
        .Range(0, 48)
        .Select(i => new InkPoint(
            new Point(
                16 + word * 90 + i * 1.5,
                (page * 1123) + 40 + line * 50 + Math.Sin(phase + i * .42) * 5 + random.NextDouble()
            ),
            (float)(.45 + .28 * Math.Sin(phase + i * .24) + random.NextDouble() * .12)
        ))
        .ToArray();
    strokes.Add(builder.CreateStrokeFromInkPoints(points, Matrix3x2.Identity));
}
doc.Add(strokes);
var original = doc.All.First();
var position = original.Value.BoundingRect;
doc.Replace([original], s =>
{
    s.PointTransform *= Matrix3x2.CreateTranslation(-127, 33);
    return s;
});
doc.Undo();
Check(Math.Abs(doc.All.First().Value.BoundingRect.X - position.X) < .02, "undo transform");
doc.Redo();
Check(Math.Abs(doc.All.First().Value.BoundingRect.X - position.X + 127) < .02, "redo transform");
var view = new NotebookView("Dots", false, 1.5, 23, -45);
var path = Path.Combine(Path.GetTempPath(), "fluentink-fixture-" + Guid.NewGuid() + ".fink");
try
{
    await FinkFile.SaveAsync(path, view, doc.All.Select(i => i.Value));
    long bytes = new FileInfo(path).Length;
    Console.WriteLine($"10 A4 bands, {doc.Count} strokes, 76,800 points, {bytes:N0} bytes");
    Check(bytes < 500_000, "compressed fixture <500 KB");
    var reopened = await FinkFile.ReadAsync(path);
    Check(reopened.View == view && reopened.Strokes.Count == 1600, "view/order/count round trip");
    var first = reopened.Strokes[0];
    Check(
        Math.Abs(first.BoundingRect.X - doc.All.First().Value.BoundingRect.X) < 1,
        "world geometry"
    );
    Check(
        first.DrawingAttributes.Color == Colors.RoyalBlue
            && Math.Abs(first.DrawingAttributes.PenTipTransform.M12 + .565) < .02,
        "fountain nib"
    );
    Check(
        Math.Abs(first.GetInkPoints()[9].Pressure - strokes[0].GetInkPoints()[9].Pressure) < .02,
        "pressure"
    );
    await FinkFile.SaveAsync(path, view, []);
    Check(
        (await FinkFile.ReadAsync(path)).Strokes.Count == 0,
        "atomic replacement with blank notebook"
    );
    var invalid = builder.CreateStrokeFromInkPoints(
        [new InkPoint(new Point(50_000_000, 0), .5f)],
        Matrix3x2.Identity
    );
    try
    {
        await FinkFile.SaveAsync(path, view, [invalid]);
        throw new Exception("Expected coordinate overflow");
    }
    catch (OverflowException)
    {
        Check(
            (await FinkFile.ReadAsync(path)).Strokes.Count == 0,
            "failed save preserves previous file"
        );
    }
}
finally
{
    File.Delete(path);
}
