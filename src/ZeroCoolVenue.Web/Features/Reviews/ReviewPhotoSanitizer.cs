using System.Buffers.Binary;
using System.Text;
using Microsoft.AspNetCore.Http;
using SkiaSharp;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Features.Gallery;

namespace ZeroCoolVenue.Web.Features.Reviews;

/// <summary>
/// Decodes untrusted customer review photos with SkiaSharp, normalizes EXIF orientation
/// onto upright pixels, caps dimensions, generates a clean thumbnail, and re-encodes purely
/// from pixel buffers so 100% of EXIF, GPS, XMP, IPTC, and comment metadata are stripped.
/// </summary>
public sealed class SkiaReviewPhotoSanitizer : IReviewPhotoSanitizer
{
    private const int FullJpegQuality = 85;
    private const int ThumbnailJpegQuality = 80;
    private const int FullWebpQuality = 85;
    private const int ThumbnailWebpQuality = 80;

    public Task<ReviewResult<SanitizedReviewPhotoResult>> SanitizeAsync(
        ReviewPhotoUploadInput input,
        long maxPhotoSizeBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();

        var effectiveMaxBytes = maxPhotoSizeBytes > 0 ? maxPhotoSizeBytes : 5L * 1024 * 1024;
        if (input.Content is null || input.Content.Length == 0)
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Uploaded photo cannot be empty."));
        }

        if (input.Content.LongLength > effectiveMaxBytes)
        {
            var maxMb = Math.Max(1, (int)Math.Ceiling(effectiveMaxBytes / (1024.0 * 1024.0)));
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                $"Each photo must be {maxMb} MB or smaller."));
        }

        if (!ReviewPhotoConstants.IsAllowedContentType(input.ContentType))
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Only JPEG, PNG, and WebP photos are supported."));
        }

        var normalizedContentType = input.ContentType.Trim().ToLowerInvariant();
        if (!MediaFileSignatureValidator.MatchesSignature(normalizedContentType, input.Content))
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo file contents do not match the declared image type."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var skData = SKData.CreateCopy(input.Content);
        using var codec = SKCodec.Create(skData);
        if (codec is null)
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo could not be decoded as a valid image."));
        }

        var codecInfo = codec.Info;
        if (codecInfo.Width <= 0 || codecInfo.Height <= 0)
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo dimensions are invalid."));
        }

        if (codecInfo.Width > ReviewPhotoConstants.MaxInputDimensionPx
            || codecInfo.Height > ReviewPhotoConstants.MaxInputDimensionPx
            || (long)codecInfo.Width * codecInfo.Height > ReviewPhotoConstants.MaxInputPixels)
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo resolution exceeds the allowed safety limit."));
        }

        var decodeInfo = new SKImageInfo(
            codecInfo.Width,
            codecInfo.Height,
            SKColorType.Rgba8888,
            codecInfo.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);

        using var decoded = new SKBitmap(decodeInfo);
        var decodeResult = codec.GetPixels(decodeInfo, decoded.GetPixels());
        if (decodeResult is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo image data is corrupted or unreadable."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var upright = ApplyEncodedOrigin(decoded, codec.EncodedOrigin);
        using var fullBitmap = ScaleDownIfNeeded(upright, ReviewPhotoConstants.MaxFullDimensionPx);
        using var thumbBitmap = ScaleDownIfNeeded(fullBitmap, ReviewPhotoConstants.MaxThumbnailDimensionPx);

        var (format, extension, fullQuality, thumbQuality) = ResolveOutputEncoding(normalizedContentType);

        var fullBytes = EncodeCleanBitmap(fullBitmap, format, fullQuality);
        var thumbBytes = EncodeCleanBitmap(thumbBitmap, format, thumbQuality);

        if (fullBytes.Length == 0 || thumbBytes.Length == 0)
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo could not be re-encoded cleanly."));
        }

        // Defense-in-depth fail-closed check: guarantee zero EXIF/GPS/XMP/IPTC/comment metadata survived.
        if (ContainsForbiddenMetadata(fullBytes, normalizedContentType)
            || ContainsForbiddenMetadata(thumbBytes, normalizedContentType))
        {
            return Task.FromResult(ReviewResult.Fail<SanitizedReviewPhotoResult>(
                StatusCodes.Status400BadRequest,
                "Photo metadata stripping verification failed."));
        }

        return Task.FromResult(ReviewResult.Ok(new SanitizedReviewPhotoResult(
            FullBytes: fullBytes,
            ThumbnailBytes: thumbBytes,
            ContentType: normalizedContentType,
            FileExtension: extension,
            FullWidth: fullBitmap.Width,
            FullHeight: fullBitmap.Height,
            ThumbnailWidth: thumbBitmap.Width,
            ThumbnailHeight: thumbBitmap.Height,
            ExifStripped: true)));
    }

    public static bool ContainsForbiddenMetadata(ReadOnlySpan<byte> bytes, string contentType)
    {
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => JpegContainsMetadataSegments(bytes),
            "image/png" => PngContainsMetadataChunks(bytes),
            "image/webp" => WebpContainsMetadataChunks(bytes),
            _ => true
        };
    }

    private static bool JpegContainsMetadataSegments(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return true;
        }

        var pos = 2;
        while (pos < bytes.Length - 1)
        {
            if (bytes[pos] != 0xFF)
            {
                break;
            }

            while (pos < bytes.Length && bytes[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= bytes.Length)
            {
                break;
            }

            var marker = bytes[pos++];
            if (marker == 0xD9 || marker == 0xDA) // EOI or Start of Scan
            {
                break;
            }

            if (marker is >= 0xD0 and <= 0xD7 or 0x01) // Standalone markers
            {
                continue;
            }

            if (pos + 1 >= bytes.Length)
            {
                break;
            }

            var segmentLength = (bytes[pos] << 8) | bytes[pos + 1];
            if (segmentLength < 2 || pos + segmentLength > bytes.Length)
            {
                return true;
            }

            // Reject ALL non-JFIF APP1..APP15 segments (EXIF, XMP, ICC, IPTC, MakerNotes, etc.) and COM comments.
            if (marker is (>= 0xE1 and <= 0xEF) or 0xFE)
            {
                return true;
            }

            pos += segmentLength;
        }

        return false;
    }

    private static bool PngContainsMetadataChunks(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8
            || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            return true;
        }

        var pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(pos, 4));
            var chunkType = Encoding.ASCII.GetString(bytes.Slice(pos + 4, 4));

            if (string.Equals(chunkType, "eXIf", StringComparison.Ordinal)
                || string.Equals(chunkType, "tEXt", StringComparison.Ordinal)
                || string.Equals(chunkType, "iTXt", StringComparison.Ordinal)
                || string.Equals(chunkType, "zTXt", StringComparison.Ordinal))
            {
                return true;
            }

            var nextPos = pos + 12L + length;
            if (nextPos > bytes.Length)
            {
                break;
            }

            pos = (int)nextPos;
            if (string.Equals(chunkType, "IEND", StringComparison.Ordinal))
            {
                break;
            }
        }

        return false;
    }

    private static bool WebpContainsMetadataChunks(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12
            || bytes[0] != (byte)'R' || bytes[1] != (byte)'I' || bytes[2] != (byte)'F' || bytes[3] != (byte)'F'
            || bytes[8] != (byte)'W' || bytes[9] != (byte)'E' || bytes[10] != (byte)'B' || bytes[11] != (byte)'P')
        {
            return true;
        }

        var pos = 12;
        while (pos + 8 <= bytes.Length)
        {
            var fourCc = Encoding.ASCII.GetString(bytes.Slice(pos, 4));
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(pos + 4, 4));

            if (string.Equals(fourCc, "EXIF", StringComparison.Ordinal)
                || string.Equals(fourCc, "XMP ", StringComparison.Ordinal))
            {
                return true;
            }

            var paddedSize = chunkSize + (chunkSize % 2);
            var nextPos = pos + 8L + paddedSize;
            if (nextPos > bytes.Length)
            {
                break;
            }

            pos = (int)nextPos;
        }

        return false;
    }

    private static SKBitmap ApplyEncodedOrigin(SKBitmap source, SKEncodedOrigin origin)
    {
        var swapDimensions = origin is SKEncodedOrigin.LeftTop
            or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom
            or SKEncodedOrigin.LeftBottom;

        var targetWidth = swapDimensions ? source.Height : source.Width;
        var targetHeight = swapDimensions ? source.Width : source.Height;

        var targetInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, source.AlphaType);
        var rotated = new SKBitmap(targetInfo);

        using var canvas = new SKCanvas(rotated);
        canvas.Clear(SKColors.Transparent);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(targetWidth, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(targetWidth, targetHeight);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, targetHeight);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.Translate(targetWidth, 0);
                canvas.RotateDegrees(90);
                canvas.Translate(0, source.Height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(targetWidth, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(0, targetHeight);
                canvas.RotateDegrees(270);
                canvas.Translate(0, source.Height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, targetHeight);
                canvas.RotateDegrees(270);
                break;
            default:
                break;
        }

        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, SKSamplingOptions.Default);
        canvas.Flush();
        return rotated;
    }

    private static SKBitmap ScaleDownIfNeeded(SKBitmap source, int maxLongestEdge)
    {
        var longestEdge = Math.Max(source.Width, source.Height);
        if (longestEdge <= maxLongestEdge)
        {
            var copy = new SKBitmap(source.Info);
            using var srcImg = SKImage.FromBitmap(source);
            using var canvas = new SKCanvas(copy);
            canvas.DrawImage(srcImg, 0, 0, SKSamplingOptions.Default);
            canvas.Flush();
            return copy;
        }

        var scale = maxLongestEdge / (double)longestEdge;
        var targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale));

        var targetInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, source.AlphaType);
        var resized = new SKBitmap(targetInfo);
        using var skImage = SKImage.FromBitmap(source);
        using var canvas2 = new SKCanvas(resized);
        canvas2.Clear(SKColors.Transparent);
        canvas2.DrawImage(
            skImage,
            new SKRect(0, 0, targetWidth, targetHeight),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas2.Flush();
        return resized;
    }

    private static byte[] EncodeCleanBitmap(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, quality);
        return encoded is null ? [] : encoded.ToArray();
    }

    private static (SKEncodedImageFormat Format, string Extension, int FullQuality, int ThumbQuality) ResolveOutputEncoding(
        string normalizedContentType) =>
        normalizedContentType switch
        {
            "image/png" => (SKEncodedImageFormat.Png, ".png", 100, 100),
            "image/webp" => (SKEncodedImageFormat.Webp, ".webp", FullWebpQuality, ThumbnailWebpQuality),
            _ => (SKEncodedImageFormat.Jpeg, ".jpg", FullJpegQuality, ThumbnailJpegQuality)
        };
}
