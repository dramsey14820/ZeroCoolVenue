using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed class DomainVerificationService : IDomainVerificationService
{
    private const int MaxErrorLength = 500;
    private const string TxtRecordPrefix = "_zerocoolvenue-verify.";
    private const string TxtValuePrefix = "zcv-verify=";

    private readonly AppDbContext _dbContext;
    private readonly IDnsRecordLookup _dnsRecordLookup;
    private readonly ITenantResolver _tenantResolver;
    private readonly TimeProvider _timeProvider;
    private readonly TenancyOptions _tenancyOptions;

    public DomainVerificationService(
        AppDbContext dbContext,
        IDnsRecordLookup dnsRecordLookup,
        ITenantResolver tenantResolver,
        TimeProvider timeProvider,
        IOptions<TenancyOptions> tenancyOptions)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(dnsRecordLookup);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(tenancyOptions);

        _dbContext = dbContext;
        _dnsRecordLookup = dnsRecordLookup;
        _tenantResolver = tenantResolver;
        _timeProvider = timeProvider;
        _tenancyOptions = tenancyOptions.Value;
    }

    public async Task<PlatformResult<IReadOnlyList<DomainVerificationStateResponse>>> GetTenantDomainsVerificationStateAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<IReadOnlyList<DomainVerificationStateResponse>>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var tokenGenerated = false;
        foreach (var domain in tenant.Domains)
        {
            if (string.IsNullOrWhiteSpace(domain.VerificationToken))
            {
                domain.VerificationToken = GenerateVerificationToken();
                tokenGenerated = true;
            }
        }

        if (tokenGenerated)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var states = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .ThenBy(d => d.HostName, StringComparer.Ordinal)
            .Select(d => MapState(d, d.SslVerified, d.SslVerified))
            .ToList();

        return PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>(states);
    }

    public async Task<PlatformResult<DomainVerificationCheckResponse>> VerifyDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default)
    {
        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<DomainVerificationCheckResponse>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var domain = tenant.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null)
        {
            return PlatformResult.Fail<DomainVerificationCheckResponse>(
                StatusCodes.Status404NotFound,
                "Tenant domain not found.");
        }

        if (string.IsNullOrWhiteSpace(domain.VerificationToken))
        {
            domain.VerificationToken = GenerateVerificationToken();
        }

        var nowUtc = _timeProvider.GetUtcNow();

        if (IsPlatformManagedHost(domain.HostName))
        {
            domain.SslVerified = true;
            domain.VerificationStatus = DomainVerificationStatuses.Verified;
            domain.LastVerificationAttemptUtc = nowUtc;
            domain.VerifiedAtUtc ??= nowUtc;
            domain.LastVerificationError = null;

            await _dbContext.SaveChangesAsync(cancellationToken);

            _tenantResolver.EvictHost(domain.HostName);
            _tenantResolver.EvictSlug(tenant.Slug);

            return PlatformResult.Ok(new DomainVerificationCheckResponse(
                Domain: MapState(domain, txtVerified: true, cnameVerified: true),
                Verified: true,
                TxtVerified: true,
                CnameVerified: true,
                ObservedTxtRecords: [],
                ObservedCnameTargets: [],
                FailureReason: null));
        }

        var txtHost = BuildTxtHost(domain.HostName);
        var txtLookup = await _dnsRecordLookup.GetTxtRecordsAsync(txtHost, cancellationToken);
        var cnameLookup = await _dnsRecordLookup.GetCnameRecordsAsync(domain.HostName, cancellationToken);

        if (!txtLookup.Succeeded || !cnameLookup.Succeeded)
        {
            var errors = new List<string>(2);
            if (!txtLookup.Succeeded && !string.IsNullOrWhiteSpace(txtLookup.ErrorMessage))
            {
                errors.Add($"TXT lookup failed: {txtLookup.ErrorMessage}");
            }

            if (!cnameLookup.Succeeded && !string.IsNullOrWhiteSpace(cnameLookup.ErrorMessage))
            {
                errors.Add($"CNAME lookup failed: {cnameLookup.ErrorMessage}");
            }

            var resolverError = TruncateError(errors.Count > 0
                ? string.Join(" ", errors)
                : "DNS resolver lookup failed.");

            domain.LastVerificationAttemptUtc = nowUtc;
            domain.LastVerificationError = resolverError;
            if (!domain.SslVerified)
            {
                domain.VerificationStatus = DomainVerificationStatuses.Failed;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            return PlatformResult.Fail<DomainVerificationCheckResponse>(
                StatusCodes.Status503ServiceUnavailable,
                resolverError);
        }

        var expectedTxtValue = BuildTxtValue(domain.VerificationToken);
        var txtVerified = txtLookup.Records.Any(record =>
            string.Equals(record.Trim(), expectedTxtValue, StringComparison.Ordinal));

        var expectedCnameTarget = ResolveCnameTarget();
        var allowedCnameTargets = BuildAllowedCnameTargets(tenant.Slug, expectedCnameTarget);
        var cnameVerified = cnameLookup.Records.Any(record =>
            allowedCnameTargets.Contains(NormalizeDnsHost(record)));

        var verified = txtVerified && cnameVerified;

        if (verified)
        {
            domain.SslVerified = true;
            domain.VerificationStatus = DomainVerificationStatuses.Verified;
            domain.LastVerificationAttemptUtc = nowUtc;
            domain.VerifiedAtUtc = nowUtc;
            domain.LastVerificationError = null;
        }
        else
        {
            var failureReason = BuildMismatchReason(txtVerified, cnameVerified, txtHost, expectedTxtValue, expectedCnameTarget);
            domain.SslVerified = false;
            domain.VerificationStatus = DomainVerificationStatuses.Failed;
            domain.LastVerificationAttemptUtc = nowUtc;
            domain.VerifiedAtUtc = null;
            domain.LastVerificationError = failureReason;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        _tenantResolver.EvictHost(domain.HostName);
        _tenantResolver.EvictSlug(tenant.Slug);

        return PlatformResult.Ok(new DomainVerificationCheckResponse(
            Domain: MapState(domain, txtVerified, cnameVerified),
            Verified: verified,
            TxtVerified: txtVerified,
            CnameVerified: cnameVerified,
            ObservedTxtRecords: txtLookup.Records,
            ObservedCnameTargets: cnameLookup.Records,
            FailureReason: domain.LastVerificationError));
    }

    public async Task<PlatformResult<DomainVerificationStateResponse>> SetPrimaryDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default)
    {
        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<DomainVerificationStateResponse>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var domain = tenant.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null)
        {
            return PlatformResult.Fail<DomainVerificationStateResponse>(
                StatusCodes.Status404NotFound,
                "Tenant domain not found.");
        }

        var isPlatformManaged = IsPlatformManagedHost(domain.HostName);
        if (!isPlatformManaged && !domain.SslVerified)
        {
            return PlatformResult.Fail<DomainVerificationStateResponse>(
                StatusCodes.Status400BadRequest,
                "Custom domain must pass DNS verification before it can be set as primary.");
        }

        if (string.IsNullOrWhiteSpace(domain.VerificationToken))
        {
            domain.VerificationToken = GenerateVerificationToken();
        }

        foreach (var existingDomain in tenant.Domains)
        {
            existingDomain.IsPrimary = existingDomain.Id == domain.Id;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        foreach (var existingDomain in tenant.Domains)
        {
            _tenantResolver.EvictHost(existingDomain.HostName);
        }

        _tenantResolver.EvictSlug(tenant.Slug);

        return PlatformResult.Ok(MapState(domain, domain.SslVerified, domain.SslVerified));
    }

    private DomainVerificationStateResponse MapState(
        TenantDomain domain,
        bool txtVerified,
        bool cnameVerified)
    {
        var isPlatformManaged = IsPlatformManagedHost(domain.HostName);
        var txtRecord = isPlatformManaged
            ? null
            : new DomainDnsRecordInstruction(
                RecordType: "TXT",
                HostName: BuildTxtHost(domain.HostName),
                ExpectedValue: BuildTxtValue(domain.VerificationToken),
                IsVerified: txtVerified);

        var cnameRecord = isPlatformManaged
            ? null
            : new DomainDnsRecordInstruction(
                RecordType: "CNAME",
                HostName: domain.HostName,
                ExpectedValue: ResolveCnameTarget(),
                IsVerified: cnameVerified);

        return new DomainVerificationStateResponse(
            DomainId: domain.Id,
            TenantId: domain.TenantId,
            HostName: domain.HostName,
            IsPrimary: domain.IsPrimary,
            SslVerified: domain.SslVerified,
            IsPlatformManaged: isPlatformManaged,
            VerificationStatus: domain.VerificationStatus,
            TxtRecord: txtRecord,
            CnameRecord: cnameRecord,
            LastVerificationAttemptUtc: domain.LastVerificationAttemptUtc,
            VerifiedAtUtc: domain.VerifiedAtUtc,
            LastVerificationError: domain.LastVerificationError);
    }

    private bool IsPlatformManagedHost(string hostName)
    {
        var baseDomain = NormalizeDnsHost(_tenancyOptions.PlatformBaseDomain);
        if (string.IsNullOrEmpty(baseDomain))
        {
            return false;
        }

        var normalizedHost = NormalizeDnsHost(hostName);
        if (_tenancyOptions.PlatformHosts.Any(h => string.Equals(NormalizeDnsHost(h), normalizedHost, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var suffix = $".{baseDomain}";
        if (!normalizedHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var leftLabel = normalizedHost[..^suffix.Length];
        return leftLabel.Length > 0
            && !leftLabel.Contains('.', StringComparison.Ordinal)
            && !string.Equals(leftLabel, "www", StringComparison.OrdinalIgnoreCase);
    }

    private string ResolveCnameTarget()
    {
        var configured = NormalizeDnsHost(_tenancyOptions.CustomDomainCnameTarget);
        return string.IsNullOrEmpty(configured)
            ? NormalizeDnsHost(_tenancyOptions.PlatformBaseDomain)
            : configured;
    }

    private HashSet<string> BuildAllowedCnameTargets(string tenantSlug, string expectedCnameTarget)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(expectedCnameTarget))
        {
            targets.Add(expectedCnameTarget);
        }

        var baseDomain = NormalizeDnsHost(_tenancyOptions.PlatformBaseDomain);
        if (!string.IsNullOrWhiteSpace(tenantSlug) && !string.IsNullOrEmpty(baseDomain))
        {
            targets.Add($"{tenantSlug.Trim().ToLowerInvariant()}.{baseDomain}");
        }

        return targets;
    }

    private static string BuildTxtHost(string hostName) => $"{TxtRecordPrefix}{NormalizeDnsHost(hostName)}";

    private static string BuildTxtValue(string token) => $"{TxtValuePrefix}{token}";

    private static string GenerateVerificationToken() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    private static string NormalizeDnsHost(string? hostName) =>
        string.IsNullOrWhiteSpace(hostName)
            ? string.Empty
            : hostName.Trim().TrimEnd('.').ToLowerInvariant();

    private static string BuildMismatchReason(
        bool txtVerified,
        bool cnameVerified,
        string txtHost,
        string expectedTxtValue,
        string expectedCnameTarget)
    {
        var reasons = new List<string>(2);
        if (!txtVerified)
        {
            reasons.Add($"TXT record at '{txtHost}' did not match '{expectedTxtValue}'.");
        }

        if (!cnameVerified)
        {
            reasons.Add($"CNAME record did not point to '{expectedCnameTarget}'.");
        }

        return TruncateError(string.Join(" ", reasons));
    }

    private static string TruncateError(string message) =>
        message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];
}
