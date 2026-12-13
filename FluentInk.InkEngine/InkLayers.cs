namespace FluentInk.InkEngine;

public sealed record InkLayer(string Name, bool Visible);
public sealed record InkLayerState(IReadOnlyList<InkLayer> Layers, byte? Active);

public sealed class InkLayers
{
    public const int Limit = 32;
    public const int MaxNameLength = 60;
    private static readonly InkLayer Default = new("Mực", true);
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

    public InkLayerState? Capture() =>
        _layers.Count == 1 && _layers[0] == Default ? null : new(_layers.ToArray(), Active);

    public void Create(string name)
    {
        if (_layers.Count >= Limit)
            throw new InvalidOperationException("Tài liệu đã đạt giới hạn lớp mực.");
        _layers.Add(new(Normalize(name), true));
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
        if (!IsVisible(index) || Active == index)
            return false;
        Active = index;
        return true;
    }

    public void Toggle(byte index)
    {
        _layers[index] = _layers[index] with { Visible = !IsVisible(index) };
        AllVisible = _layers.All(layer => layer.Visible);
        if (Active is not { } active || !IsVisible(active))
        {
            int next = _layers.FindIndex(layer => layer.Visible);
            Active = next < 0 ? null : (byte)next;
        }
        VisibilityRevision++;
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
                ? active >= state.Layers.Count || !state.Layers[active].Visible
                : state.Layers.Any(layer => layer.Visible)))
            throw new InvalidDataException("Dữ liệu lớp mực không hợp lệ.");
    }

    internal static void ValidateIndices(IReadOnlyList<byte>? indices, int count, int layerCount)
    {
        if (indices != null && (indices.Count != count || indices.Any(value => value >= layerCount)))
            throw new InvalidDataException("Chỉ số lớp mực không hợp lệ.");
    }
}
