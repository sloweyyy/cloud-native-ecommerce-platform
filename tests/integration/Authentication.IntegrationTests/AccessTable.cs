using System.Net;

namespace Authentication.IntegrationTests;

public enum Caller { NoToken, BadToken, OtherCustomer, Owner, Admin }

/// <summary>A request to one endpoint. The data in it belongs to <see cref="AccessTable.Owner"/>.</summary>
public sealed record AccessRow(string Path, string? Json, HttpStatusCode[] Expected);

/// <summary>The expected answers are in the order of <see cref="Caller"/>.</summary>
public static class AccessTable
{
    public const string Owner = "owner-id";
    public const string OtherCustomer = "other-id";
    public const string Admin = "admin-id";

    private const HttpStatusCode Denied = HttpStatusCode.Forbidden;
    private const HttpStatusCode NoSignIn = HttpStatusCode.Unauthorized;

    public static AccessRow Public(string path) => new(path, null, Enumerable.Repeat(HttpStatusCode.OK, 5).ToArray());

    public static AccessRow OwnerOrAdmin(string path, string? json = null) =>
        new(path, json, [NoSignIn, NoSignIn, Denied, HttpStatusCode.OK, HttpStatusCode.OK]);

    /// <summary>An admin cannot check out for someone else either.</summary>
    public static AccessRow OwnerOnly(string path, string json, HttpStatusCode success) =>
        new(path, json, [NoSignIn, NoSignIn, Denied, success, Denied]);

    public static AccessRow AdminOnly(string path, string? json = null, HttpStatusCode success = HttpStatusCode.OK) =>
        new(path, json, [NoSignIn, NoSignIn, Denied, Denied, success]);

    public static string? Token(this TestProvider provider, Caller caller) => caller switch
    {
        Caller.NoToken => null,
        // The right claims, but signed with another key.
        Caller.BadToken => provider.Token(Owner, ["admin"], key: TestProvider.NewKey()),
        Caller.OtherCustomer => provider.Token(OtherCustomer),
        Caller.Owner => provider.Token(Owner),
        _ => provider.Token(Admin, ["admin"])
    };

    public static TheoryData<string, Caller> Rows(IEnumerable<string> endpoints)
    {
        var rows = new TheoryData<string, Caller>();
        foreach (var endpoint in endpoints)
            foreach (var caller in Enum.GetValues<Caller>())
                rows.Add(endpoint, caller);
        return rows;
    }
}
