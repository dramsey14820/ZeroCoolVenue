namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public static class DomainVerificationStatuses
{
    public const string Pending = "Pending";
    public const string Verified = "Verified";
    public const string Failed = "Failed";
}

public sealed record DomainDnsRecordInstruction(
    string RecordType,
    string HostName,
    string ExpectedValue,
    bool IsVerified);

public sealed record DomainVerificationStateResponse(
    Guid DomainId,
    Guid TenantId,
    string HostName,
    bool IsPrimary,
    bool SslVerified,
    bool IsPlatformManaged,
    string VerificationStatus,
    DomainDnsRecordInstruction? TxtRecord,
    DomainDnsRecordInstruction? CnameRecord,
    DateTimeOffset? LastVerificationAttemptUtc,
    DateTimeOffset? VerifiedAtUtc,
    string? LastVerificationError);

public sealed record DomainVerificationCheckResponse(
    DomainVerificationStateResponse Domain,
    bool Verified,
    bool TxtVerified,
    bool CnameVerified,
    IReadOnlyList<string> ObservedTxtRecords,
    IReadOnlyList<string> ObservedCnameTargets,
    string? FailureReason = null);

public interface IDomainVerificationService
{
    Task<PlatformResult<IReadOnlyList<DomainVerificationStateResponse>>> GetTenantDomainsVerificationStateAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<DomainVerificationCheckResponse>> VerifyDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<DomainVerificationStateResponse>> SetPrimaryDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default);
}
