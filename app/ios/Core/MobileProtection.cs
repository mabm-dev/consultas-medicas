using System.Security.Cryptography;

namespace Chron;

internal sealed class MobileProtection(byte[] key) : IJournalProtection
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const byte FormatVersion = 1;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    public byte[] Protect(byte[] bytes)
    {
        var output = new byte[checked(HeaderSize + bytes.Length)];
        output[0] = FormatVersion;
        var nonce = output.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var encryption = new AesGcm(key, TagSize);
        encryption.Encrypt(nonce, bytes, output.AsSpan(HeaderSize), output.AsSpan(1 + NonceSize, TagSize), output.AsSpan(0, 1));
        return output;
    }

    public byte[] Unprotect(byte[] bytes)
    {
        if (bytes.Length < HeaderSize || bytes[0] != FormatVersion)
            throw new InvalidDataException("El cuaderno móvil usa un formato desconocido.");
        var output = new byte[bytes.Length - HeaderSize];
        using var encryption = new AesGcm(key, TagSize);
        encryption.Decrypt(bytes.AsSpan(1, NonceSize), bytes.AsSpan(HeaderSize), bytes.AsSpan(1 + NonceSize, TagSize),
            output, bytes.AsSpan(0, 1));
        return output;
    }
}
