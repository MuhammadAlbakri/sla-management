namespace SLAMgmt.API.Infrastructure.Security;

public interface ICurrentContext
{
    int UserId { get; }
    string UserUpn { get; }
    int? CurrentSbuId { get; }

    // Global roles
    bool IsPlatformAdmin { get; }
    bool IsItExecutive { get; }

    // SBU-scoped roles
    bool IsSbuAccountManager { get; }
    bool IsSbuDemandManager { get; }

    // Convenience flags (used by some controllers/UI)
    bool IsViewer { get; }
    bool IsAccountManager { get; } // alias of IsSbuAccountManager
    bool IsSbuManager { get; }     // alias of IsSbuDemandManager

    int RequireSbuId();
}
