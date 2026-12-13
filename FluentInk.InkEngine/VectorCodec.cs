using System.Numerics;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;

namespace FluentInk.InkEngine;

internal static class VectorCodec
{
    private const int Magic = 0x4B4E4946;

    private static int Coord(double value) => checked((int)Math.Round(value * 64));

    private static void WriteDelta(BinaryWriter w, int n) =>
        w.Write7BitEncodedInt((n << 1) ^ (n >> 31));

    private static int ReadDelta(BinaryReader r)
    {
        uint n = (uint)r.Read7BitEncodedInt();
        return (int)(n >> 1) ^ -(int)(n & 1);
    }

    private static void Matrix(BinaryWriter w, Matrix3x2 m)
    {
        w.Write(m.M11);
        w.Write(m.M12);
        w.Write(m.M21);
        w.Write(m.M22);
        w.Write(m.M31);
        w.Write(m.M32);
    }

    private static Matrix3x2 Matrix(BinaryReader r)
    {
        float Finite()
        {
            var f = r.ReadSingle();
            return float.IsFinite(f) ? f : throw new InvalidDataException("Ma trận không hợp lệ.");
        }
        return new(Finite(), Finite(), Finite(), Finite(), Finite(), Finite());
    }

    internal static void Write(Stream stream, IReadOnlyList<InkStroke> strokes,
        int layerCount = 0, IReadOnlyList<byte>? indices = null)
    {
        if (strokes.Count > 1_000_000)
            throw new InvalidDataException("Quá nhiều nét trong một sổ.");
        indices ??= (strokes as InkDocument.StrokeSnapshot)?.GetLayerIndices();
        InkLayers.ValidateIndices(indices, strokes.Count, layerCount);
        long total = 0;
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        w.Write(Magic);
        w.Write((ushort)(layerCount == 0 ? 1 : 2));
        w.Write7BitEncodedInt(strokes.Count);
        for (int i = 0; i < strokes.Count; i++)
        {
            if (layerCount != 0)
                w.Write(indices?[i] ?? (byte)0);
            var s = strokes[i];
            var a = s.DrawingAttributes;
            var c = a.Color;
            w.Write(c.A);
            w.Write(c.R);
            w.Write(c.G);
            w.Write(c.B);
            w.Write((float)a.Size.Width);
            w.Write((float)a.Size.Height);
            w.Write((byte)a.PenTip);
            w.Write(a.DrawAsHighlighter);
            w.Write(a.IgnorePressure);
            w.Write(a.FitToCurve);
            Matrix(w, a.PenTipTransform);
            Matrix(w, s.PointTransform);
            var points = s.GetInkPoints();
            if (points.Count is <= 0 or > 2_000_000 || (total += points.Count) > 16_000_000)
                throw new InvalidDataException("Số mẫu quá lớn.");
            bool extended = points.Any(p => p.TiltX != 0 || p.TiltY != 0 || p.Timestamp != 0);
            w.Write(extended);
            w.Write7BitEncodedInt(points.Count);
            int x = 0,
                y = 0;
            ulong time = 0;
            foreach (var p in points)
            {
                int nx = Coord(p.Position.X),
                    ny = Coord(p.Position.Y);
                WriteDelta(w, checked(nx - x));
                WriteDelta(w, checked(ny - y));
                x = nx;
                y = ny;
                w.Write((ushort)Math.Round(p.Pressure * 65535));
                if (extended)
                {
                    w.Write((short)Math.Round(p.TiltX * 100));
                    w.Write((short)Math.Round(p.TiltY * 100));
                    w.Write7BitEncodedInt64(unchecked((long)(p.Timestamp - time)));
                    time = p.Timestamp;
                }
            }
        }
    }

    internal static InkStroke[] Read(Stream stream, int expected, int layerCount,
        out byte[]? indices)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        if (r.ReadInt32() != Magic)
            throw new InvalidDataException("Header mực không hợp lệ.");
        int version = r.ReadUInt16();
        if (version is not (1 or 2) || (version == 2 && layerCount == 0)
            || r.Read7BitEncodedInt() != expected)
            throw new InvalidDataException("Header mực không hợp lệ.");
        indices = version == 2 ? new byte[expected] : null;
        var strokes = new InkStroke[expected];
        long total = 0;
        var builder = new InkStrokeBuilder();
        for (int i = 0; i < expected; i++)
        {
            if (indices != null && (indices[i] = r.ReadByte()) >= layerCount)
                throw new InvalidDataException("Chỉ số lớp mực không hợp lệ.");
            var color = Color.FromArgb(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
            float width = r.ReadSingle(),
                height = r.ReadSingle();
            byte tip = r.ReadByte();
            if (!(width > 0 && width <= 10000 && height > 0 && height <= 10000) || tip > 1)
                throw new InvalidDataException("Ngòi bút không hợp lệ.");
            var a = new InkDrawingAttributes
            {
                Color = color,
                Size = new Size(width, height),
                PenTip = (PenTipShape)tip,
                DrawAsHighlighter = r.ReadBoolean(),
                IgnorePressure = r.ReadBoolean(),
                FitToCurve = r.ReadBoolean(),
                PenTipTransform = Matrix(r),
            };
            var transform = Matrix(r);
            bool extended = r.ReadBoolean();
            int count = r.Read7BitEncodedInt();
            if (count is <= 0 or > 2_000_000 || (total += count) > 16_000_000)
                throw new InvalidDataException("Số mẫu quá lớn.");
            var points = new InkPoint[count];
            int x = 0,
                y = 0;
            ulong time = 0;
            for (int j = 0; j < count; j++)
            {
                x = checked(x + ReadDelta(r));
                y = checked(y + ReadDelta(r));
                var p = new Point(x / 64.0, y / 64.0);
                float pressure = r.ReadUInt16() / 65535f;
                if (extended)
                {
                    float tx = r.ReadInt16() / 100f,
                        ty = r.ReadInt16() / 100f;
                    time = unchecked(time + (ulong)r.Read7BitEncodedInt64());
                    points[j] = new InkPoint(p, pressure, tx, ty, time);
                }
                else
                    points[j] = new InkPoint(p, pressure);
            }
            builder.SetDefaultDrawingAttributes(a);
            strokes[i] = builder.CreateStrokeFromInkPoints(points, transform);
        }
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Dữ liệu thừa ở cuối trang.");
        return strokes;
    }
}
