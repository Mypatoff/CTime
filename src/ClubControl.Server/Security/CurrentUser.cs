using ClubControl.Shared;

namespace ClubControl.Server.Security;

/// <summary>
/// Who is logged in to the admin panel right now (there is one panel, so one user at a time). Set by the login window,
/// read by the windows to hide what staff may not use. Starts as Staff so nothing admin-only shows before a login.
/// </summary>
public static class CurrentUser
{
    public static UserRole Role { get; set; } = UserRole.Staff;

    public static bool IsAdmin => Role == UserRole.Admin;
}
