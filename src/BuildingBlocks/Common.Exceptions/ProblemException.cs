namespace Common.Exceptions;

/// <summary>
/// An error with a code that a program can read. The code is part of the API: never change it.
/// The text is for people and can change.
/// </summary>
public class ProblemException(int status, string code, string message, IReadOnlyList<string>? productIds = null)
    : Exception(message)
{
    /// <summary>The HTTP status code.</summary>
    public int Status { get; } = status;

    public string Code { get; } = code;

    /// <summary>The products that the error is about, if there are any.</summary>
    public IReadOnlyList<string>? ProductIds { get; } = productIds;
}
