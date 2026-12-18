using System.Buffers.Binary;
using System.Security.Cryptography;

namespace FluentInk.InkEngine;

public sealed class FinkProtection : IDisposable
{
    private static ReadOnlySpan<byte> Magic => "FINKPIN1"u8;
    private const int ChunkSize = 256 * 1024;
    private const int TagSize = 16;
    private const int HeaderSize = 40; // Magic, PBKDF2 salt, per-file key salt.
    private const int FooterSize = sizeof(long) + TagSize;
    private const long MaxLength = 5L * 1024 * 1024 * 1024;
    private readonly byte[] _salt, _key;
    private bool _disposed;

    private FinkProtection(byte[] salt, byte[] key) => (_salt, _key) = (salt, key);

    public static bool IsValidPin(string pin) => pin.Length is >= 8 and <= 32 && pin.All(char.IsAsciiDigit);

    public static bool IsValidSecret(string secret) =>
        secret.Length is >= 8 and <= 64
        && !string.IsNullOrWhiteSpace(secret)
        && !secret.Any(char.IsControl);

    public static FinkProtection Create(string pin) => Derive(pin, RandomNumberGenerator.GetBytes(16));

    public static FinkProtection CreateWithSecret(string secret) => Derive(secret, RandomNumberGenerator.GetBytes(16));

    internal static FinkProtection Ephemeral() =>
        new(RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(32));

    public static bool IsProtected(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        return stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false) == magic.Length
            && magic.SequenceEqual(Magic);
    }

    public static FinkProtection Unlock(string path, string pin)
    {
        using var file = OpenFile(path);
        var header = ReadHeader(file);
        var protection = Derive(pin, header[8..24]);
        try
        {
            using var authenticated = new ProtectedReader(file, protection);
            return protection;
        }
        catch
        {
            protection.Dispose();
            throw;
        }
    }

    private static FinkProtection Derive(string pin, byte[] salt)
    {
        if (!IsValidSecret(pin))
            throw new ArgumentException("PIN hoặc mật khẩu cần có từ 8 đến 64 ký tự hợp lệ.", nameof(pin));
        return new(salt, Rfc2898DeriveBytes.Pbkdf2(pin, salt, 600_000, HashAlgorithmName.SHA256, 32));
    }

    internal static FileStream OpenFile(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    internal static Stream OpenRead(string path, FinkProtection? protection)
    {
        var file = OpenFile(path);
        if (protection == null)
            return file;
        try
        {
            return new ProtectedReader(file, protection);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    internal void Write(Stream target, Action<Stream> write)
    {
        byte[] header = new byte[HeaderSize];
        Magic.CopyTo(header);
        _salt.CopyTo(header, 8);
        RandomNumberGenerator.Fill(header.AsSpan(24));
        using var writer = new ProtectedWriter(target, Cipher(header), header);
        write(writer);
        writer.Complete();
    }

    private AesGcm Cipher(byte[] header)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!header.AsSpan(8, 16).SequenceEqual(_salt))
            throw new CryptographicException("PIN không khớp với tài liệu.");
        var key = HMACSHA256.HashData(_key, header.AsSpan(24));
        try { return new AesGcm(key, TagSize); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static byte[] ReadHeader(Stream source)
    {
        var header = new byte[HeaderSize];
        source.Position = 0;
        source.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(Magic))
            throw new InvalidDataException("Tệp PIN FluentInk không hợp lệ.");
        return header;
    }

    private static void Counter(Span<byte> nonce, long index)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(nonce, index);
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_key);
        _disposed = true;
    }

    private sealed class ProtectedWriter : Stream
    {
        private readonly Stream _file;
        private readonly AesGcm _cipher;
        private readonly byte[] _header;
        private readonly byte[] _plain = new byte[ChunkSize], _encrypted = new byte[ChunkSize];
        private long _length, _index;
        private int _used;

        public ProtectedWriter(Stream file, AesGcm cipher, byte[] header)
        {
            (_file, _cipher, _header) = (file, cipher, header);
            try { file.Write(header); }
            catch { cipher.Dispose(); throw; }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_length + buffer.Length > MaxLength)
                throw new IOException("Tài liệu vượt giới hạn dung lượng khóa PIN.");
            _length += buffer.Length;
            while (!buffer.IsEmpty)
            {
                int count = Math.Min(buffer.Length, ChunkSize - _used);
                buffer[..count].CopyTo(_plain.AsSpan(_used));
                _used += count;
                buffer = buffer[count..];
                if (_used == ChunkSize)
                    WriteChunk();
            }
        }

        private void WriteChunk()
        {
            Span<byte> nonce = stackalloc byte[12], tag = stackalloc byte[TagSize];
            Counter(nonce, _index++);
            _cipher.Encrypt(nonce, _plain.AsSpan(0, _used), _encrypted.AsSpan(0, _used), tag, _header);
            _file.Write(_encrypted.AsSpan(0, _used));
            _file.Write(tag);
            _used = 0;
        }

        public void Complete()
        {
            if (_used > 0)
                WriteChunk();
            Span<byte> nonce = stackalloc byte[12], footer = stackalloc byte[FooterSize];
            Counter(nonce, -1);
            Span<byte> length = stackalloc byte[sizeof(long)];
            BinaryPrimitives.WriteInt64LittleEndian(length, _length);
            _cipher.Encrypt(nonce, length, footer[..sizeof(long)], footer[sizeof(long)..], _header);
            _file.Write(footer);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cipher.Dispose();
                CryptographicOperations.ZeroMemory(_plain);
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _file.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class ProtectedReader : Stream
    {
        private readonly Stream _file;
        private readonly AesGcm _cipher;
        private readonly byte[] _header;
        private readonly byte[] _plain = new byte[ChunkSize], _encrypted = new byte[ChunkSize];
        private readonly long _length;
        private long _position, _chunk = -1;

        public ProtectedReader(Stream file, FinkProtection protection)
        {
            _file = file;
            _header = ReadHeader(file);
            _cipher = protection.Cipher(_header);
            try
            {
                if (file.Length < HeaderSize + FooterSize)
                    throw new InvalidDataException("Tệp khóa PIN bị thiếu dữ liệu.");
                Span<byte> nonce = stackalloc byte[12], footer = stackalloc byte[FooterSize], length = stackalloc byte[sizeof(long)];
                Counter(nonce, -1);
                file.Position = file.Length - FooterSize;
                file.ReadExactly(footer);
                _cipher.Decrypt(nonce, footer[..sizeof(long)], footer[sizeof(long)..], length, _header);
                _length = BinaryPrimitives.ReadInt64LittleEndian(length);
                if (_length is < 0 or > MaxLength ||
                    file.Length != HeaderSize + _length + (_length + ChunkSize - 1) / ChunkSize * TagSize + FooterSize)
                    throw new InvalidDataException("Dung lượng tệp khóa PIN không hợp lệ.");
            }
            catch { _cipher.Dispose(); throw; }
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int count = (int)Math.Min(buffer.Length, Math.Max(0, _length - _position));
            int copied = 0;
            while (copied < count)
            {
                long index = _position / ChunkSize;
                int offset = (int)(_position % ChunkSize);
                if (_chunk != index)
                    LoadChunk(index);
                int take = Math.Min(count - copied, ChunkSize - offset);
                _plain.AsSpan(offset, take).CopyTo(buffer[copied..]);
                _position += take;
                copied += take;
            }
            return copied;
        }

        private void LoadChunk(long index)
        {
            int count = (int)Math.Min(ChunkSize, _length - index * ChunkSize);
            Span<byte> nonce = stackalloc byte[12], tag = stackalloc byte[TagSize];
            Counter(nonce, index);
            _file.Position = HeaderSize + index * (ChunkSize + TagSize);
            _file.ReadExactly(_encrypted.AsSpan(0, count));
            _file.ReadExactly(tag);
            _chunk = -1;
            _cipher.Decrypt(nonce, _encrypted.AsSpan(0, count), tag, _plain.AsSpan(0, count), _header);
            _chunk = index;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cipher.Dispose();
                CryptographicOperations.ZeroMemory(_plain);
                _file.Dispose();
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
        public override long Seek(long offset, SeekOrigin origin) => Position = checked(offset + (origin switch
        {
            SeekOrigin.Begin => 0,
            SeekOrigin.Current => _position,
            SeekOrigin.End => _length,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        }));
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
