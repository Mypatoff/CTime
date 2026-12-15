using System;
using ClubControl.Shared.Security;

namespace ClubControl.Shared;

/// <summary>
/// Who is using the admin panel: the admin (everything) or staff (the day-to-day work only). Pure rules for the one
/// shared staff account that the admin sets up in Settings > Staff, shared by the login window, Settings and the tests.
/// </summary>
public static class StaffAccount
{
    /// <summary>The login the admin types once a staff account exists. A staff login may not take it.</summary>
    public const string AdminLogin = "admin";

    public const int MaxLoginLength = 32;

    /// <summary>A login as it is stored and compared: without spaces around it.</summary>
    public static string Clean(string? login) => (login ?? "").Trim();

    /// <summary>Logins are compared without caring about upper/lower case ("Admin" is the admin too).</summary>
    public static bool IsAdminLogin(string? login) =>
        string.Equals(Clean(login), AdminLogin, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when a staff account is set up (a login and a password), so the login window must ask for a login.</summary>
    public static bool Exists(string? staffLogin, string? staffPasswordHash) =>
        Clean(staffLogin) != "" && staffPasswordHash is not null;

    /// <summary>
    /// Checks a login and password. Returns the role it logs in as, or null when they are wrong. "admin" checks the admin
    /// password; the staff login checks the staff password (only while a staff account exists).
    /// </summary>
    public static UserRole? Authenticate(string? login, string password, string? adminPasswordHash, string? staffLogin, string? staffPasswordHash)
    {
        if (IsAdminLogin(login))
            return adminPasswordHash is not null && PasswordHasher.Verify(password, adminPasswordHash) ? UserRole.Admin : null;

        if (!Exists(staffLogin, staffPasswordHash))
            return null;

        return string.Equals(Clean(login), Clean(staffLogin), StringComparison.OrdinalIgnoreCase)
               && PasswordHasher.Verify(password, staffPasswordHash!)
            ? UserRole.Staff
            : null;
    }

    /// <summary>
    /// What Settings > Staff may save. An empty login means "no staff account" and is always fine. Returns the key of the
    /// error text (Strings), or null when it can be saved. <paramref name="newPassword"/> empty = keep the current password.
    /// </summary>
    public static string? Validate(string? login, string newPassword, bool hasPassword)
    {
        var clean = Clean(login);
        if (clean == "")
            return null;

        if (IsAdminLogin(clean))
            return "StaffLoginReserved";

        if (clean.Length > MaxLoginLength)
            return "StaffLoginTooLong";

        if (newPassword.Length == 0)
            return hasPassword ? null : "StaffPasswordRequired";

        return PasswordPolicy.IsValid(newPassword, out var error) ? null : error;
    }
}
