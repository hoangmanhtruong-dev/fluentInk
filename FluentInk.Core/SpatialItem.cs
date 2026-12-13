using RBush;

namespace FluentInk.Core;

public sealed class SpatialItem<T>(long order, T value, Envelope bounds, long? paintOrder = null, byte layer = 0)
    : ISpatialData
{
    private readonly Envelope _bounds = bounds;
    public ref readonly Envelope Envelope => ref _bounds;
    public long Order { get; } = order;
    public long PaintOrder { get; } = paintOrder ?? order;
    public byte Layer { get; } = layer;
    public T Value { get; } = value;
}
