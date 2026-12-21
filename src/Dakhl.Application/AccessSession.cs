using Dakhl.Domain;

namespace Dakhl.Application;

/// <summary>
/// Process-wide authorization context. When no user has been selected (for
/// example in tests or during startup tasks) full access is assumed. The
/// desktop shell sets the signed-in user's role right after login.
/// </summary>
public static class AccessSession
{
    public static UserRole? CurrentRole { get; private set; }

    public static Permission CurrentPermissions =>
        CurrentRole is { } role ? RolePermissions.For(role) : RolePermissions.All;

    public static bool Can(Permission permission) =>
        (CurrentPermissions & permission) == permission;

    public static void SetRole(UserRole? role) => CurrentRole = role;

    public const string DeniedMessage = "شما به این بخش دسترسی ندارید. با مدیر سیستم تماس بگیرید.";
}
