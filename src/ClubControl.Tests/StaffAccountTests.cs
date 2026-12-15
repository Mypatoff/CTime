using ClubControl.Shared;
using ClubControl.Shared.Security;

namespace ClubControl.Tests;

public class StaffAccountTests
{
    private static readonly string AdminHash = PasswordHasher.Hash("boss");
    private static readonly string StaffHash = PasswordHasher.Hash("shift1");

    [Fact]
    public void The_admin_logs_in_as_admin_with_the_admin_password()
    {
        Assert.Equal(UserRole.Admin, StaffAccount.Authenticate("admin", "boss", AdminHash, "kassa", StaffHash));
        Assert.Equal(UserRole.Admin, StaffAccount.Authenticate("  Admin ", "boss", AdminHash, "kassa", StaffHash));
    }

    [Fact]
    public void Staff_log_in_with_their_own_login_and_password()
    {
        Assert.Equal(UserRole.Staff, StaffAccount.Authenticate("kassa", "shift1", AdminHash, "kassa", StaffHash));
        Assert.Equal(UserRole.Staff, StaffAccount.Authenticate(" KASSA ", "shift1", AdminHash, "Kassa", StaffHash));
    }

    [Theory]
    [InlineData("admin", "shift1")] // the staff password does not open the admin account
    [InlineData("kassa", "boss")]   // nor the admin password the staff account
    [InlineData("kassa", "Shift1")] // passwords are case sensitive
    [InlineData("other", "shift1")]
    [InlineData("", "shift1")]
    public void Wrong_login_or_password_is_refused(string login, string password)
    {
        Assert.Null(StaffAccount.Authenticate(login, password, AdminHash, "kassa", StaffHash));
    }

    [Fact]
    public void Without_a_staff_account_only_the_admin_can_log_in()
    {
        Assert.Null(StaffAccount.Authenticate("kassa", "shift1", AdminHash, "kassa", null)); // no password: no account
        Assert.Null(StaffAccount.Authenticate("", "shift1", AdminHash, "", StaffHash));      // no login: no account
        Assert.False(StaffAccount.Exists("", StaffHash));
        Assert.False(StaffAccount.Exists("kassa", null));
        Assert.True(StaffAccount.Exists("kassa", StaffHash));
    }

    [Fact]
    public void Before_the_admin_password_exists_nobody_logs_in_as_admin()
    {
        Assert.Null(StaffAccount.Authenticate("admin", "", null, "", null));
    }

    [Fact]
    public void An_empty_login_removes_the_staff_account_and_is_always_valid()
    {
        Assert.Null(StaffAccount.Validate("", "", hasPassword: false));
        Assert.Null(StaffAccount.Validate("   ", "anything", hasPassword: true));
    }

    [Theory]
    [InlineData("admin")]
    [InlineData(" ADMIN ")]
    public void The_staff_login_cannot_be_the_admin_login(string login)
    {
        Assert.Equal("StaffLoginReserved", StaffAccount.Validate(login, "pw", hasPassword: false));
    }

    [Fact]
    public void The_staff_login_has_a_length_limit()
    {
        Assert.Null(StaffAccount.Validate(new string('a', StaffAccount.MaxLoginLength), "pw", hasPassword: false));
        Assert.Equal("StaffLoginTooLong", StaffAccount.Validate(new string('a', StaffAccount.MaxLoginLength + 1), "pw", hasPassword: false));
    }

    [Fact]
    public void A_new_staff_account_needs_a_password_and_an_existing_one_keeps_its_password_when_the_box_is_empty()
    {
        Assert.Equal("StaffPasswordRequired", StaffAccount.Validate("kassa", "", hasPassword: false));
        Assert.Null(StaffAccount.Validate("kassa", "", hasPassword: true));
        Assert.Null(StaffAccount.Validate("kassa", "new", hasPassword: true));
    }

    [Fact]
    public void A_typed_staff_password_must_meet_the_password_policy()
    {
        Assert.Equal("PasswordEmpty", StaffAccount.Validate("kassa", "   ", hasPassword: true));
    }
}
