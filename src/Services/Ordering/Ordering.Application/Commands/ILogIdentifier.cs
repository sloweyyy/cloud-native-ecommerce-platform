namespace Ordering.Application.Commands;

/// <summary>
/// Text that identifies a command in the logs. It must not contain personal data, such as a
/// name, an email address or a postal address.
/// </summary>
public interface ILogIdentifier
{
    string LogIdentifier { get; }
}
