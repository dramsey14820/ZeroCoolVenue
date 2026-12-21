namespace ZeroCoolVenue.Web.Features.Gallery;

public sealed record ValidatedMediaStreamResult(
    bool IsValid,
    string? ErrorMessage,
    Stream ReadableStream,
    bool DisposeWrapper);

public static class MediaFileSignatureValidator
{
    private const int HeaderInspectLength = 12;

    public static async Task<ValidatedMediaStreamResult> ValidateAndPrepareAsync(
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (string.IsNullOrWhiteSpace(contentType))
        {
            return new ValidatedMediaStreamResult(false, "Unsupported media content type.", content, false);
        }

        var header = new byte[HeaderInspectLength];
        var originalPosition = content.CanSeek ? content.Position : 0L;
        var totalRead = 0;

        while (totalRead < HeaderInspectLength)
        {
            var read = await content.ReadAsync(
                header.AsMemory(totalRead, HeaderInspectLength - totalRead),
                cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        Stream readableStream;
        bool disposeWrapper;
        if (content.CanSeek)
        {
            content.Position = originalPosition;
            readableStream = content;
            disposeWrapper = false;
        }
        else
        {
            readableStream = new PrependedReadStream(header, totalRead, content);
            disposeWrapper = true;
        }

        if (totalRead == 0)
        {
            return new ValidatedMediaStreamResult(false, "Uploaded file cannot be empty.", readableStream, disposeWrapper);
        }

        var matches = MatchesSignature(contentType.Trim(), header.AsSpan(0, totalRead));
        return matches
            ? new ValidatedMediaStreamResult(true, null, readableStream, disposeWrapper)
            : new ValidatedMediaStreamResult(
                false,
                "File contents do not match the declared media content type.",
                readableStream,
                disposeWrapper);
    }

    public static bool MatchesSignature(string contentType, ReadOnlySpan<byte> header)
    {
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => header.Length >= 3
                            && header[0] == 0xFF
                            && header[1] == 0xD8
                            && header[2] == 0xFF,

            "image/png" => header.Length >= 4
                           && header[0] == 0x89
                           && header[1] == 0x50
                           && header[2] == 0x4E
                           && header[3] == 0x47,

            "image/webp" => header.Length >= 12
                            && header[0] == (byte)'R'
                            && header[1] == (byte)'I'
                            && header[2] == (byte)'F'
                            && header[3] == (byte)'F'
                            && header[8] == (byte)'W'
                            && header[9] == (byte)'E'
                            && header[10] == (byte)'B'
                            && header[11] == (byte)'P',

            "image/avif" => header.Length >= 12
                            && header[4] == (byte)'f'
                            && header[5] == (byte)'t'
                            && header[6] == (byte)'y'
                            && header[7] == (byte)'p',

            "video/mp4" => header.Length >= 12
                           && header[4] == (byte)'f'
                           && header[5] == (byte)'t'
                           && header[6] == (byte)'y'
                           && header[7] == (byte)'p',

            "video/webm" => header.Length >= 4
                            && header[0] == 0x1A
                            && header[1] == 0x45
                            && header[2] == 0xDF
                            && header[3] == 0xA3,

            _ => false
        };
    }

    private sealed class PrependedReadStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly int _prefixLength;
        private readonly Stream _inner;
        private int _prefixOffset;

        public PrependedReadStream(byte[] prefix, int prefixLength, Stream inner)
        {
            _prefix = prefix;
            _prefixLength = prefixLength;
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_prefixOffset < _prefixLength)
            {
                var copyCount = Math.Min(count, _prefixLength - _prefixOffset);
                Buffer.BlockCopy(_prefix, _prefixOffset, buffer, offset, copyCount);
                _prefixOffset += copyCount;
                return copyCount;
            }

            return _inner.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_prefixOffset < _prefixLength)
            {
                var copyCount = Math.Min(buffer.Length, _prefixLength - _prefixOffset);
                _prefix.AsMemory(_prefixOffset, copyCount).CopyTo(buffer);
                _prefixOffset += copyCount;
                return ValueTask.FromResult(copyCount);
            }

            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
