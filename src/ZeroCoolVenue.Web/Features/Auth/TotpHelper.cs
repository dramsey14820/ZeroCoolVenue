using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ZeroCoolVenue.Web.Features.Auth;

/// <summary>
/// RFC 6238 / RFC 4226 Time-based One-Time Password (TOTP) helper using HMAC-SHA1,
/// 30-second time steps, 6 digits, RFC 4648 Base32 keys, and constant-time comparison.
/// </summary>
public static class TotpHelper
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    public const int DefaultPeriodSeconds = 30;
    public const int DefaultDigits = 6;
    public const int DefaultAllowedDriftSteps = 1;

    public static string GenerateSecretBase32(int byteLength = 20)
    {
        if (byteLength < 10)
        {
            throw new ArgumentOutOfRangeException(nameof(byteLength), "TOTP secret must be at least 80 bits.");
        }

        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return ToBase32(bytes);
    }

    public static string FormatManualKey(string base32Secret)
    {
        var cleaned = NormalizeBase32(base32Secret);
        if (cleaned.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(cleaned.Length + (cleaned.Length / 4));
        for (var i = 0; i < cleaned.Length; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                sb.Append(' ');
            }

            sb.Append(cleaned[i]);
        }

        return sb.ToString();
    }

    public static string BuildOtpAuthUri(string issuer, string accountLabel, string base32Secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(base32Secret);

        var cleanedSecret = NormalizeBase32(base32Secret);
        var escapedIssuer = Uri.EscapeDataString(issuer.Trim());
        var escapedAccount = Uri.EscapeDataString(accountLabel.Trim());
        return $"otpauth://totp/{escapedIssuer}:{escapedAccount}?secret={cleanedSecret}&issuer={escapedIssuer}&algorithm=SHA1&digits={DefaultDigits}&period={DefaultPeriodSeconds}";
    }

    public static long GetTimeStep(DateTimeOffset utcNow, int periodSeconds = DefaultPeriodSeconds) =>
        utcNow.ToUnixTimeSeconds() / periodSeconds;

    public static string ComputeCode(
        string base32Secret,
        DateTimeOffset utcNow,
        int periodSeconds = DefaultPeriodSeconds,
        int digits = DefaultDigits)
    {
        var step = GetTimeStep(utcNow, periodSeconds);
        return ComputeCodeForStep(base32Secret, step, digits);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 6238 / RFC 4226 TOTP specifies HMAC-SHA1 for universal compatibility with standard authenticator apps.")]
    public static string ComputeCodeForStep(
        string base32Secret,
        long timeStep,
        int digits = DefaultDigits)
    {
        var keyBytes = FromBase32(base32Secret);
        Span<byte> counterBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counterBytes, timeStep);

        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(keyBytes, counterBytes, hash);

        var offset = hash[^1] & 0x0F;
        var binaryCode =
            ((hash[offset] & 0x7F) << 24)
            | ((hash[offset + 1] & 0xFF) << 16)
            | ((hash[offset + 2] & 0xFF) << 8)
            | (hash[offset + 3] & 0xFF);

        var modulus = digits switch
        {
            6 => 1_000_000,
            7 => 10_000_000,
            8 => 100_000_000,
            _ => throw new ArgumentOutOfRangeException(nameof(digits), "Supported TOTP lengths are 6, 7, or 8.")
        };

        var otp = binaryCode % modulus;
        return otp.ToString("D" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    public static bool TryVerifyCode(
        string base32Secret,
        string? submittedCode,
        DateTimeOffset utcNow,
        long? lastAcceptedStep,
        out long matchedStep,
        int allowedDriftSteps = DefaultAllowedDriftSteps,
        int periodSeconds = DefaultPeriodSeconds,
        int digits = DefaultDigits)
    {
        matchedStep = 0;
        var normalizedCode = NormalizeNumericCode(submittedCode);
        if (normalizedCode.Length != digits)
        {
            return false;
        }

        byte[] submittedBytes = Encoding.ASCII.GetBytes(normalizedCode);
        var currentStep = GetTimeStep(utcNow, periodSeconds);
        var found = false;
        long foundStep = 0;

        for (var delta = -allowedDriftSteps; delta <= allowedDriftSteps; delta++)
        {
            var candidateStep = currentStep + delta;
            if (candidateStep < 0)
            {
                continue;
            }

            if (lastAcceptedStep.HasValue && candidateStep <= lastAcceptedStep.Value)
            {
                continue;
            }

            var expected = ComputeCodeForStep(base32Secret, candidateStep, digits);
            var expectedBytes = Encoding.ASCII.GetBytes(expected);
            if (CryptographicOperations.FixedTimeEquals(submittedBytes, expectedBytes) && !found)
            {
                found = true;
                foundStep = candidateStep;
            }
        }

        if (found)
        {
            matchedStep = foundStep;
        }

        return found;
    }

    public static string NormalizeNumericCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(code.Length);
        foreach (var ch in code)
        {
            if (ch is >= '0' and <= '9')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    public static string ToBase32(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var output = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                var index = (buffer >> bitsLeft) & 0x1F;
                output.Append(Base32Alphabet[index]);
            }
        }

        if (bitsLeft > 0)
        {
            var index = (buffer << (5 - bitsLeft)) & 0x1F;
            output.Append(Base32Alphabet[index]);
        }

        return output.ToString();
    }

    public static byte[] FromBase32(string base32)
    {
        var cleaned = NormalizeBase32(base32);
        if (cleaned.Length == 0)
        {
            return [];
        }

        var bytes = new List<byte>(cleaned.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var ch in cleaned)
        {
            var value = Base32Alphabet.IndexOf(ch, StringComparison.Ordinal);
            if (value < 0)
            {
                throw new FormatException($"Invalid Base32 character '{ch}'.");
            }

            buffer = (buffer << 5) | value;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                bytes.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        return bytes.ToArray();
    }

    private static string NormalizeBase32(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch is ' ' or '-' or '=')
            {
                continue;
            }

            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }
}
