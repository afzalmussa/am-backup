using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace AMBackup.Core.Locking;

/// <summary>
/// A zip file holding one file, locked with a password using AES-256 in the WinZip AE-2 form. 7-Zip, WinZip
/// and others open it with the password, so a locked backup can still be read without AM Backup.
/// Zip64 is always used for the sizes, so files over 4 GB work.
/// </summary>
public static class AesZip
{
    public const string Extension = ".zip";

    private const int SaltLength = 16;
    private const int KeyLength = 32;
    private const int Iterations = 1000;
    private const int AuthLength = 10;
    private const int BufferSize = 1024 * 1024;

    private const ushort MethodStored = 0;
    private const ushort MethodDeflate = 8;
    private const ushort MethodAes = 99;

    // Encrypted, and the name is UTF-8.
    private const ushort Flags = 0x0001 | 0x0800;
    private const ushort VersionNeeded = 51;

    // Files that are already squeezed, so deflating them again only costs time.
    private static readonly HashSet<string> AlreadyCompressed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".heic", ".webp", ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".mp3", ".m4a", ".aac", ".flac", ".ogg",
        ".zip", ".7z", ".rar", ".gz", ".docx", ".xlsx", ".pptx", ".pdf", ".cab", ".msi",
    };

    /// <summary>The words used to make the keys. 7-Zip uses UTF-8 for AES zip passwords.</summary>
    private static byte[] PasswordBytes(string password) => Encoding.UTF8.GetBytes(password);

    /// <summary>
    /// Writes <paramref name="input"/> into <paramref name="output"/> as a locked zip holding one file called
    /// <paramref name="entryName"/>. <paramref name="output"/> must be seekable, so the sizes can be filled in after.
    /// </summary>
    /// <returns>The fingerprint (SHA-256) of the file before it was locked, as lowercase hex.</returns>
    public static string Write(Stream input, Stream output, string entryName, string password, DateTime lastWriteLocal, CancellationToken cancellationToken)
    {
        var name = Encoding.UTF8.GetBytes(entryName);
        // An empty file is stored: deflate would write nothing at all, which other zip programs don't accept.
        var tiny = input.CanSeek && input.Length - input.Position < 64;
        var compression = tiny || AlreadyCompressed.Contains(Path.GetExtension(entryName)) ? MethodStored : MethodDeflate;
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var (key, authKey, verifier) = Keys(password, salt);
        var (time, date) = DosTime(lastWriteLocal);

        var start = output.Position;
        var header = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        header.Write(0x04034b50u);
        header.Write(VersionNeeded);
        header.Write(Flags);
        header.Write(MethodAes);
        header.Write(time);
        header.Write(date);
        header.Write(0u); // AE-2 leaves the CRC out: the authentication code checks the contents instead.
        header.Write(uint.MaxValue);
        header.Write(uint.MaxValue);
        header.Write((ushort)name.Length);
        header.Write((ushort)(20 + 11));
        header.Write(name);
        var zip64At = output.Position + 4;
        WriteZip64Local(header, 0, 0);
        WriteAesExtra(header, compression);
        header.Flush();

        output.Write(salt);
        output.Write(verifier);
        var dataStart = output.Position;

        long plainLength;
        string hash;
        byte[] auth;
        using (var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, authKey))
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (var encrypt = new CtrStream(output, key, hmac, leaveOpen: true))
        {
            plainLength = 0;
            var buffer = new byte[BufferSize];
            using (Stream compress = compression == MethodDeflate ? new DeflateStream(encrypt, CompressionLevel.Fastest, leaveOpen: true) : new NonClosing(encrypt))
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, read);
                    compress.Write(buffer, 0, read);
                    plainLength += read;
                }
            }

            encrypt.Flush();
            hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            auth = hmac.GetHashAndReset()[..AuthLength];
        }

        var compressedLength = output.Position - dataStart + SaltLength + 2 + AuthLength;
        output.Write(auth);
        var end = output.Position;

        output.Position = zip64At;
        var patch = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        patch.Write(plainLength);
        patch.Write(compressedLength);
        patch.Flush();
        output.Position = end;

        // The central directory: the list of files at the end of every zip.
        var central = output.Position;
        var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        w.Write(0x02014b50u);
        w.Write((ushort)63);
        w.Write(VersionNeeded);
        w.Write(Flags);
        w.Write(MethodAes);
        w.Write(time);
        w.Write(date);
        w.Write(0u);
        w.Write(uint.MaxValue);
        w.Write(uint.MaxValue);
        w.Write((ushort)name.Length);
        w.Write((ushort)(20 + 11));
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write(0u);
        w.Write(checked((uint)start));
        w.Write(name);
        WriteZip64Local(w, plainLength, compressedLength);
        WriteAesExtra(w, compression);
        var centralLength = output.Position - central;

        if (central >= uint.MaxValue)
        {
            // Zip64 end of central directory, and where to find it.
            var zip64End = output.Position;
            w.Write(0x06064b50u);
            w.Write(44L);
            w.Write((ushort)63);
            w.Write(VersionNeeded);
            w.Write(0u);
            w.Write(0u);
            w.Write(1L);
            w.Write(1L);
            w.Write(centralLength);
            w.Write(central);
            w.Write(0x07064b50u);
            w.Write(0u);
            w.Write(zip64End);
            w.Write(1u);
        }

        w.Write(0x06054b50u);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)1);
        w.Write((uint)centralLength);
        w.Write(central >= uint.MaxValue ? uint.MaxValue : (uint)central);
        w.Write((ushort)0);
        w.Flush();
        return hash;
    }

    /// <summary>
    /// Reads a locked zip made by <see cref="Write"/> and writes the file inside to <paramref name="output"/>,
    /// or nowhere when it's null (to check it). Checks the password and the authentication code.
    /// </summary>
    /// <returns>The fingerprint (SHA-256) of the file inside, as lowercase hex.</returns>
    /// <exception cref="WrongPasswordException">The password isn't the one it was locked with.</exception>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    public static string Read(Stream zip, string password, Stream? output, CancellationToken cancellationToken)
    {
        var r = new BinaryReader(zip, Encoding.UTF8, leaveOpen: true);
        if (r.ReadUInt32() != 0x04034b50u)
        {
            throw new InvalidDataException("Not a zip file.");
        }

        r.ReadUInt16();
        var flags = r.ReadUInt16();
        var method = r.ReadUInt16();
        r.ReadBytes(4 + 4);
        long compressed = r.ReadUInt32();
        long plain = r.ReadUInt32();
        var nameLength = r.ReadUInt16();
        var extraLength = r.ReadUInt16();
        r.ReadBytes(nameLength);
        var extra = r.ReadBytes(extraLength);
        if ((flags & 1) == 0 || method != MethodAes)
        {
            throw new InvalidDataException("The zip isn't locked with AES.");
        }

        var compression = MethodStored;
        for (var i = 0; i + 4 <= extra.Length;)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(extra.AsSpan(i));
            var size = BinaryPrimitives.ReadUInt16LittleEndian(extra.AsSpan(i + 2));
            var body = extra.AsSpan(i + 4, size);
            if (id == 0x0001 && size >= 16)
            {
                plain = BinaryPrimitives.ReadInt64LittleEndian(body);
                compressed = BinaryPrimitives.ReadInt64LittleEndian(body[8..]);
            }
            else if (id == 0x9901 && size >= 7)
            {
                if (body[4] != 3)
                {
                    throw new InvalidDataException("Only AES-256 is read.");
                }

                compression = BinaryPrimitives.ReadUInt16LittleEndian(body[5..]);
            }

            i += 4 + size;
        }

        var salt = r.ReadBytes(SaltLength);
        var storedVerifier = r.ReadBytes(2);
        var (key, authKey, verifier) = Keys(password, salt);
        if (!storedVerifier.AsSpan().SequenceEqual(verifier))
        {
            throw new WrongPasswordException();
        }

        var dataLength = compressed - SaltLength - 2 - AuthLength;
        if (dataLength < 0)
        {
            throw new InvalidDataException("The zip is too short.");
        }

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, authKey);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var decrypt = new CtrReadStream(zip, key, hmac, dataLength))
        using (var inflate = compression == MethodDeflate ? new DeflateStream(decrypt, CompressionMode.Decompress) : (Stream)decrypt)
        {
            var buffer = new byte[BufferSize];
            long total = 0;
            int read;
            while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, read);
                output?.Write(buffer, 0, read);
                total += read;
            }

            // Anything deflate didn't need still has to go through the authentication code.
            decrypt.ReadToEnd();
            if (total != plain)
            {
                throw new InvalidDataException("The file inside is the wrong size.");
            }
        }

        var auth = r.ReadBytes(AuthLength);
        if (!auth.AsSpan().SequenceEqual(hmac.GetHashAndReset().AsSpan(0, AuthLength)))
        {
            throw new InvalidDataException("The file inside doesn't match its authentication code, so it may be damaged.");
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static (byte[] Key, byte[] AuthKey, byte[] Verifier) Keys(string password, byte[] salt)
    {
        var bytes = Rfc2898DeriveBytes.Pbkdf2(PasswordBytes(password), salt, Iterations, HashAlgorithmName.SHA1, (KeyLength * 2) + 2);
        return (bytes[..KeyLength], bytes[KeyLength..(KeyLength * 2)], bytes[(KeyLength * 2)..]);
    }

    private static void WriteZip64Local(BinaryWriter w, long plain, long compressed)
    {
        w.Write((ushort)0x0001);
        w.Write((ushort)16);
        w.Write(plain);
        w.Write(compressed);
    }

    private static void WriteAesExtra(BinaryWriter w, ushort compression)
    {
        w.Write((ushort)0x9901);
        w.Write((ushort)7);
        w.Write((ushort)2); // AE-2
        w.Write((byte)'A');
        w.Write((byte)'E');
        w.Write((byte)3); // AES-256
        w.Write(compression);
    }

    private static (ushort Time, ushort Date) DosTime(DateTime local)
    {
        if (local.Year < 1980)
        {
            local = new DateTime(1980, 1, 1);
        }

        var time = (ushort)((local.Hour << 11) | (local.Minute << 5) | (local.Second / 2));
        var date = (ushort)(((local.Year - 1980) << 9) | (local.Month << 5) | local.Day);
        return (time, date);
    }

    /// <summary>AES in counter mode as WinZip does it: a 16-byte little-endian counter starting at 1.</summary>
    private sealed class Ctr(byte[] key) : IDisposable
    {
        // Key stream is made 4,096 blocks at a time, which is far quicker than one block at a time.
        private const int Blocks = 4096;

        private readonly Aes _aes = CreateAes(key);
        private readonly byte[] _counter = new byte[16];
        private readonly byte[] _counters = new byte[Blocks * 16];
        private readonly byte[] _stream = new byte[Blocks * 16];
        private int _used = Blocks * 16;

        private static Aes CreateAes(byte[] key)
        {
            var aes = Aes.Create();
            aes.Key = key;
            return aes;
        }

        private void Refill()
        {
            for (var block = 0; block < Blocks; block++)
            {
                for (var b = 0; b < 16 && ++_counter[b] == 0; b++)
                {
                }

                _counter.CopyTo(_counters, block * 16);
            }

            _aes.EncryptEcb(_counters, _stream, PaddingMode.None);
            _used = 0;
        }

        public void Transform(Span<byte> data)
        {
            while (data.Length > 0)
            {
                if (_used == _stream.Length)
                {
                    Refill();
                }

                var count = Math.Min(data.Length, _stream.Length - _used);
                var part = data[..count];
                Xor(part, _stream.AsSpan(_used, count));
                _used += count;
                data = data[count..];
            }
        }

        private static void Xor(Span<byte> data, ReadOnlySpan<byte> key)
        {
            var i = 0;
            var width = System.Numerics.Vector<byte>.Count;
            for (; i + width <= data.Length; i += width)
            {
                (new System.Numerics.Vector<byte>(data[i..]) ^ new System.Numerics.Vector<byte>(key[i..])).CopyTo(data[i..]);
            }

            for (; i < data.Length; i++)
            {
                data[i] ^= key[i];
            }
        }

        public void Dispose() => _aes.Dispose();
    }

    private sealed class CtrStream(Stream inner, byte[] key, IncrementalHash hmac, bool leaveOpen) : Stream
    {
        private readonly Ctr _ctr = new(key);

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var copy = buffer.ToArray();
            _ctr.Transform(copy);
            hmac.AppendData(copy);
            inner.Write(copy);
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _ctr.Dispose();
                if (!leaveOpen)
                {
                    inner.Dispose();
                }
            }

            base.Dispose(disposing);
        }
    }

    private sealed class CtrReadStream(Stream inner, byte[] key, IncrementalHash hmac, long length) : Stream
    {
        private readonly Ctr _ctr = new(key);
        private readonly long _length = length;
        private long _left = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _length - _left; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_left == 0)
            {
                return 0;
            }

            var want = (int)Math.Min(buffer.Length, _left);
            var read = inner.Read(buffer[..want]);
            if (read == 0)
            {
                throw new InvalidDataException("The zip ends too soon.");
            }

            _left -= read;
            hmac.AppendData(buffer[..read]);
            _ctr.Transform(buffer[..read]);
            return read;
        }

        public void ReadToEnd()
        {
            var buffer = new byte[64 * 1024];
            while (Read(buffer) > 0)
            {
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _ctr.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>Passes writes through but doesn't close the stream underneath, so a stored file is treated like a deflated one.</summary>
    private sealed class NonClosing(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>The password isn't the one the backup was locked with.</summary>
public sealed class WrongPasswordException() : Exception("The password isn't the one the backup was locked with.");
