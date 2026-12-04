using Microsoft.AspNetCore.Mvc.ModelBinding;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Models;

public sealed class AccountForm
{
    public UserRole Role { get; set; }
    public string? DisplayName { get; set; }
    public string? Password { get; set; }
    public string? Phone { get; set; }
    public string? Passport { get; set; }
    public string? Nationality { get; set; }
    public string? Email { get; set; }
    public string? Hotel { get; set; }
    public string? Room { get; set; }
    public int? HubId { get; set; }
    public string? RowVersion { get; set; }
    [BindNever] public int? Id { get; set; }
    [BindNever] public bool Admin { get; set; }
    [BindNever] public IReadOnlyList<HubCard> Hubs { get; set; } = [];

    public AccountInput ToInput() => new(DisplayName, Password, Role, Phone, Passport, Nationality, Email, Hotel, Room, HubId);

    public static AccountForm From(AccountProfile profile) => new()
    {
        Id = profile.Id, Role = profile.Role, DisplayName = profile.Name, Phone = profile.Phone,
        Passport = profile.Passport, Nationality = profile.Nationality, Email = profile.Email,
        Hotel = profile.Hotel, Room = profile.Room, HubId = profile.HubId, RowVersion = Convert.ToBase64String(profile.RowVersion)
    };
}

public sealed class VerificationForm
{
    public string? Code { get; set; }
    [BindNever] public string? SimulatedCode { get; set; }
    [BindNever] public bool Tourist { get; set; }
    /// <summary>The masked address that received the code by email, for example "l***n@gmail.com".</summary>
    [BindNever] public string? SentTo { get; set; }
    [BindNever] public bool EmailFailed { get; set; }
}

public sealed class ForgotPasswordForm
{
    public AccountSignIn? AccountType { get; set; } = AccountSignIn.Local;
    /// <summary>Mobile number for a local customer; passport number or email for a tourist.</summary>
    public string? Login { get; set; }
}

public sealed class ResetPasswordForm
{
    public string? Code { get; set; }
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
    [BindNever] public string? SimulatedCode { get; set; }
    [BindNever] public bool Tourist { get; set; }
    [BindNever] public bool EmailFailed { get; set; }
}
