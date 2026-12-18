using System.Text.Json.Serialization;

namespace FluentInk.InkEngine;

public sealed record InkLayer(
    string Name,
    bool Visible,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Locked = false
);
public sealed record InkLayerState(IReadOnlyList<InkLayer> Layers, byte? Active);

public sealed class InkLayers
{
    public const int Limit = 32;
    public const int MaxNameLength = 60;
    private static readonly InkLayer Default = new("Mực", true, false);
    private readonly List<InkLayer> _layers = [Default];
    public IReadOnlyList<InkLayer> Items { get; }
    public byte? Active { get; private set; } = 0;
    public int VisibilityRevision { get; private set; }
    public bool AllVisible { get; private set; } = true;

    public InkLayers(InkLayerState? state = null)
    {
        Items = _layers.AsReadOnly();
        if (state == null)
            return;
        Validate(state);
        _layers.Clear();
        _layers.AddRange(state.Layers);
        Active = state.Active;
        AllVisible = _layers.All(layer => layer.Visible);
    }

    public bool IsVisible(byte index) => _layers[index].Visible;

    public bool IsLocked(byte index) => _layers[index].Locked;

    public bool CanWrite(byte index) => _layers[index].Visible && !_layers[index].Locked;

    public InkLayerState? Capture() =>
        _layers.Count == 1 && _layers[0] == Default ? null : new(_layers.ToArray(), Active);

    public void Create(string name)
    {
        if (_layers.Count >= Limit)
            throw new InvalidOperationException("Tài liệu đã đạt giới hạn lớp mực.");
        _layers.Add(new(Normalize(name), true, false));
        Active = (byte)(_layers.Count - 1);
    }

    public bool Rename(byte index, string name)
    {
        name = Normalize(name);
        if (_layers[index].Name == name)
            return false;
        _layers[index] = _layers[index] with { Name = name };
        return true;
    }

    public bool Activate(byte index)
    {
        if (!CanWrite(index) || Active == index)
            return false;
        Active = index;
        return true;
    }

    public void Toggle(byte index)
    {
        _layers[index] = _layers[index] with { Visible = !IsVisible(index) };
        AllVisible = _layers.All(layer => layer.Visible);
        EnsureValidActive();
        VisibilityRevision++;
    }

    public void ToggleLock(byte index)
    {
        _layers[index] = _layers[index] with { Locked = !IsLocked(index) };
        EnsureValidActive();
    }

    public byte[] Move(byte from, byte to)
    {
        if (from >= _layers.Count || to >= _layers.Count)
            throw new ArgumentOutOfRangeException(nameof(from));
        int count = _layers.Count;
        var map = new byte[count];
        for (int i = 0; i < count; i++)
            map[i] = (byte)i;
        if (from == to)
            return map;

        var moved = _layers[from];
        _layers.RemoveAt(from);
        _layers.Insert(to, moved);

        for (int i = 0; i < count; i++)
        {
            if (i == from)
                map[i] = to;
            else if (from < to && i > from && i <= to)
                map[i] = (byte)(i - 1);
            else if (to < from && i >= to && i < from)
                map[i] = (byte)(i + 1);
        }
        if (Active is { } active)
            Active = map[active];
        VisibilityRevision++;
        return map;
    }

    public byte[] Delete(byte index)
    {
        if (_layers.Count <= 1)
            throw new InvalidOperationException("Không thể xóa lớp mực cuối cùng.");
        if (index >= _layers.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        int count = _layers.Count;
        var map = new byte[count];
        for (int i = 0; i < count; i++)
            map[i] = i == index ? byte.MaxValue : (byte)(i > index ? i - 1 : i);
        _layers.RemoveAt(index);
        AllVisible = _layers.All(layer => layer.Visible);
        Active = Active is { } active && map[active] != byte.MaxValue ? map[active] : null;
        EnsureValidActive();
        VisibilityRevision++;
        return map;
    }

    public byte[] MergeDown(byte index)
    {
        if (index == 0 || index >= _layers.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        int count = _layers.Count;
        var map = new byte[count];
        for (int i = 0; i < count; i++)
            map[i] = i == index ? (byte)(index - 1) : (byte)(i > index ? i - 1 : i);
        var upper = _layers[index];
        var lower = _layers[index - 1];
        _layers[index - 1] = lower with
        {
            Visible = lower.Visible || upper.Visible,
            Locked = lower.Locked && upper.Locked,
        };
        _layers.RemoveAt(index);
        AllVisible = _layers.All(layer => layer.Visible);
        if (Active is { } active)
            Active = map[active];
        EnsureValidActive();
        VisibilityRevision++;
        return map;
    }

    private void EnsureValidActive()
    {
        if (Active is not { } active || !CanWrite(active))
        {
            int next = _layers.FindIndex(layer => layer.Visible && !layer.Locked);
            Active = next < 0 ? null : (byte)next;
        }
    }

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && !name.Any(char.IsControl);

    private static string Normalize(string name)
    {
        name = name.Trim();
        return ValidName(name) ? name : throw new ArgumentException("Tên lớp cần có từ 1 đến 60 ký tự.");
    }

    internal static void Validate(InkLayerState state)
    {
        if (state.Layers is not { Count: >= 1 and <= Limit }
            || state.Layers.Any(layer => !ValidName(layer?.Name))
            || (state.Active is { } active
                ? active >= state.Layers.Count || !state.Layers[active].Visible || state.Layers[active].Locked
                : state.Layers.Any(layer => layer.Visible && !layer.Locked)))
            throw new InvalidDataException("Dữ liệu lớp mực không hợp lệ.");
    }

    internal static void ValidateIndices(IReadOnlyList<byte>? indices, int count, int layerCount)
    {
        if (indices != null && (indices.Count != count || indices.Any(value => value >= layerCount)))
            throw new InvalidDataException("Chỉ số lớp mực không hợp lệ.");
    }
}
