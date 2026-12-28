using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Components;

namespace ZeroCoolVenue.Shared.UI.Features.Platform;

public partial class RegisterVenue
{
    private readonly RegisterVenueInput _input = new();
    private SlugAvailabilityResponse? _slugAvailability;
    private VenueSelfRegistrationResponse? _created;
    private bool _slugManuallyEdited;
    private bool _isCheckingSlug;
    private bool _isSubmitting;
    private string? _errorMessage;

    private void HandleVenueNameInput(ChangeEventArgs args)
    {
        _input.VenueName = args.Value?.ToString() ?? string.Empty;
        if (!_slugManuallyEdited)
        {
            _input.Slug = GenerateSlugSuggestion(_input.VenueName);
            _slugAvailability = null;
        }
    }

    private void HandleManualSlugInput(ChangeEventArgs args)
    {
        _slugManuallyEdited = true;
        _input.Slug = (args.Value?.ToString() ?? string.Empty).ToLowerInvariant();
        _slugAvailability = null;
    }

    private async Task HandleCheckSlugAsync()
    {
        _errorMessage = null;
        _isCheckingSlug = true;
        try
        {
            var result = await VenueSelfRegistrationService.CheckSlugAvailabilityAsync(_input.Slug, CancellationToken.None);
            if (!result.Succeeded || result.Value is null)
            {
                _errorMessage = result.ErrorMessage ?? "Unable to check subdomain availability.";
                return;
            }

            _slugAvailability = result.Value;
            if (!string.IsNullOrWhiteSpace(result.Value.NormalizedSlug))
            {
                _input.Slug = result.Value.NormalizedSlug;
            }
        }
        finally
        {
            _isCheckingSlug = false;
        }
    }

    private async Task HandleRegisterAsync()
    {
        _errorMessage = null;

        if (!string.Equals(_input.Password, _input.ConfirmPassword, StringComparison.Ordinal))
        {
            _errorMessage = "Passwords do not match.";
            return;
        }

        if (!_input.AcceptedTerms)
        {
            _errorMessage = "Please accept the ZeroCoolVenue platform terms to continue.";
            return;
        }

        _isSubmitting = true;
        try
        {
            var result = await VenueSelfRegistrationService.RegisterVenueAsync(
                new RegisterVenueRequest(
                    VenueName: _input.VenueName,
                    Slug: _input.Slug,
                    OwnerFullName: _input.OwnerFullName,
                    OwnerEmail: _input.OwnerEmail,
                    Password: _input.Password,
                    TimeZoneId: _input.TimeZoneId,
                    ContactPhone: _input.ContactPhone,
                    ContactEmail: _input.ContactEmail,
                    AddressLine: _input.AddressLine,
                    CityStateZip: _input.CityStateZip,
                    AcceptedTerms: _input.AcceptedTerms),
                CancellationToken.None);

            if (!result.Succeeded || result.Value is null)
            {
                _errorMessage = result.ErrorMessage ?? "Unable to register your venue.";
                return;
            }

            _created = result.Value;
        }
        finally
        {
            _isSubmitting = false;
        }
    }

    private static string GenerateSlugSuggestion(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(name.Length);
        var lastWasHyphen = false;
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastWasHyphen = false;
            }
            else if (!lastWasHyphen && sb.Length > 0)
            {
                sb.Append('-');
                lastWasHyphen = true;
            }

            if (sb.Length >= 63)
            {
                break;
            }
        }

        return sb.ToString().Trim('-');
    }

    private sealed class RegisterVenueInput
    {
        [Required(ErrorMessage = "Venue name is required.")]
        [StringLength(200, MinimumLength = 2)]
        public string VenueName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Preferred subdomain slug is required.")]
        [StringLength(63, MinimumLength = 3)]
        public string Slug { get; set; } = string.Empty;

        [Required]
        public string TimeZoneId { get; set; } = "America/Chicago";

        [StringLength(40)]
        public string? ContactPhone { get; set; }

        [EmailAddress]
        [StringLength(200)]
        public string? ContactEmail { get; set; }

        [StringLength(250)]
        public string? AddressLine { get; set; }

        [StringLength(150)]
        public string? CityStateZip { get; set; }

        [Required(ErrorMessage = "Owner full name is required.")]
        [StringLength(150, MinimumLength = 2)]
        public string OwnerFullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Owner email is required.")]
        [EmailAddress]
        public string OwnerEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "Password is required.")]
        [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Please confirm your password.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public bool AcceptedTerms { get; set; }
    }
}
