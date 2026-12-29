using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Bitwarden.Server.Sdk.CryptoPrimitives;

/// <summary>
/// One input to <see cref="CacheKey.DeriveCacheKey(CacheSecret, ReadOnlySpan{CacheKeyParameter})"/>: text or bytes.
/// </summary>
public readonly struct CacheKeyParameter
{
    private const int HeaderSize = sizeof(ParameterType) + sizeof(ulong);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ParameterType _type;
    private readonly string? _text;
    private readonly ReadOnlyMemory<byte> _bytes;

    private CacheKeyParameter(string text)
    {
        _type = ParameterType.Text;
        _text = text;
    }

    private CacheKeyParameter(ReadOnlyMemory<byte> bytes)
    {
        _type = ParameterType.Bytes;
        _bytes = bytes;
    }

    // 0x00 is reserved: the string overload's input starts with the top byte of a 64-bit length, which is always 0x00.
    // A nonzero type keeps the two overloads' inputs apart.
    private enum ParameterType : byte
    {
        Text = 0x01,
        Bytes = 0x02,
    }

    /// <summary>
    /// Creates a text parameter.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static implicit operator CacheKeyParameter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new CacheKeyParameter(text);
    }

    /// <summary>
    /// Creates a bytes parameter. The bytes are not copied.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> is null.</exception>
    public static implicit operator CacheKeyParameter(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        return new CacheKeyParameter(bytes.AsMemory());
    }

    /// <summary>
    /// Creates a bytes parameter. The bytes are not copied.
    /// </summary>
    public static implicit operator CacheKeyParameter(ReadOnlyMemory<byte> bytes) => new(bytes);

    // Feeds type || uint64_be(length) || bytes, e.g. "ab" -> 01 00 00 00 00 00 00 00 02 61 62.
    internal void AppendTo(IncrementalHash hash, string paramName)
    {
        if (_type == default)
        {
            throw new ArgumentException("A parameter is neither text nor bytes.", paramName);
        }

        var encoded = _text is null ? _bytes.Span : StrictUtf8.GetBytes(_text);

        Span<byte> header = stackalloc byte[HeaderSize];
        header[0] = (byte)_type;
        BinaryPrimitives.WriteUInt64BigEndian(header[sizeof(ParameterType)..], (ulong)encoded.Length);

        hash.AppendData(header);
        hash.AppendData(encoded);
    }
}
