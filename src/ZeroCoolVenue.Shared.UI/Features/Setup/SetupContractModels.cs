using System.IO.Compression;

namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class SetupContractCopy
{
    public const long MaxContractBytes = 10 * 1024 * 1024;
    public const int MaxDeferralNoteLength = 500;

    public const string LegalDisclaimerTitle = "Not Legal Advice";
    public const string LegalDisclaimerBody =
        "ZeroCoolVenue stores your uploaded rental contract template for your venue's onboarding readiness and internal reference. " +
        "ZeroCoolVenue does not provide legal advice, does not draft or verify contract terms, and does not guarantee enforceability. " +
        "Have your rental agreement reviewed by a qualified attorney licensed in your jurisdiction.";

    public const string BookingAttachmentNote =
        "Follow-up note: Your uploaded template is stored privately for onboarding readiness today. " +
        "Automatic contract attachment to customer bookings and e-signature workflows will be added in a future release.";
}

public sealed record ContractFileValidationResult(
    bool IsValid,
    string Extension,
    string CanonicalContentType,
    string? ErrorMessage);

public static class ContractTemplateFileValidator
{
    public const string PdfContentType = "application/pdf";
    public const string DocxContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private const int MaxDocxEntries = 2000;
    private const long MaxDocxTotalUncompressedBytes = 50L * 1024 * 1024;

    public static ContractFileValidationResult Validate(string? fileName, byte[]? fileBytes)
    {
        if (fileBytes is null || fileBytes.Length < 5)
        {
            return new ContractFileValidationResult(
                false,
                string.Empty,
                string.Empty,
                "Uploaded contract file is empty or too small.");
        }

        if (fileBytes.Length > SetupContractCopy.MaxContractBytes)
        {
            return new ContractFileValidationResult(
                false,
                string.Empty,
                string.Empty,
                "Contract template exceeds the 10 MB size limit.");
        }

        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (ext == ".pdf")
        {
            var isPdf = fileBytes[0] == 0x25
                && fileBytes[1] == 0x50
                && fileBytes[2] == 0x44
                && fileBytes[3] == 0x46
                && fileBytes[4] == 0x2D;

            return isPdf
                ? new ContractFileValidationResult(true, ".pdf", PdfContentType, null)
                : new ContractFileValidationResult(
                    false,
                    string.Empty,
                    string.Empty,
                    "File contents do not match a valid PDF document.");
        }

        if (ext == ".docx")
        {
            var isZipHeader = fileBytes[0] == 0x50
                && fileBytes[1] == 0x4B
                && fileBytes[2] == 0x03
                && fileBytes[3] == 0x04;

            if (!isZipHeader || !HasValidDocxArchiveStructure(fileBytes))
            {
                return new ContractFileValidationResult(
                    false,
                    string.Empty,
                    string.Empty,
                    "File contents do not match a valid Word (.docx) document.");
            }

            return new ContractFileValidationResult(true, ".docx", DocxContentType, null);
        }

        return new ContractFileValidationResult(
            false,
            string.Empty,
            string.Empty,
            "Only PDF (.pdf) and Word (.docx) contract templates are supported.");
    }

    private static bool HasValidDocxArchiveStructure(byte[] fileBytes)
    {
        try
        {
            using var stream = new MemoryStream(fileBytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxDocxEntries)
            {
                return false;
            }

            var hasContentTypes = false;
            var hasWordDocument = false;
            long totalUncompressed = 0;

            foreach (var entry in archive.Entries)
            {
                if (entry.Length < 0 || entry.Length > MaxDocxTotalUncompressedBytes)
                {
                    return false;
                }

                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxDocxTotalUncompressedBytes)
                {
                    return false;
                }

                var normalizedName = entry.FullName.Replace('\\', '/');
                if (string.Equals(normalizedName, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    hasContentTypes = true;
                }
                else if (string.Equals(normalizedName, "word/document.xml", StringComparison.OrdinalIgnoreCase))
                {
                    hasWordDocument = true;
                }
            }

            return hasContentTypes && hasWordDocument;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}

public sealed record ContractTemplateVersionDto(
    Guid Id,
    int VersionNumber,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    Guid? UploadedByUserId,
    DateTimeOffset UploadedAtUtc,
    Guid? SupersededByTemplateId,
    bool IsCurrent,
    string DownloadUrl);

public sealed record SetupContractOverviewDto(
    string VenueName,
    bool IsOwner,
    bool CanEdit,
    bool CanUploadInitial,
    bool CanReplaceContract,
    bool CanDefer,
    bool IsStepComplete,
    bool IsDeferred,
    DateTimeOffset? DeferredAtUtc,
    Guid? DeferredByUserId,
    string? DeferredNote,
    string LegalDisclaimerTitle,
    string LegalDisclaimerBody,
    string BookingAttachmentNote,
    ContractTemplateVersionDto? CurrentTemplate,
    IReadOnlyList<ContractTemplateVersionDto> Versions);

public sealed record UploadContractTemplateRequest(
    string OriginalFileName,
    string? ContentType,
    byte[] FileBytes);

public sealed record DeferContractTemplateRequest(string? Note = null);

public sealed record DownloadedContractTemplate(
    byte[] FileBytes,
    string ContentType,
    string FileName);

public interface ISetupContractService
{
    Task<SetupResult<SetupContractOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<ContractTemplateVersionDto>> UploadContractTemplateAsync(
        UploadContractTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupContractOverviewDto>> DeferContractAsync(
        DeferContractTemplateRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupContractOverviewDto>> ClearDeferralAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<DownloadedContractTemplate>> DownloadVersionAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);
}
