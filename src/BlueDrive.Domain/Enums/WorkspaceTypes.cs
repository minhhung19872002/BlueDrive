namespace BlueDrive.Domain.Enums;

public static class WorkspaceTypes
{
    /// <summary>A person's own place (their drive or their vault), not one of a group. For loaded rows; queries name both types.</summary>
    public static bool IsPrivate(this WorkspaceType type) => type is WorkspaceType.Personal or WorkspaceType.Vault;
}
