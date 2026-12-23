namespace Loadpath.Ifc;

/// <summary>
/// Something in the file cannot be turned into a member. It is caught for each element and becomes an Error finding, so it
/// never leaves this library.
/// </summary>
internal sealed class Unreadable(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
