using System;
using System.Windows;
using System.Windows.Threading;
using ClubControl.Server.Resources;
using ClubControl.Server.Security;
using ClubControl.Shared;
using ClubControl.Shared.Security;

namespace ClubControl.Server.Windows;

public enum LoginMode
{
    Login,
    CreatePassword,
    ResetPassword,
    VerifyForExit,
    VerifyForUpdate,
    /// <summary>"Log out" in the panel: the same as Login, but it can be cancelled (the panel then stays in the tray).</summary>
    SwitchUser
}

/// <summary>
/// One window for every password flow in SPEC section 7: the normal login prompt (admin or staff), the
/// first-run "create a password" form, the reset-password form (triggered by the reset-password
/// file), and the admin password check before Exit from the tray or Update server.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly LoginMode _mode;
    private readonly string? _currentHash;
    private readonly string? _staffLogin;
    private readonly string? _staffPasswordHash;
    private readonly bool _asksLogin;
    private readonly DispatcherTimer _lockoutTimer;

    /// <summary>Set when Create/Reset succeeds - the caller is responsible for saving it.</summary>
    public string? NewPasswordHash { get; private set; }

    /// <summary>Who logged in. Every mode except Login / SwitchUser is about the admin password only.</summary>
    public UserRole Role { get; private set; } = UserRole.Admin;

    /// <param name="currentHash">The admin password hash.</param>
    /// <param name="staffLogin">The staff account (Settings > Staff). Only Login / SwitchUser use it, and only when it exists.</param>
    public LoginWindow(LoginMode mode, string? currentHash, string? staffLogin = null, string? staffPasswordHash = null)
    {
        InitializeComponent();
        _mode = mode;
        _currentHash = currentHash;
        _staffLogin = staffLogin;
        _staffPasswordHash = staffPasswordHash;

        // Without a staff account only the admin can log in, so there is nothing to ask but the password (as before).
        _asksLogin = (mode is LoginMode.Login or LoginMode.SwitchUser) && StaffAccount.Exists(staffLogin, staffPasswordHash);

        LoginLabel.Text = Strings.Get("LoginLabel");
        PasswordLabel.Text = Strings.Get("PasswordLabel");
        ConfirmLabel.Text = Strings.Get("ConfirmPasswordLabel");
        CancelButton.Content = Strings.Get("Cancel");
        OkButton.Content = Strings.Get("Ok");

        LoginLabel.Visibility = _asksLogin ? Visibility.Visible : Visibility.Collapsed;
        LoginBox.Visibility = _asksLogin ? Visibility.Visible : Visibility.Collapsed;

        var needsConfirm = mode is LoginMode.CreatePassword or LoginMode.ResetPassword;
        ConfirmLabel.Visibility = needsConfirm ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPasswordBox.Visibility = needsConfirm ? Visibility.Visible : Visibility.Collapsed;

        // The very first login (nothing to cancel back to) has no Cancel button.
        CancelButton.Visibility = mode == LoginMode.Login ? Visibility.Collapsed : Visibility.Visible;

        TitleText.Text = mode switch
        {
            LoginMode.CreatePassword => Strings.Get("TitleCreatePassword"),
            LoginMode.ResetPassword => Strings.Get("TitleResetPassword"),
            LoginMode.VerifyForExit => Strings.Get("TitleVerifyForExit"),
            LoginMode.VerifyForUpdate => Strings.Get("TitleVerifyForUpdate"),
            _ => Strings.Get(_asksLogin ? "TitleLogInUser" : "TitleLogin")
        };

        _lockoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockoutTimer.Tick += (_, _) => RefreshLockoutState();

        Loaded += (_, _) =>
        {
            if (_asksLogin)
                LoginBox.Focus();
            else
                PasswordBox.Focus();
            RefreshLockoutState();
        };
    }

    /// <summary>
    /// Password verification (Login/VerifyForExit only - Create/Reset have nothing to brute-force
    /// yet) is throttled via <see cref="LoginAttemptGuard"/>. While locked out, the form is disabled
    /// and shows a live countdown instead of silently rejecting input.
    /// </summary>
    private void RefreshLockoutState()
    {
        if (_mode is not (LoginMode.Login or LoginMode.SwitchUser or LoginMode.VerifyForExit or LoginMode.VerifyForUpdate))
            return;

        if (LoginAttemptGuard.IsLockedOut(out var remaining))
        {
            var secondsLeft = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
            ErrorText.Text = Strings.Format("LoginLockedOut", secondsLeft);
            OkButton.IsEnabled = false;
            PasswordBox.IsEnabled = false;
            LoginBox.IsEnabled = false;
            _lockoutTimer.Start();
        }
        else
        {
            OkButton.IsEnabled = true;
            PasswordBox.IsEnabled = true;
            LoginBox.IsEnabled = true;
            _lockoutTimer.Stop();
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var password = PasswordBox.Password;

        if (_mode is LoginMode.CreatePassword or LoginMode.ResetPassword)
        {
            if (!PasswordPolicy.IsValid(password, out var error))
            {
                ErrorText.Text = Strings.Get(error!);
                return;
            }

            if (password != ConfirmPasswordBox.Password)
            {
                ErrorText.Text = Strings.Get("PasswordsDontMatch");
                ConfirmPasswordBox.Clear();
                return;
            }

            NewPasswordHash = PasswordHasher.Hash(password);
            DialogResult = true;
            return;
        }

        // Login / VerifyForExit: re-check the lockout right before verifying, not just at window
        // load, since the form could have been sitting open since before a lockout expired or - if
        // someone scripted repeated Enter presses - since before one started.
        RefreshLockoutState();
        if (!OkButton.IsEnabled)
            return;

        // With no login box only the admin password counts (also for Exit / Update, which are admin-only anyway).
        var role = _asksLogin
            ? StaffAccount.Authenticate(LoginBox.Text, password, _currentHash, _staffLogin, _staffPasswordHash)
            : StaffAccount.Authenticate(StaffAccount.AdminLogin, password, _currentHash, null, null);

        if (role is { } loggedIn)
        {
            LoginAttemptGuard.RecordSuccess();
            Role = loggedIn;
            DialogResult = true;
            return;
        }

        // Staff and admin share one throttle: guessing either password counts against the same lockout.
        LoginAttemptGuard.RecordFailure();
        RefreshLockoutState();

        if (OkButton.IsEnabled)
        {
            ErrorText.Text = Strings.Get(_asksLogin ? "WrongLoginOrPassword" : "WrongPassword");
            PasswordBox.Clear();
            PasswordBox.Focus();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _lockoutTimer.Stop();
        DialogResult = false;
    }
}
