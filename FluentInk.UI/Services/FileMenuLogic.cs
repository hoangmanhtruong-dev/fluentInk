using System.IO;
using System.Text;
using FluentInk.UI.Services;

namespace FluentInk.UI;

internal interface ISessionSlot
{
    string Id { get; }
    string? FilePath { get; }
    bool Dirty { get; }
    DateTimeOffset LastActiveUtc { get; set; }
}

internal sealed class SessionSlotRegistry<T>(int maxSlots = SessionSlotRegistry<T>.DefaultMaxSlots)
    where T : class, ISessionSlot
{
    public const int DefaultMaxSlots = 5;

    private readonly List<T> _slots = [];
    public int MaxSlots { get; } = Math.Max(1, maxSlots);
    public IReadOnlyList<T> Slots => _slots;
    public int ActiveIndex { get; private set; } = -1;
    public T? Active => ActiveIndex >= 0 && ActiveIndex < _slots.Count ? _slots[ActiveIndex] : null;
    public int Count => _slots.Count;

    public void Initialize(T initial)
    {
        _slots.Clear();
        _slots.Add(initial);
        ActiveIndex = 0;
        initial.LastActiveUtc = DateTimeOffset.UtcNow;
    }

    public T? FindById(string id) => _slots.FirstOrDefault(s => s.Id == id);

    public T? FindByPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        string full = Path.GetFullPath(path);
        return _slots.FirstOrDefault(s =>
            s.FilePath != null && Path.GetFullPath(s.FilePath).Equals(full, StringComparison.OrdinalIgnoreCase));
    }

    public bool TrySelect(string id)
    {
        int idx = _slots.FindIndex(s => s.Id == id);
        if (idx < 0)
            return false;
        ActiveIndex = idx;
        _slots[idx].LastActiveUtc = DateTimeOffset.UtcNow;
        return true;
    }

    public T? Cycle(int delta)
    {
        if (_slots.Count <= 1 || ActiveIndex < 0)
            return Active;
        int next = ((ActiveIndex + delta) % _slots.Count + _slots.Count) % _slots.Count;
        ActiveIndex = next;
        _slots[next].LastActiveUtc = DateTimeOffset.UtcNow;
        return _slots[next];
    }

    public T? FindEvictionCandidate(bool allowDirtyFallback)
    {
        if (_slots.Count < MaxSlots)
            return null;
        var inactive = _slots.Where((_, i) => i != ActiveIndex).ToArray();
        var oldestClean = inactive
            .Where(s => !s.Dirty)
            .OrderBy(s => s.LastActiveUtc)
            .FirstOrDefault();
        if (oldestClean != null)
            return oldestClean;
        return allowDirtyFallback
            ? inactive.OrderBy(s => s.LastActiveUtc).FirstOrDefault()
            : null;
    }

    public bool CanAddWithoutPrompt() => _slots.Count < MaxSlots || FindEvictionCandidate(false) != null;

    public bool TryAddAndActivate(T slot, bool allowDirtyEviction, out T? evicted)
    {
        evicted = null;
        if (_slots.Count >= MaxSlots)
        {
            evicted = FindEvictionCandidate(allowDirtyEviction);
            if (evicted == null)
                return false;
            int evIdx = _slots.IndexOf(evicted);
            _slots.RemoveAt(evIdx);
            if (evIdx < ActiveIndex)
                ActiveIndex--;
        }
        _slots.Add(slot);
        ActiveIndex = _slots.Count - 1;
        slot.LastActiveUtc = DateTimeOffset.UtcNow;
        return true;
    }

    public bool Remove(string id, out T? removed, out T? nextActive)
    {
        removed = null;
        nextActive = Active;
        int idx = _slots.FindIndex(s => s.Id == id);
        if (idx < 0 || _slots.Count <= 1)
            return false;
        removed = _slots[idx];
        _slots.RemoveAt(idx);
        if (idx == ActiveIndex)
            ActiveIndex = Math.Clamp(idx - 1, 0, _slots.Count - 1);
        else if (idx < ActiveIndex)
            ActiveIndex--;
        nextActive = _slots[ActiveIndex];
        nextActive.LastActiveUtc = DateTimeOffset.UtcNow;
        return true;
    }
}

internal enum ImportFileKind
{
    Unsupported,
    Fink,
    Pdf,
    Image,
    Text,
}

internal static class ImportFileHelper
{
    public const int MaxTextBytes = 256 * 1024;
    public const int MaxImportTextChars = 10_000;

    public static ImportFileKind Classify(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return ImportFileKind.Unsupported;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".fink" => ImportFileKind.Fink,
            ".pdf" => ImportFileKind.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" => ImportFileKind.Image,
            ".txt" or ".md" => ImportFileKind.Text,
            _ => ImportFileKind.Unsupported,
        };
    }

    public static string BuildOpenFileFilter() => string.Join("|",
    [
        $"{Loc.T("Import.AllSupported")} (*.fink;*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.txt;*.md)|*.fink;*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.txt;*.md",
        $"{Loc.T("Import.Fink")} (*.fink)|*.fink",
        $"{Loc.T("Import.Pdf")} (*.pdf)|*.pdf",
        $"{Loc.T("Import.Images")} (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp",
        $"{Loc.T("Import.TextMd")} (*.txt;*.md)|*.txt;*.md",
    ]);

    public static string ReadTextSafely(string path, out bool truncated)
    {
        truncated = false;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int toRead = (int)Math.Min(fs.Length, MaxTextBytes);
        if (fs.Length > MaxTextBytes)
            truncated = true;
        var buffer = new byte[toRead];
        int totalRead = 0;
        while (totalRead < toRead)
        {
            int n = fs.Read(buffer, totalRead, toRead - totalRead);
            if (n <= 0)
                break;
            totalRead += n;
        }
        string text = Encoding.UTF8.GetString(buffer, 0, totalRead);
        text = text.TrimStart('\uFEFF');
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length > MaxImportTextChars)
        {
            text = text[..MaxImportTextChars];
            truncated = true;
        }
        return text;
    }

    public static (double Width, double Height) ComputeFittedImageSize(double pixelW, double pixelH, double viewW, double viewH)
    {
        double w = Math.Max(1, pixelW);
        double h = Math.Max(1, pixelH);
        double maxW = Math.Max(160, viewW * 0.70);
        double maxH = Math.Max(160, viewH * 0.70);
        double scale = Math.Min(1.0, Math.Min(maxW / w, maxH / h));
        return (Math.Max(32, w * scale), Math.Max(32, h * scale));
    }
}

internal enum PasswordStrength
{
    None,
    Weak,
    Medium,
    Strong,
}

internal static class PasswordStrengthEvaluator
{
    public static PasswordStrength Evaluate(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
            return PasswordStrength.None;
        if (secret.Length < 8)
            return PasswordStrength.Weak;

        bool hasLower = false, hasUpper = false, hasDigit = false, hasSymbol = false;
        foreach (char c in secret)
        {
            if (char.IsLower(c)) hasLower = true;
            else if (char.IsUpper(c)) hasUpper = true;
            else if (char.IsDigit(c)) hasDigit = true;
            else if (!char.IsControl(c)) hasSymbol = true;
        }
        int classes = (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0);
        if (secret.Length >= 12 && classes >= 3)
            return PasswordStrength.Strong;
        if (secret.Length >= 16 && classes >= 2)
            return PasswordStrength.Strong;
        if (secret.Length >= 10 || classes >= 2)
            return PasswordStrength.Medium;
        return PasswordStrength.Weak;
    }
}
