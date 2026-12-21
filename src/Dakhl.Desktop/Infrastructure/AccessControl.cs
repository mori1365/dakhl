using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Desktop-side view of the signed-in user. UI code uses this to hide/guard
/// write actions and to decide which navigation pages are visible.
/// </summary>
public static class AccessControl
{
    public static AppUser? CurrentUser { get; private set; }

    public static UserRole CurrentRole => CurrentUser?.Role ?? UserRole.Admin;

    public static Permission Permissions =>
        CurrentUser is null ? RolePermissions.All : RolePermissions.For(CurrentUser.Role);

    public static bool Can(Permission permission) => (Permissions & permission) == permission;

    public static void SetUser(AppUser user)
    {
        CurrentUser = user;
        AccessSession.SetRole(user.Role);
    }

    public static bool Require(Permission permission)
    {
        if (Can(permission)) return true;
        UiMessage.Error(AccessSession.DeniedMessage, "عدم دسترسی");
        return false;
    }

    public static bool CanAccessPage(string key) => key switch
    {
        "welcome" or "dashboard" or "help" => true,
        "invoices" or "parties" or "products" => Can(Permission.View),
        "inventory" => Can(Permission.ManageInventory),
        "treasury" or "transactions" => Can(Permission.ManageTreasury),
        "cheques" => Can(Permission.ManageCheques),
        "installments" => Can(Permission.ManageInstallments),
        "accounting" => Can(Permission.ManageAccounting),
        "assets" => Can(Permission.ManageAssets),
        "payroll" => Can(Permission.ManagePayroll),
        "reports" => Can(Permission.ViewReports),
        "settings" => Can(Permission.ManageSettings),
        _ => true
    };
}
